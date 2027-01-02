using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
using NexLink.Net;

namespace NexLink.Core
{
    public class AdbMdnsService
    {
        public string Name { get; set; }
        public string ServiceType { get; set; }
        public string HostPort { get; set; }
        public bool IsPairing { get; set; }
    }

    public class AdbDeviceInfo
    {
        public string Serial { get; set; }
        public string State { get; set; }
        public string Model { get; set; }
        public string Transport { get; set; }
        public int ScreenWidth { get; set; }
        public int ScreenHeight { get; set; }
        public bool UsbReverseActive { get; set; }
    }

    public class AdbStatusSnapshot
    {
        public bool AdbAvailable { get; set; }
        public string AdbPath { get; set; }
        public bool ScrcpyAvailable { get; set; }
        public string ScrcpyPath { get; set; }
        public bool UsbReverseActive { get; set; }
        public int ReverseHttpPort { get; set; }
        public int ReverseHttpsPort { get; set; }
        public List<AdbDeviceInfo> Devices { get; set; }
        public List<AdbMdnsService> MdnsServices { get; set; }
        public List<string> HotspotGateways { get; set; }
        public string UsbDiagnostic { get; set; }
        public bool MirrorRunning { get; set; }
        public string WebStreamSerial { get; set; }
        internal string ScrcpySerial { get; set; }

        internal string GetSyncSerial()
        {
            string selected = string.IsNullOrEmpty(WebStreamSerial) ? ScrcpySerial : WebStreamSerial;
            foreach (var device in Devices)
                if (device.State == "device" && (string.IsNullOrEmpty(selected) || device.Serial == selected))
                    return device.Serial;
            return null;
        }
        public bool WebStreamConnecting { get; set; }
        public bool WebStreamRunning { get; set; }
        public bool Installing { get; set; }
        public int InstallProgress { get; set; }
        public string LastMessage { get; set; }
    }

    public delegate void AdbFrameCallback(byte[] packet);
    public delegate void AdbInstallProgressCallback(bool installing, int percent, string message);

    public class AdbBridge
    {
        private readonly string _baseDir;
        private Process _scrcpyProcess;
        private string _scrcpySerial;
        private readonly object _scrcpyLock = new object();
        private volatile string _lastMessage = "";
        private volatile bool _installing = false;
        private volatile int _installProgress = 0;
        private volatile int[] _reversePorts;
        private volatile bool _webStreamRunning = false;
        private readonly object _mirrorLock = new object();
        private CancellationTokenSource _webStop;
        private volatile string _webStreamSerial = "";
        private volatile bool _webStreamConnecting;
        private Thread _webStreamThread;
        private readonly Dictionary<string, Size> _sizeCache = new Dictionary<string, Size>(StringComparer.OrdinalIgnoreCase);

        public AdbBridge(string baseDir)
        {
            _baseDir = baseDir;
        }

        public string FindExecutable(string exeName)
        {
            string toolsDir = Path.Combine(_baseDir, "tools");
            if (Directory.Exists(toolsDir))
            {
                try
                {
                    string[] found = Directory.GetFiles(toolsDir, exeName, SearchOption.AllDirectories);
                    if (found != null && found.Length > 0) return found[0];
                }
                catch { }
            }

            string androidSdk = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Android", "Sdk", "platform-tools", exeName);
            if (File.Exists(androidSdk)) return androidSdk;

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            string[] dirs = pathEnv.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < dirs.Length; i++)
            {
                try
                {
                    string candidate = Path.Combine(dirs[i].Trim(), exeName);
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }
            return null;
        }

