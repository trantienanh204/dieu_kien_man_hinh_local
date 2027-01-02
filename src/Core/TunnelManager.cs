using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;

namespace NexLink.Core
{
    public delegate void TunnelStatusCallback(bool running, string publicUrl, string message);

    public class TunnelManager : IDisposable
    {
        private readonly string _baseDir;
        private readonly object _lock = new object();
        private Process _proc;
        private int _sessionSeq = 0;
        private volatile bool _running = false;
        private volatile bool _installing = false;
        private volatile bool _hasError = false;
        private string _publicUrl = "";
        private string _statusMessage = "";
        private string _lastErrorLine = "";

        public TunnelManager(string baseDir)
        {
            _baseDir = baseDir;
        }

        public bool Running { get { lock (_lock) return _running && _proc != null && !_proc.HasExited; } }
        public bool Installing { get { return _installing; } }
        public bool HasError { get { return _hasError; } }
        public string PublicUrl { get { lock (_lock) return Running ? _publicUrl : ""; } }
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
                string toolsDir = Path.Combine(_baseDir, "tools");
                string target = Path.Combine(toolsDir, "cloudflared.exe");
                string tempTarget = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    Directory.CreateDirectory(toolsDir);
                    string url = "https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-amd64.exe";

                    using (WebClient wc = new WebClient())
                    {
                        wc.Headers[HttpRequestHeader.UserAgent] = "NexLinkStudio/1.0";
                        wc.DownloadFile(url, tempTarget);
                    }

                    string sigErr;
                    if (!VerifyCloudflareSignature(tempTarget, out sigErr))
                    {
                        _hasError = true;
                        _statusMessage = "Từ chối cài cloudflared.exe: " + sigErr;
                        return;
                    }

