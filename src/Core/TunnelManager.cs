using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;

namespace NexLink.Core
{
    public delegate void TunnelStatusCallback(bool running, string publicUrl, string message);

    /// <summary>
    /// Manages optional Cloudflare Quick Tunnel (cloudflared.exe) for remote access over Internet.
    /// </summary>
    public class TunnelManager : IDisposable
    {
        private readonly string _baseDir;
        private Process _proc;
        private volatile bool _running = false;
        private volatile bool _installing = false;
        private string _publicUrl = "";
        private string _statusMessage = "";

        public TunnelManager(string baseDir)
        {
            _baseDir = baseDir;
        }

        public bool Running { get { return _running && _proc != null && !_proc.HasExited; } }
        public bool Installing { get { return _installing; } }
        public string PublicUrl { get { return _publicUrl; } }
        public string StatusMessage { get { return _statusMessage; } }

        public string FindCloudflared()
        {
            string toolsExe = Path.Combine(_baseDir, "tools", "cloudflared.exe");
            if (File.Exists(toolsExe)) return toolsExe;

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            string[] dirs = pathEnv.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < dirs.Length; i++)
            {
                try
                {
                    string c = Path.Combine(dirs[i].Trim(), "cloudflared.exe");
                    if (File.Exists(c)) return c;
                }
                catch { }
            }
            return null;
        }

        public bool StartInstall(TunnelStatusCallback onUpdate)
        {
            if (_installing) return false;
            _installing = true;
            _statusMessage = "Đang tải cloudflared.exe từ GitHub Cloudflare...";
            if (onUpdate != null) onUpdate(false, "", _statusMessage);

            Thread t = new Thread(delegate()
            {
                try
                {
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
                    string toolsDir = Path.Combine(_baseDir, "tools");
                    Directory.CreateDirectory(toolsDir);
                    string target = Path.Combine(toolsDir, "cloudflared.exe");
                    string url = "https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-amd64.exe";

                    using (WebClient wc = new WebClient())
                    {
                        wc.Headers[HttpRequestHeader.UserAgent] = "NexLinkStudio/1.0";
                        wc.DownloadFile(url, target);
                    }
                    _statusMessage = "Đã cài cloudflared.exe! Bấm 'Mở Tunnel Từ Xa' để lấy link.";
                }
                catch (Exception ex)
                {
                    _statusMessage = "Lỗi tải cloudflared: " + ex.Message;
                }
                finally
                {
                    _installing = false;
                    if (onUpdate != null) onUpdate(Running, _publicUrl, _statusMessage);
                }
            });
            t.IsBackground = true;
            t.Start();
            return true;
        }

        public bool StartTunnel(int localPort, TunnelStatusCallback onUpdate)
        {
            string exe = FindCloudflared();
            if (string.IsNullOrEmpty(exe))
            {
                _statusMessage = "Chưa có cloudflared.exe. Hãy bấm Tải cloudflared tự động.";
                return false;
            }
            StopTunnel();

            _publicUrl = "";
            _statusMessage = "Đang khởi tạo đường hầm Cloudflare...";
            _running = true;

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = string.Format("tunnel --url http://127.0.0.1:{0} --no-autoupdate", localPort);
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;

                _proc = Process.Start(psi);
                if (onUpdate != null) onUpdate(true, "", _statusMessage);

                Thread errReader = new Thread(delegate() { ReadStream(_proc.StandardError, onUpdate); });
                errReader.IsBackground = true;
                errReader.Start();

                Thread outReader = new Thread(delegate() { ReadStream(_proc.StandardOutput, onUpdate); });
                outReader.IsBackground = true;
                outReader.Start();
                return true;
            }
            catch (Exception ex)
            {
                _running = false;
                _statusMessage = "Không mở được tunnel: " + ex.Message;
                return false;
            }
        }

        private void ReadStream(StreamReader sr, TunnelStatusCallback onUpdate)
        {
            try
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    string found = ExtractTryCloudflareUrl(line);
                    if (!string.IsNullOrEmpty(found))
                    {
                        _publicUrl = found;
                        _statusMessage = "Tunnel sẵn sàng: " + found;
                        if (onUpdate != null) onUpdate(true, _publicUrl, _statusMessage);
                    }
                }
            }
            catch { }
        }

        public static string ExtractTryCloudflareUrl(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            Match m = Regex.Match(text, @"https://[a-z0-9-]+\.trycloudflare\.com", RegexOptions.IgnoreCase);
            return m.Success ? m.Value : null;
        }

        public void StopTunnel()
        {
            _running = false;
            _publicUrl = "";
            try
            {
                if (_proc != null && !_proc.HasExited) _proc.Kill();
            }
            catch { }
            _proc = null;
            _statusMessage = "Tunnel đã tắt.";
        }

        public void Dispose()
        {
            StopTunnel();
        }
    }
}