        public AdbStatusSnapshot GetStatus()
        {
            string adbPath = FindExecutable("adb.exe");
            string scrcpyPath = FindExecutable("scrcpy.exe");
            List<AdbDeviceInfo> devices = new List<AdbDeviceInfo>();
            List<AdbMdnsService> mdns = new List<AdbMdnsService>();

            if (!string.IsNullOrEmpty(adbPath))
            {
                string output = RunCommand(adbPath, "devices -l", 3000);
                devices = ParseDevices(output);
                for (int i = 0; i < devices.Count; i++)
                {
                    if (devices[i].State == "device")
                    {
                        Size sz = GetScreenSize(adbPath, devices[i].Serial);
                        devices[i].ScreenWidth = sz.Width;
                        devices[i].ScreenHeight = sz.Height;
                    }
                }
                string mdnsOut = RunCommand(adbPath, "mdns services", 2500);
                mdns = ParseMdnsServices(mdnsOut);
            }

            string usbDiag = devices.Count == 0 ? DetectUsbAdbDriverIssue() : "";
            List<string> hotspotGateways = NetworkHelper.GetWifiGateways();
            bool usbReverseActive = false;
            int[] ports = _reversePorts;
            if (ports != null)
            {
                for (int i = 0; i < devices.Count; i++)
                {
                    if (devices[i].Transport == "USB" && devices[i].State == "device")
                    {
                        string revList = RunCommand(adbPath, SerialArg(devices[i].Serial) + "reverse --list", 1500);
                        devices[i].UsbReverseActive = HasReverse(revList, ports[0]) && (ports[1] <= 0 || HasReverse(revList, ports[1]));
                        usbReverseActive |= devices[i].UsbReverseActive;
                    }
                }
            }

            bool mirrorRunning;
            string mirrorSerial;
            lock (_scrcpyLock)
            {
                mirrorRunning = _scrcpyProcess != null && !_scrcpyProcess.HasExited;
                mirrorSerial = mirrorRunning ? _scrcpySerial : null;
            }
            return new AdbStatusSnapshot
            {
                AdbAvailable = !string.IsNullOrEmpty(adbPath),
                AdbPath = adbPath ?? "",
                ScrcpyAvailable = !string.IsNullOrEmpty(scrcpyPath),
                ScrcpyPath = scrcpyPath ?? "",
                UsbReverseActive = usbReverseActive,
                ReverseHttpPort = ports == null ? 0 : ports[0],
                ReverseHttpsPort = ports == null ? 0 : ports[1],
                Devices = devices,
                MdnsServices = mdns,
                HotspotGateways = hotspotGateways,
                UsbDiagnostic = usbDiag,
                MirrorRunning = mirrorRunning,
                ScrcpySerial = mirrorSerial,
                WebStreamSerial = _webStreamSerial,
                WebStreamConnecting = _webStreamConnecting,
                WebStreamRunning = _webStreamRunning,
                Installing = _installing,
                InstallProgress = _installProgress,
                LastMessage = _lastMessage
            };
        }

        public bool StartAutoInstall(AdbInstallProgressCallback onProgress)
        {
            lock (_scrcpyLock)
            {
                if (_installing) return false;
                _installing = true;
            }
            _installProgress = 2;
            _lastMessage = "Đang tìm phiên bản scrcpy + adb mới nhất từ GitHub...";
            if (onProgress != null) onProgress(true, _installProgress, _lastMessage);

            Thread t = new Thread(delegate()
            {
                try
                {
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    string apiJson;
                    using (WebClient wc = new WebClient())
                    {
                        wc.Headers[HttpRequestHeader.UserAgent] = "NexLinkStudio/1.0";
                        wc.Encoding = Encoding.UTF8;
                        apiJson = wc.DownloadString("https://api.github.com/repos/Genymobile/scrcpy/releases/latest");
                    }

                    string downloadUrl = ExtractWin64ZipUrl(apiJson);
                    if (string.IsNullOrEmpty(downloadUrl))
                    {
                        throw new Exception("Không tìm thấy gói scrcpy-win64 trong bản phát hành mới nhất.");
                    }

                    string toolsDir = Path.Combine(_baseDir, "tools");
                    Directory.CreateDirectory(toolsDir);
                    string zipPath = Path.Combine(toolsDir, "scrcpy-win64.zip");
                    string extractDir = Path.Combine(toolsDir, "scrcpy");

                    string zipFileName = Path.GetFileName(new Uri(downloadUrl).AbsolutePath);
                    string expectedSha256 = ExtractSha256ForAsset(apiJson, zipFileName);
                    if (string.IsNullOrEmpty(expectedSha256))
                    {
                        string sumsUrl = ExtractSha256SumsUrl(apiJson);
                        if (!string.IsNullOrEmpty(sumsUrl))
                        {
                            using (WebClient wcSums = new WebClient())
                            {
                                wcSums.Headers[HttpRequestHeader.UserAgent] = "NexLinkStudio/1.0";
                                wcSums.Encoding = Encoding.UTF8;
                                expectedSha256 = ParseSha256FromSums(wcSums.DownloadString(sumsUrl), zipFileName);
                            }
                        }
                    }
                    if (string.IsNullOrEmpty(expectedSha256))
                    {
                        throw new InvalidDataException("Không tìm thấy mã kiểm tra SHA-256 cho gói scrcpy.");
                    }

                    _installProgress = 10;
                    _lastMessage = "Đang tải gói scrcpy + adb...";
                    if (onProgress != null) onProgress(true, _installProgress, _lastMessage);

                    try
                    {
                        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(downloadUrl);
                        req.UserAgent = "NexLinkStudio/1.0";
                        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                        using (Stream rs = resp.GetResponseStream())
                        using (FileStream fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write))
                        {
                            long total = resp.ContentLength;
                            byte[] buf = new byte[32768];
                            long readSum = 0;
                            int lastPct = 10;
                            int n;
                            while ((n = rs.Read(buf, 0, buf.Length)) > 0)
                            {
                                fs.Write(buf, 0, n);
                                readSum += n;
                                if (total > 0)
                                {
                                    int pct = 10 + (int)((readSum * 75L) / total);
                                    if (pct != lastPct)
                                    {
                                        lastPct = pct;
                                        _installProgress = pct;
                                        _lastMessage = string.Format("Đang tải scrcpy + adb ({0}%)...", pct);
                                        if (onProgress != null) onProgress(true, _installProgress, _lastMessage);
                                    }
                                }
                            }
                        }

                        _installProgress = 87;
                        _lastMessage = "Đang kiểm tra toàn vẹn SHA-256...";
                        if (onProgress != null) onProgress(true, _installProgress, _lastMessage);
                        string actualSha256 = FileTransferManager.ComputeSha256Hex(zipPath);
                        if (!FileTransferManager.FixedTimeEquals(actualSha256.ToLowerInvariant(), expectedSha256.ToLowerInvariant()))
                        {
                            throw new InvalidDataException("Kiểm tra toàn vẹn SHA-256 thất bại — đã hủy giải nén scrcpy.");
                        }

                        _installProgress = 90;
                        _lastMessage = "Đang giải nén vào tools/scrcpy...";
                        if (onProgress != null) onProgress(true, _installProgress, _lastMessage);

                        InstallArchive(zipPath, extractDir);
                    }
                    finally
                    {
                        try { if (File.Exists(zipPath)) File.Delete(zipPath); } catch { }
                    }

                    _installProgress = 100;
                    _lastMessage = "Cài đặt ADB + scrcpy thành công! Hãy cắm cáp USB và bật USB Debugging.";
                }
                catch (Exception ex)
                {
                    _lastMessage = "Lỗi tải ADB/scrcpy: " + ex.Message;
                }
                finally
                {
                    _installing = false;
                    if (onProgress != null) onProgress(false, _installProgress, _lastMessage);
                }
            });
            t.IsBackground = true;
            t.Start();
            return true;
        }