                    if (File.Exists(target)) File.Replace(tempTarget, target, null);
                    else File.Move(tempTarget, target);
                    _hasError = false;
                    _statusMessage = "Đã cài & xác minh cloudflared.exe! Bấm 'Mở Tunnel Từ Xa' để lấy link.";
                }
                catch (Exception ex)
                {
                    _hasError = true;
                    _statusMessage = "Lỗi tải cloudflared: " + ex.Message;
                }
                finally
                {
                    try { if (File.Exists(tempTarget)) File.Delete(tempTarget); } catch { }
                    _installing = false;
                    if (onUpdate != null) onUpdate(Running, PublicUrl, _statusMessage);
                }
            });
            t.IsBackground = true;
            t.Start();
            return true;
        }

        private static bool VerifyCloudflareSignature(string filePath, out string error)
        {
            error = "";
            string escaped = filePath.Replace("'", "''");
            string script =
                "$ErrorActionPreference='Stop';" +
                "$sig=Get-AuthenticodeSignature -LiteralPath '" + escaped + "';" +
                "if($sig.Status -ne 'Valid'){Write-Output ('STATUS:'+$sig.Status);exit 2};" +
                "$subj='';if($sig.SignerCertificate){$subj=$sig.SignerCertificate.Subject};" +
                "if($subj -notmatch 'Cloudflare'){Write-Output ('SIGNER:'+$subj);exit 3};" +
                "Write-Output 'OK'";
            string output;
            if (ProcessRunner.TryRun("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + script.Replace("\"", "\\\"") + "\"", 15000, out output))
            {
                return output != null && output.IndexOf("OK", StringComparison.Ordinal) >= 0;
            }
            string trimmed = (output ?? "").Trim();
            if (trimmed.StartsWith("STATUS:", StringComparison.Ordinal))
            {
                error = "chữ ký số không hợp lệ (" + trimmed.Substring(7).Trim() + ").";
            }
            else if (trimmed.StartsWith("SIGNER:", StringComparison.Ordinal))
            {
                error = "chứng chỉ ký không thuộc Cloudflare.";
            }
            else
            {
                error = string.IsNullOrEmpty(trimmed) ? "không thể xác minh chữ ký số." : trimmed;
            }
            return false;
        }

        public bool ValidateExecutable(out string error)
        {
            error = "";
            string exe = FindCloudflared();
            if (string.IsNullOrEmpty(exe))
            {
                error = "Chưa có cloudflared.exe. Hãy bấm Tải cloudflared tự động.";
                return false;
            }
            string sigErr;
            if (!VerifyCloudflareSignature(exe, out sigErr))
            {
                error = "Từ chối chạy cloudflared.exe: " + sigErr;
                return false;
            }
            return true;
        }

        public bool StartTunnel(int localPort, TunnelStatusCallback onUpdate)
        {
            string valErr;
            if (!ValidateExecutable(out valErr))
            {
                _hasError = true;
                _statusMessage = valErr;
                return false;
            }
            string exe = FindCloudflared();
            int sessionId;
            Process startedProc;
            lock (_lock)
            {
                if (!StopTunnel()) return false;
                _sessionSeq++;
                sessionId = _sessionSeq;
                _publicUrl = "";
                _lastErrorLine = "";
                _hasError = false;
                _statusMessage = "Đang khởi tạo đường hầm Cloudflare...";
                _running = true;
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = string.Format("tunnel --url http://127.0.0.1:{0} --no-autoupdate", localPort);
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;

                lock (_lock)
                {
                    if (_sessionSeq != sessionId) return false;
                    _proc = startedProc = Process.Start(psi);
                }
                if (onUpdate != null) onUpdate(true, "", _statusMessage);

                Thread errReader = new Thread(delegate() { ReadStream(startedProc, sessionId, true, onUpdate); });
                errReader.IsBackground = true;
                errReader.Start();

                Thread outReader = new Thread(delegate() { ReadStream(startedProc, sessionId, false, onUpdate); });
                outReader.IsBackground = true;
                outReader.Start();
                return true;
            }
            catch (Exception ex)
            {
                lock (_lock)
                {
                    if (sessionId != _sessionSeq || !StopTunnel()) return false;
                    _hasError = true;
                    _statusMessage = "Không mở được tunnel: " + ex.Message;
                }
                return false;
            }
        }

        private void ReadStream(Process proc, int sessionId, bool isStdErr, TunnelStatusCallback onUpdate)
        {
            try
            {
                var sr = isStdErr ? proc.StandardError : proc.StandardOutput;
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    string found = ExtractTryCloudflareUrl(line);
                    if (!string.IsNullOrEmpty(found))
                    {
                        bool notifyUrl = false;
                        lock (_lock)
                        {
                            if (_sessionSeq == sessionId && _running)
                            {
                                _publicUrl = found;
                                _hasError = false;
                                _statusMessage = "Tunnel sẵn sàng: " + found;
                                notifyUrl = true;
                            }
                        }
                        if (notifyUrl && onUpdate != null) onUpdate(true, found, _statusMessage);
                        continue;
                    }

                    string trimmed = line.Trim();
                    if (!string.IsNullOrEmpty(trimmed) && IsPotentialErrorLine(trimmed))
                    {
                        lock (_lock)
                        {
                            if (_sessionSeq == sessionId)
                            {
                                _lastErrorLine = trimmed;
                            }
                        }
                    }
                }
            }
            catch { }

            if (!isStdErr) return;

            try { proc.WaitForExit(); } catch (InvalidOperationException) { return; }

            bool notifyClosed = false;
            string closedMsg = "";
            lock (_lock)
            {
                if (_sessionSeq == sessionId && _running)
                {
                    _running = false;
                    bool hadUrl = !string.IsNullOrEmpty(_publicUrl);
                    _publicUrl = "";
                    if (!hadUrl || proc.ExitCode != 0)
                    {
                        _hasError = true;
                        int exitCode = -1;
                        try { if (proc.HasExited) exitCode = proc.ExitCode; } catch { }
                        _statusMessage = ClassifyTunnelError(_lastErrorLine, exitCode);
                        closedMsg = _statusMessage;
                        notifyClosed = true;
                    }
                    else
                    {
                        _hasError = false;
                        _statusMessage = "Tunnel đã ngắt kết nối.";
                        closedMsg = _statusMessage;
                        notifyClosed = true;
                    }
                }
            }
            if (notifyClosed && onUpdate != null) onUpdate(false, "", closedMsg);
        }

        private static bool IsPotentialErrorLine(string line)
        {
            if (line.IndexOf("Doing so, without a Cloudflare account", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            return line.IndexOf("429", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   line.IndexOf("Tunnelstore", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   line.IndexOf("failed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   line.IndexOf("ERR ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   line.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   line.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   line.IndexOf("unable", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static string ClassifyTunnelError(string errLine, int exitCode)
        {
            string s = (errLine ?? "").Trim();
            if (s.IndexOf("429", StringComparison.OrdinalIgnoreCase) >= 0 ||
                s.IndexOf("Tunnelstore", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "Cloudflare giới hạn tạo mới (429). Chờ vài phút rồi thử lại, hoặc chọn Radmin VPN / Tailscale.";
            }
            if (!string.IsNullOrEmpty(s))
            {
                if (s.Length > 140) s = s.Substring(0, 140);
                return "Lỗi cloudflared: " + s;
            }
            return "cloudflared đã tự tắt (mã " + exitCode + ").";
        }

        public static string ExtractTryCloudflareUrl(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            Match m = Regex.Match(text, @"https://[a-z0-9-]+\.trycloudflare\.com", RegexOptions.IgnoreCase);
            return m.Success ? m.Value : null;
        }

        public bool StopTunnel()
        {
            lock (_lock)
            {
                if (_proc != null)
                {
                    try
                    {
                        if (!_proc.HasExited) _proc.Kill();
                        if (!_proc.WaitForExit(1500)) throw new TimeoutException();
                    }
                    catch (Exception ex)
                    {
                        _hasError = true;
                        _statusMessage = "Không thể xác nhận đã tắt tunnel: " + ex.Message;
                        return false;
                    }
                    _proc.Dispose();
                    _proc = null;
                }
                _sessionSeq++;
                _running = false;
                _hasError = false;
                _publicUrl = "";
                _lastErrorLine = "";
                _statusMessage = "Tunnel đã tắt.";
                return true;
            }
        }

        public void Dispose()
        {
            StopTunnel();
        }
    }
}