        internal static void InstallArchive(string zip, string destination)
        {
            // Stage outside tools so FindExecutable cannot pick an incomplete extraction.
            string stage = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(destination)), ".scrcpy-" + Guid.NewGuid().ToString("N"));
            string backup = stage + ".old";
            try
            {
                ZipFile.ExtractToDirectory(zip, stage);
                string[] copies = Directory.GetFiles(stage, "scrcpy.exe", SearchOption.AllDirectories);
                if (copies.Length != 1 || new FileInfo(copies[0]).Length == 0)
                    throw new InvalidDataException("Gói scrcpy không hợp lệ.");
                string adb = Path.Combine(Path.GetDirectoryName(copies[0]), "adb.exe");
                if (!File.Exists(adb) || new FileInfo(adb).Length == 0)
                    throw new InvalidDataException("Gói scrcpy thiếu adb.exe.");
                if (Directory.Exists(destination)) Directory.Move(destination, backup);
                try { Directory.Move(stage, destination); }
                catch
                {
                    if (Directory.Exists(backup)) Directory.Move(backup, destination);
                    throw;
                }
            }
            finally
            {
                try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
            }
            try { if (Directory.Exists(backup)) Directory.Delete(backup, true); } catch { }
        }

        public static string ExtractWin64ZipUrl(string releaseJson)
        {
            if (string.IsNullOrEmpty(releaseJson)) return null;
            Match m = Regex.Match(releaseJson, @"https://[^""'\s]+scrcpy-win64[^""'\s]*\.zip", RegexOptions.IgnoreCase);
            return m.Success ? m.Value : null;
        }

        public static string ExtractSha256SumsUrl(string releaseJson)
        {
            if (string.IsNullOrEmpty(releaseJson)) return null;
            Match m = Regex.Match(releaseJson, @"https://[^""'\s]+SHA256SUMS\.txt", RegexOptions.IgnoreCase);
            return m.Success ? m.Value : null;
        }

        public static string ExtractSha256ForAsset(string releaseJson, string assetName)
        {
            if (string.IsNullOrEmpty(releaseJson) || string.IsNullOrEmpty(assetName)) return null;
            try
            {
                Dictionary<string, object> parsed = NexLink.Net.Protocol.ParseJson(releaseJson);
                object rawAssets;
                if (parsed.TryGetValue("assets", out rawAssets) && rawAssets is object[])
                {
                    foreach (object item in (object[])rawAssets)
                    {
                        Dictionary<string, object> asset = item as Dictionary<string, object>;
                        if (asset == null) continue;
                        string name = NexLink.Net.Protocol.GetString(asset, "name", "");
                        if (!string.Equals(name, assetName, StringComparison.OrdinalIgnoreCase)) continue;
                        string digest = NexLink.Net.Protocol.GetString(asset, "digest", "");
                        if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                        {
                            string hex = digest.Substring(7).Trim();
                            if (Regex.IsMatch(hex, "^[0-9a-fA-F]{64}$")) return hex.ToLowerInvariant();
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        public static string ParseSha256FromSums(string sumsText, string assetName)
        {
            if (string.IsNullOrEmpty(sumsText) || string.IsNullOrEmpty(assetName)) return null;
            string[] lines = sumsText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string line in lines)
            {
                Match m = Regex.Match(line.Trim(), @"^([0-9a-fA-F]{64})\s+\*?(\S+)$");
                if (m.Success && string.Equals(Path.GetFileName(m.Groups[2].Value), assetName, StringComparison.OrdinalIgnoreCase))
                {
                    return m.Groups[1].Value.ToLowerInvariant();
                }
            }
            return null;
        }

        public bool LaunchScrcpy(string serial, int maxSize, int maxFps, bool turnScreenOff)
        {
            string scrcpyPath = FindExecutable("scrcpy.exe");
            if (string.IsNullOrEmpty(scrcpyPath))
            {
                _lastMessage = "Chưa có scrcpy.exe. Hãy bấm nút Tải & Cài tự động.";
                return false;
            }

            StringBuilder args = new StringBuilder();
            if (!string.IsNullOrEmpty(serial))
            {
                args.AppendFormat("-s \"{0}\" ", serial);
            }
            if (maxSize > 0)
            {
                args.AppendFormat("--max-size={0} ", maxSize);
            }
            if (maxFps > 0)
            {
                args.AppendFormat("--max-fps={0} ", maxFps);
            }
            if (turnScreenOff)
            {
                args.Append("--turn-screen-off ");
            }
            args.Append("--window-title=\"NexLink Android Control (60fps)\"");

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = scrcpyPath;
                psi.Arguments = args.ToString();
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = Path.GetDirectoryName(scrcpyPath);
                lock (_scrcpyLock)
                {
                    if (!StopScrcpy()) return false;
                    _scrcpyProcess = Process.Start(psi);
                    _scrcpySerial = serial;
                    if (_scrcpyProcess.WaitForExit(1200))
                    {
                        _lastMessage = "scrcpy đã thoát (mã " + _scrcpyProcess.ExitCode + ").";
                        _scrcpyProcess.Dispose();
                        _scrcpyProcess = null;
                        _scrcpySerial = null;
                        return false;
                    }
                    _lastMessage = "Đã khởi chạy scrcpy.";
                    return true;
                }
            }
            catch (Exception ex)
            {
                _lastMessage = "Không mở được scrcpy: " + ex.Message;
                return false;
            }
        }

        public bool StartWebMirror(string serial, AdbFrameCallback onFrame, Action onStopped = null)
        {
            lock (_mirrorLock)
            {
                StopWebMirror();
                string adbPath = FindExecutable("adb.exe");
                if (string.IsNullOrEmpty(adbPath))
                {
                    _lastMessage = "Không tìm thấy adb.exe.";
                    return false;
                }
                _webStop = new CancellationTokenSource();
                var token = _webStop.Token;
                _webStreamSerial = serial;
                _webStreamConnecting = true;
                _lastMessage = "Đang chờ hình từ ADB...";
                _webStreamThread = new Thread(delegate()
                {
                    try
                    {
                        while (!token.IsCancellationRequested)
                        {
                            int w, h;
                            byte[] jpg = CaptureJpegViaAdb(adbPath, serial, token, out w, out h);
                            uint ts = (uint)(Environment.TickCount & 0x7FFFFFFF);
                            byte[] pkt = Protocol.PackMediaFrame(Protocol.FRAME_PHONE_MIRROR, w, h, ts, jpg);
                            token.ThrowIfCancellationRequested();
                            if (_webStreamConnecting)
                            {
                                _lastMessage = "Đang chiếu hình từ ADB.";
                                _webStreamRunning = true;
                                _webStreamConnecting = false;
                            }
                            onFrame(pkt);
                            if (token.WaitHandle.WaitOne(80)) break;
                        }
                    }
                    catch (Exception ex)
                    {
                        if (!token.IsCancellationRequested) _lastMessage = "Không nhận được hình ADB: " + ex.Message;
                    }
                    finally
                    {
                        _webStreamSerial = "";
                        _webStreamRunning = false;
                        _webStreamConnecting = false;
                        try { if (onStopped != null) onStopped(); }
                        catch (Exception ex) { _lastMessage = ex.Message; }
                    }
                });
                _webStreamThread.IsBackground = true;
                _webStreamThread.Start();
                return true;
            }
        }

        public void StopWebMirror()
        {
            lock (_mirrorLock)
            {
                if (_webStop == null) return;
                _webStop.Cancel();
                if (_webStreamThread != Thread.CurrentThread) _webStreamThread.Join();
                _webStop.Dispose();
                _webStop = null;
                _webStreamThread = null;
                _webStreamSerial = "";
                _webStreamRunning = false;
                _webStreamConnecting = false;
                _lastMessage = "Đã dừng chiếu hình ADB.";
            }
        }

        public bool StopScrcpy()
        {
            lock (_scrcpyLock)
            {
                if (_scrcpyProcess == null) return true;
                try
                {
                    if (!_scrcpyProcess.HasExited) _scrcpyProcess.Kill();
                    if (!_scrcpyProcess.WaitForExit(1500)) throw new TimeoutException();
                    _scrcpyProcess.Dispose();
                    _scrcpyProcess = null;
                    _scrcpySerial = null;
                    _lastMessage = "Đã dừng scrcpy.";
                    return true;
                }
                catch (Exception ex)
                {
                    _lastMessage = "Không dừng được scrcpy: " + ex.Message;
                    return false;
                }
            }
        }

        public bool TryGetScrcpyWindow(out IntPtr hwnd)
        {
            return TryGetScrcpyWindow(null, out hwnd);
        }

        public bool TryGetScrcpyWindow(string serial, out IntPtr hwnd)
        {
            hwnd = IntPtr.Zero;
            lock (_scrcpyLock)
            {
                if (!string.IsNullOrEmpty(serial) && serial != _scrcpySerial) return false;
                try
                {
                    if (_scrcpyProcess != null && !_scrcpyProcess.HasExited)
                    {
                        _scrcpyProcess.Refresh();
                        hwnd = _scrcpyProcess.MainWindowHandle;
                        return hwnd != IntPtr.Zero;
                    }
                }
                catch { }
                return false;
            }
        }

        public string DisconnectDevice(string serial)
        {
            bool ok;
            return DisconnectDevice(serial, out ok);
        }

        public string DisconnectDevice(string serial, out bool ok)
        {
            StopWebMirror();
            ok = StopScrcpy();
            if (!ok) return _lastMessage;
            if (!string.IsNullOrEmpty(serial) && IsWireless(serial))
            {
                string adbPath = FindExecutable("adb.exe");
                ok = false;
                if (string.IsNullOrEmpty(adbPath)) return "adb.exe not found.";
                string res;
                ok = ProcessRunner.TryRun(adbPath, string.Format("disconnect \"{0}\"", serial.Trim()), 4000, out res)
                    && res.TrimStart().StartsWith("disconnected", StringComparison.OrdinalIgnoreCase);
                _lastMessage = string.IsNullOrWhiteSpace(res) ? "Chưa xác nhận ngắt kết nối ADB." : res.Trim();
                return _lastMessage;
            }
            _lastMessage = "Đã dừng chế độ điều khiển. (Nếu cắm cáp USB, có thể rút cáp hoặc chọn thiết bị khác).";
            return _lastMessage;
        }

        public bool SendTap(string serial, double normX, double normY)
        {
            string adbPath = FindExecutable("adb.exe");
            if (string.IsNullOrEmpty(adbPath)) return false;
            Size sz = GetScreenSize(adbPath, serial);
            int x = Math.Max(0, Math.Min(sz.Width - 1, (int)Math.Round(normX * sz.Width)));
            int y = Math.Max(0, Math.Min(sz.Height - 1, (int)Math.Round(normY * sz.Height)));
            return ExecuteInput(adbPath, SerialArg(serial) + string.Format("shell input tap {0} {1}", x, y));
        }

        public bool SendSwipe(string serial, double nx1, double ny1, double nx2, double ny2, int durationMs)
        {
            string adbPath = FindExecutable("adb.exe");
            if (string.IsNullOrEmpty(adbPath)) return false;
            Size sz = GetScreenSize(adbPath, serial);
            int x1 = Math.Max(0, Math.Min(sz.Width - 1, (int)Math.Round(nx1 * sz.Width)));
            int y1 = Math.Max(0, Math.Min(sz.Height - 1, (int)Math.Round(ny1 * sz.Height)));
            int x2 = Math.Max(0, Math.Min(sz.Width - 1, (int)Math.Round(nx2 * sz.Width)));
            int y2 = Math.Max(0, Math.Min(sz.Height - 1, (int)Math.Round(ny2 * sz.Height)));
            int dur = Math.Max(80, Math.Min(1500, durationMs));
            return ExecuteInput(adbPath, SerialArg(serial) + string.Format("shell input swipe {0} {1} {2} {3} {4}", x1, y1, x2, y2, dur));
        }

        public bool SendKeyEvent(string serial, int keyCode)
        {
            string adbPath = FindExecutable("adb.exe");
            if (string.IsNullOrEmpty(adbPath)) return false;
            return ExecuteInput(adbPath, SerialArg(serial) + string.Format("shell input keyevent {0}", keyCode));
        }

        public bool SendText(string serial, string text)
        {
            string adbPath = FindExecutable("adb.exe");
            if (string.IsNullOrEmpty(adbPath) || string.IsNullOrEmpty(text)) return false;
            string escaped = EscapeAdbInputText(text);
            return ExecuteInput(adbPath, SerialArg(serial) + "shell input text \"" + escaped + "\"");
        }

        public bool OpenUrl(string serial, string url)
        {
            string adbPath = FindExecutable("adb.exe");
            if (string.IsNullOrEmpty(adbPath) || string.IsNullOrEmpty(url)) return false;
            string cleaned = url.Replace("\r", "").Replace("\n", "").Trim();
            if (!cleaned.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !cleaned.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return false;
            string safe = QuoteShellPath(cleaned);
            return ExecuteInput(adbPath, SerialArg(serial) + "shell am start -a android.intent.action.VIEW -d \"" + safe + "\"");
        }

        public static string EscapeAdbInputText(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\r' || c == '\n' || c == '\0') continue;
                if (c == ' ') sb.Append("%s");
                else if ("\\&|;()<>*$`'\"".IndexOf(c) >= 0) sb.Append('\\').Append(c);
                else sb.Append(c);
            }
            return sb.ToString();
        }

        public static Size ParseWmSize(string output)
        {
            if (!string.IsNullOrEmpty(output))
            {
                MatchCollection matches = Regex.Matches(output, @"(\d+)x(\d+)");
                if (matches.Count > 0)
                {
                    Match last = matches[matches.Count - 1];
                    int w, h;
                    if (int.TryParse(last.Groups[1].Value, out w) && int.TryParse(last.Groups[2].Value, out h) && w > 0 && h > 0)
                    {
                        return new Size(w, h);
                    }
                }
            }
            return new Size(1080, 2400);
        }

        public Size GetScreenSize(string adbPath, string serial)
        {
            string key = serial ?? "default";
            lock (_sizeCache)
            {
                Size cached;
                if (_sizeCache.TryGetValue(key, out cached)) return cached;
            }
            string outStr = RunCommand(adbPath, SerialArg(serial) + "shell wm size", 2000);
            Size sz = ParseWmSize(outStr);
            lock (_sizeCache)
            {
                _sizeCache[key] = sz;
            }
            return sz;
        }

        public string EnableUsbReverse(string serial, int httpPort, int httpsPort, out bool ok)
        {
            ok = false;
            string adbPath = FindExecutable("adb.exe");
            if (string.IsNullOrEmpty(adbPath)) return "adb.exe not found.";
            string prefix = SerialArg(serial) + "reverse ";
            _reversePorts = new[] { httpPort, httpsPort };
            string result;
            ok = ProcessRunner.TryRun(adbPath, prefix + string.Format("tcp:{0} tcp:{0}", httpPort), 4000, out result)
                && (httpsPort <= 0 || ProcessRunner.TryRun(adbPath, prefix + string.Format("tcp:{0} tcp:{0}", httpsPort), 3000, out result))
                && ProcessRunner.TryRun(adbPath, prefix + "--list", 2500, out result)
                && HasReverse(result, httpPort) && (httpsPort <= 0 || HasReverse(result, httpsPort));
            _lastMessage = ok
                ? string.Format("Đã mở cầu nối USB. Trên ĐT mở: http://127.0.0.1:{0}/mobile", httpPort)
                : ("Không xác nhận được tất cả cổng USB reverse: " + result.Trim());
            return _lastMessage;
        }

        private static bool HasReverse(string list, int port)
        {
            return Regex.IsMatch(list, @"(?m)(?:^|[ \t])tcp:" + port + @"[ \t]+tcp:" + port + @"[ \t]*\r?$");
        }

        private static string QuoteShellPath(string value)
        {
            return "'" + value.Replace("'", "'\\''").Replace("\"", "\\\"") + "'";
        }

        public string GetNewestPhoneMediaPath(string adbPath, string serial)
        {
            if (string.IsNullOrEmpty(adbPath)) return "";
            const string screenshots = "/sdcard/Pictures/Screenshots";
            const string camera = "/sdcard/DCIM/Camera";
            string shell = SerialArg(serial) + "shell ";
            string shot = PickNewestImageFile(screenshots, RunCommand(adbPath, shell + "ls -1t " + screenshots + " 2>/dev/null", 2500));
            string photo = PickNewestImageFile(camera, RunCommand(adbPath, shell + "ls -1t " + camera + " 2>/dev/null", 2500));
            if (shot.Length == 0) return photo;
            if (photo.Length == 0) return shot;
            string compare = "if [ " + QuoteShellPath(photo) + " -nt " + QuoteShellPath(shot) + " ]; then echo camera; else echo screenshot; fi";
            string newer = RunCommand(adbPath, shell + "\"" + compare + "\"", 2500);
            if (string.IsNullOrWhiteSpace(newer)) return "";
            return newer.Trim() == "camera" ? photo : shot;
        }

        public static string PickNewestImageFile(string dir, string lsOutput)
        {
            if (string.IsNullOrEmpty(lsOutput)) return "";
            string[] lines = lsOutput.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string f = lines[i].Trim();
                if (f.IndexOfAny(new char[] { '/', '"', '\\' }) >= 0) continue;
                if (f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                    f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                    f.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    return dir.TrimEnd('/') + "/" + f;
                }
            }
            return "";
        }

        public byte[] PullFileBytes(string adbPath, string serial, string remotePath)
        {
            if (string.IsNullOrEmpty(adbPath) || string.IsNullOrEmpty(remotePath)) return null;
            string tmp = Path.Combine(Path.GetTempPath(), "nexlink_pull_" + Guid.NewGuid().ToString("N") + Path.GetExtension(remotePath));
            try
            {
                string output;
                if (!ProcessRunner.TryRun(adbPath, SerialArg(serial) + string.Format("pull \"{0}\" \"{1}\"", remotePath.Replace("\"", ""), tmp), 8000, out output)) return null;
                if (File.Exists(tmp))
                {
                    FileInfo fi = new FileInfo(tmp);
                    if (fi.Length > 32 && fi.Length <= 12 * 1024 * 1024)
                    {
                        return File.ReadAllBytes(tmp);
                    }
                }
            }
            catch { }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
            return null;
        }

        public string EnableWirelessAdb(string serial)
        {
            bool ok;
            return EnableWirelessAdb(serial, out ok);
        }

        public string EnableWirelessAdb(string serial, out bool ok)
        {
            ok = false;
            string adbPath = FindExecutable("adb.exe");
            if (string.IsNullOrEmpty(adbPath)) return "adb.exe not found.";
            string res;
            ok = ProcessRunner.TryRun(adbPath, SerialArg(serial) + "tcpip 5555", 5000, out res)
                && res.IndexOf("restarting in TCP mode", StringComparison.OrdinalIgnoreCase) >= 0;
            if (ok)
            {
                List<string> gws = NetworkHelper.GetWifiGateways();
                string gwHint = gws.Count > 0 ? (" Nếu ĐT đang phát Hotspot, bấm kết nối " + gws[0] + ":5555!") : "";
                _lastMessage = "Đã mở cổng ADB 5555 thành công! Giờ có thể rút cáp USB." + gwHint;
            }
            else
            {
                _lastMessage = string.IsNullOrWhiteSpace(res) ? "Không xác nhận được chế độ TCP/IP." : res.Trim();
            }
            return _lastMessage;
        }

        public static bool OpenUsbDriverTools()
        {
            bool ok = true;
            try { using (Process.Start("explorer.exe", "ms-settings:windowsupdate-optionalupdates")) { } } catch { ok = false; }
            try { using (Process.Start("devmgmt.msc")) { } } catch { ok = false; }
            return ok;
        }

        public string ConnectWirelessAdb(string hostPort, out bool ok)
        {
            ok = false;
            string adbPath = FindExecutable("adb.exe");
            if (string.IsNullOrEmpty(adbPath)) return "adb.exe not found.";
            if (string.IsNullOrEmpty(hostPort)) return "Cần nhập IP:Cổng kết nối.";
            string target = hostPort.Contains(":") ? hostPort.Trim() : (hostPort.Trim() + ":5555");
            string res;
            bool success = ProcessRunner.TryRun(adbPath, string.Format("connect \"{0}\"", target), 6000, out res);
            _lastMessage = res.Trim();
            ok = success && _lastMessage.IndexOf("connected to", StringComparison.OrdinalIgnoreCase) >= 0 &&
                 _lastMessage.IndexOf("cannot connect", StringComparison.OrdinalIgnoreCase) < 0 &&
                 _lastMessage.IndexOf("failed", StringComparison.OrdinalIgnoreCase) < 0;
            return _lastMessage;
        }

        public string ConnectWirelessAdb(string hostPort)
        {
            bool ok;
            return ConnectWirelessAdb(hostPort, out ok);
        }

        public string PairWirelessAdb(string hostPort, string pairingCode, out bool ok)
        {
            ok = false;
            string adbPath = FindExecutable("adb.exe");
            if (string.IsNullOrEmpty(adbPath)) return "adb.exe not found.";
            if (string.IsNullOrEmpty(hostPort) || string.IsNullOrEmpty(pairingCode))
            {
                return "Cần nhập đủ IP:Cổng và Mã ghép đôi 6 số.";
            }
            string target = hostPort.Trim().Replace("\"", "");
            string code = pairingCode.Trim().Replace("\"", "");
            string res;
            bool success = ProcessRunner.TryRun(adbPath, string.Format("pair \"{0}\" \"{1}\"", target, code), 8000, out res);
            _lastMessage = res.Trim();
            ok = success && _lastMessage.IndexOf("Successfully paired", StringComparison.OrdinalIgnoreCase) >= 0;
            return _lastMessage;
        }

        public string PairWirelessAdb(string hostPort, string pairingCode)
        {
            bool ok;
            return PairWirelessAdb(hostPort, pairingCode, out ok);
        }

        public static List<AdbMdnsService> ParseMdnsServices(string mdnsOutput)
        {
            List<AdbMdnsService> list = new List<AdbMdnsService>();
            if (string.IsNullOrEmpty(mdnsOutput)) return list;
            string[] lines = mdnsOutput.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.StartsWith("List of discovered", StringComparison.OrdinalIgnoreCase)) continue;
                string[] parts = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 3)
                {
                    string svcType = parts[1];
                    list.Add(new AdbMdnsService
                    {
                        Name = parts[0],
                        ServiceType = svcType,
                        HostPort = parts[2],
                        IsPairing = svcType.IndexOf("pairing", StringComparison.OrdinalIgnoreCase) >= 0
                    });
                }
            }
            return list;
        }

        public static string DetectUsbAdbDriverIssue()
        {
            try
            {
                using (RegistryKey usbRoot = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB"))
                {
                    if (usbRoot == null) return "";
                    string[] vidKeys = usbRoot.GetSubKeyNames();
                    for (int i = 0; i < vidKeys.Length; i++)
                    {
                        if (!vidKeys[i].StartsWith("VID_", StringComparison.OrdinalIgnoreCase)) continue;
                        using (RegistryKey vidKey = usbRoot.OpenSubKey(vidKeys[i]))
                        {
                            if (vidKey == null) continue;
                            string[] instKeys = vidKey.GetSubKeyNames();
                            for (int j = 0; j < instKeys.Length; j++)
                            {
                                using (RegistryKey inst = vidKey.OpenSubKey(instKeys[j]))
                                {
                                    if (inst == null) continue;
                                    string friendly = (inst.GetValue("FriendlyName") ?? "").ToString();
                                    string svc = (inst.GetValue("Service") ?? "").ToString();
                                    if (string.Equals(friendly, "ADB Interface", StringComparison.OrdinalIgnoreCase) &&
                                        string.Equals(svc, "WINUSB", StringComparison.OrdinalIgnoreCase))
                                    {
                                        using (RegistryKey dp = inst.OpenSubKey("Device Parameters"))
                                        {
                                            object guids = dp != null ? dp.GetValue("DeviceInterfaceGUIDs") : null;
                                            if (guids == null)
                                            {
                                                return "Windows đang nhận cổng USB 'ADB Interface' bằng WinUsb mặc định (chưa có Android USB Driver nên adb không đọc được). Khuyên dùng Kết nối Không dây (Wireless Debugging) ngay bên dưới — không cần driver hay cáp USB!";
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        private static bool IsWireless(string serial)
        {
            return serial.Contains(":") || serial.IndexOf("_adb-tls-connect", StringComparison.OrdinalIgnoreCase) >= 0
                || serial.IndexOf("_adb._tcp", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static List<AdbDeviceInfo> ParseDevices(string adbOutput)
        {
            List<AdbDeviceInfo> list = new List<AdbDeviceInfo>();
            if (string.IsNullOrEmpty(adbOutput)) return list;

            string[] lines = adbOutput.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase)) continue;
                if (line.StartsWith("*")) continue;

                string[] tokens = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length >= 2)
                {
                    AdbDeviceInfo info = new AdbDeviceInfo();
                    info.Serial = tokens[0];
                    info.State = tokens[1];
                    info.Model = "Android Device";
                    info.Transport = IsWireless(info.Serial) ? "Wi-Fi" : "USB";
                    if (info.Serial.StartsWith("emulator-", StringComparison.OrdinalIgnoreCase)) info.Transport = "Emulator";
                    for (int t = 2; t < tokens.Length; t++)
                    {
                        if (tokens[t].StartsWith("usb:", StringComparison.OrdinalIgnoreCase)) info.Transport = "USB";
                        if (tokens[t].StartsWith("model:", StringComparison.OrdinalIgnoreCase))
                        {
                            info.Model = tokens[t].Substring(6).Replace('_', ' ');
                        }
                    }
                    list.Add(info);
                }
            }
            return list;
        }

        private static byte[] CaptureJpegViaAdb(string adbPath, string serial, CancellationToken token, out int outW, out int outH)
        {
            using (MemoryStream inMs = new MemoryStream())
            {
                string error;
                if (!ProcessRunner.TryRun(adbPath, SerialArg(serial) + "exec-out screencap -p", 5000, out error, inMs, token))
                    throw new IOException(error.Trim());
                if (inMs.Length < 100) throw new InvalidDataException("Ảnh chụp trống.");
                inMs.Position = 0;
                using (Image src = Image.FromStream(inMs))
                {
                    int maxH = 960;
                    int dstW = src.Width;
                    int dstH = src.Height;
                    if (dstH > maxH)
                    {
                        dstH = maxH;
                        dstW = Math.Max(1, (int)Math.Round(src.Width * ((double)maxH / src.Height)));
                    }
                    outW = dstW;
                    outH = dstH;

                    using (Bitmap bmp = new Bitmap(dstW, dstH))
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.DrawImage(src, 0, 0, dstW, dstH);
                        using (MemoryStream outMs = new MemoryStream())
                        {
                            bmp.Save(outMs, ImageFormat.Jpeg);
                            return outMs.ToArray();
                        }
                    }
                }
            }
        }

        public static bool IsValidSerial(string serial)
        {
            return !string.IsNullOrEmpty(serial) && Regex.IsMatch(serial, @"^[A-Za-z0-9._:\-\[\]]+$");
        }

        private static string SerialArg(string serial)
        {
            if (string.IsNullOrEmpty(serial)) return "";
            if (!IsValidSerial(serial)) throw new ArgumentException("ADB serial không hợp lệ.");
            return string.Format("-s \"{0}\" ", serial);
        }

        private static bool ExecuteInput(string exe, string args)
        {
            string output;
            return ProcessRunner.TryRun(exe, args, 3500, out output)
                && !Regex.IsMatch(output, @"(?im)^\s*(error[: ]|exception|securityexception|java\.lang\.SecurityException|failed)");
        }

        private static string RunCommand(string exe, string args, int timeoutMs)
        {
            string output;
            return ProcessRunner.TryRun(exe, args, timeoutMs, out output) ? output : "";
        }
    }
}
