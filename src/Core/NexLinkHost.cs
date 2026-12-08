using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using NexLink.Net;

namespace NexLink.Core
{
    /// <summary>
    /// Central orchestrator combining HTTP/WebSocket server, ScreenStreamer, InputInjector,
    /// ClipboardBridge, FileTransferManager, and AdbBridge.
    /// </summary>
    public class NexLinkHost
    {
        private const uint ES_CONTINUOUS = 0x80000000;
        private const uint ES_DISPLAY_REQUIRED = 0x00000002;
        private const uint ES_SYSTEM_REQUIRED = 0x00000001;

        [DllImport("kernel32.dll")]
        private static extern uint SetThreadExecutionState(uint esFlags);

        private readonly string _webDir;
        private readonly string _dataDir;
        private readonly HttpWebSocketServer _server;
        private readonly ScreenStreamer _streamer;
        private readonly FileTransferManager _files;
        private readonly AdbBridge _adb;
        private readonly DeckProfileManager _deckProfiles;
        private readonly AudioStreamer _audio;
        private readonly NexLink.Ui.LaserController _laser;
        private readonly EdgeSwitchService _edgeSwitch;
        private readonly TunnelManager _tunnel;
        private readonly PowerTimerService _powerTimer;
        private readonly SecurityAuditLog _audit;
        private readonly MotionDetector _motionDetector = new MotionDetector();
        private readonly ReplayBufferService _replay;
        private readonly AppSettingsManager _settings;
        private ExtendedDisplayService _extended;

        private readonly object _stateLock = new object();
        private readonly Dictionary<string, bool> _sessions = new Dictionary<string, bool>(StringComparer.Ordinal);
        private readonly Dictionary<string, AuthFailBucket> _authFailures = new Dictionary<string, AuthFailBucket>(StringComparer.OrdinalIgnoreCase);

        private class AuthFailBucket
        {
            public int Count;
            public DateTime WindowStartUtc;
            public DateTime LockedUntilUtc;
        }

        private string _pin;
        private string _viewerPin;
        private bool _pinRequired = true;
        private long _authEpoch = 0;
        private long _panicEpoch = 0;
        private volatile bool _running = false;
        private string _lastClipboard = "";
        private double _actualFps = 0;
        private long _bytesPerSec = 0;
        private string _lastPhoneSnapshotName = "";
        private ActiveWindowSnapshot _lastActiveWindow = new ActiveWindowSnapshot { ProcessName = "", WindowTitle = "", Profile = "Default" };
        private AndroidBatteryInfo _lastBattery = new AndroidBatteryInfo { Level = -1 };
        private List<AndroidNotificationItem> _lastNotifications = new List<AndroidNotificationItem>();
        private readonly object _camLock = new object();
        private byte[] _lastPhoneMirrorJpeg = null;
        private DateTime _lastPhoneMirrorUtc = DateTime.MinValue;
        private string _activeCamClientId = "";
        private string _studioMode = "both"; // screen | cam | both
        private volatile bool _keepAwake = false;
        private volatile bool _proximityLock = false;
        private int _proximityDelaySec = 15;
        private bool _everHadMobile = false;
        private DateTime _allMobileLostUtc = DateTime.MinValue;
        private bool _proximityTriggered = false;
        private volatile bool _motionAlertEnabled = false;
        private DateTime _lastMotionAlertUtc = DateTime.MinValue;
        private volatile bool _autoPhotoClip = true;
        private string _lastAutoPhotoPath = "";
        private string _lastUsbReversedSerial = "";
        private string _teleprompterText = "";
        private int _teleprompterSpeed = 40;
        private bool _teleprompterRunning = false;

        public NexLinkHost(int port, string webDir, string dataDir, string initialPin)
        {
            _webDir = Path.GetFullPath(webDir);
            _dataDir = Path.GetFullPath(dataDir);
            Directory.CreateDirectory(_dataDir);

            _server = new HttpWebSocketServer(port);
            _settings = new AppSettingsManager(_dataDir);
            AppSettingsData cfg = _settings.GetSnapshot();
            _streamer = new ScreenStreamer();
            _streamer.Quality = cfg.Quality;
            _streamer.MaxWidth = cfg.MaxWidth;
            _streamer.TargetFps = cfg.TargetFps;
            _streamer.FocusActiveWindow = cfg.FocusActiveWindow;

            _files = new FileTransferManager(_dataDir);
            if (!string.IsNullOrEmpty(cfg.CustomFilesRoot))
            {
                _files.SetBaseRoot(cfg.CustomFilesRoot);
            }
            _replay = new ReplayBufferService(Math.Max(32, cfg.ReplayMaxMb) * 1024L * 1024L, 30);
            _replay.SetEnabled(cfg.ReplayEnabled);
            _adb = new AdbBridge(AppDomain.CurrentDomain.BaseDirectory);
            _deckProfiles = new DeckProfileManager(_dataDir);
            _audio = new AudioStreamer();
            _laser = new NexLink.Ui.LaserController();
            _audit = new SecurityAuditLog();
            _tunnel = new TunnelManager(AppDomain.CurrentDomain.BaseDirectory);
            _powerTimer = new PowerTimerService(delegate(string act, int rem)
            {
                BroadcastEvent("power_timer", new Dictionary<string, object>
                {
                    { "action", act ?? "" },
                    { "remainingSeconds", rem }
                });
            });
            _edgeSwitch = new EdgeSwitchService(_streamer, _adb, delegate(bool active, bool inPhone, double vx, double vy, string edge)
            {
                BroadcastEvent("edge_state", new Dictionary<string, object>
                {
                    { "enabled", active },
                    { "inPhone", inPhone },
                    { "vx", vx },
                    { "vy", vy },
                    { "edge", edge }
                });
            });
            _extended = new ExtendedDisplayService(_streamer, _edgeSwitch, _dataDir, delegate(string kind, string message, int count)
            {
                BroadcastEvent("extended_notice", new Dictionary<string, object>
                {
                    { "kind", kind },
                    { "message", message },
                    { "count", count }
                });
                BroadcastStatus();
            });

            if (!string.IsNullOrEmpty(initialPin))
            {
                _pin = initialPin;
            }
            else if (cfg.KeepFixedPin && !string.IsNullOrEmpty(cfg.FixedPin))
            {
                _pin = cfg.FixedPin;
            }
            else
            {
                _pin = GenerateCryptoPin(null);
            }
            _pinRequired = cfg.PinRequired;
            _proximityLock = cfg.ProximityLock;
            _proximityDelaySec = cfg.ProximityDelaySec;
            _autoPhotoClip = cfg.AutoPhotoClip;
            if (cfg.KeepAwake) SetKeepAwake(true);
            if (cfg.EdgeSwitchEnabled) _edgeSwitch.Configure(true, cfg.EdgeSwitchSide, "");
            else _edgeSwitch.Configure(false, cfg.EdgeSwitchSide, "");
            _viewerPin = GenerateViewerPin(_pin);

            _server.OnHttpPreCheck = PreCheckHttp;
            _server.OnHttpRequest = HandleHttp;
            _server.OnHttpStream = HandleHttpStream;
            _server.OnWsConnected = HandleWsConnected;
            _server.OnWsText = HandleWsText;
            _server.OnWsBinary = HandleWsBinary;
            _server.OnWsDisconnected = HandleWsDisconnected;
        }

        public int HttpPort { get { return _server.HttpPort; } }
        public int HttpsPort { get { return _server.HttpsPort; } }
        public bool HttpsRunning { get { return _server.HttpsRunning; } }
        public string Pin { get { lock (_stateLock) { return _pin; } } }
        public bool PinRequired { get { lock (_stateLock) { return _pinRequired; } } }
        public ScreenStreamer Streamer { get { return _streamer; } }
        public FileTransferManager Files { get { return _files; } }
        public AdbBridge Adb { get { return _adb; } }

        public void Start()
        {
            if (_running) return;
            _running = true;
            _server.Start();
            try
            {
                if (_settings.GetSnapshot().AutoStartHttps)
                {
                    string httpsErr;
                    EnableHttps(out httpsErr);
                }
            }
            catch { }
            try { _extended.StartHotkeys(); } catch { }

            Thread streamThread = new Thread(StreamLoop);
            streamThread.IsBackground = true;
            streamThread.Start();

            Thread clipThread = new Thread(ClipboardLoop);
            clipThread.IsBackground = true;
            clipThread.Start();

            Thread audioThread = new Thread(AudioLoop);
            audioThread.IsBackground = true;
            audioThread.Start();

            Thread smartThread = new Thread(SmartWatcherLoop);
            smartThread.IsBackground = true;
            smartThread.Start();
        }

        public void Stop()
        {
            _running = false;
            try { SetThreadExecutionState(ES_CONTINUOUS); } catch { }
            try { _extended.Dispose(); } catch { }
            try { _tunnel.Dispose(); } catch { }
            try { _powerTimer.Dispose(); } catch { }
            try { _edgeSwitch.Dispose(); } catch { }
            try { _laser.Dispose(); } catch { }
            try { _audio.Dispose(); } catch { }
            try { _streamer.Dispose(); } catch { }
            _server.Stop();
        }

        public bool EnableHttps(out string error)
        {
            List<NetAddressOption> addrs = NetworkHelper.GetLanAddresses();
            string[] ips = new string[addrs.Count];
            for (int i = 0; i < addrs.Count; i++) ips[i] = addrs[i].Ip;
            System.Security.Cryptography.X509Certificates.X509Certificate2 cert =
                CertHelper.EnsureSelfSignedCert(_dataDir, ips, out error);
            if (cert == null) return false;
            return _server.StartHttps(_server.HttpPort + 1, cert, out error);
        }

        public void DisableHttps()
        {
            _server.StopHttps();
        }

        public string RotatePin()
        {
            lock (_stateLock)
            {
                _pin = GenerateCryptoPin(null);
                _sessions.Clear();
                Interlocked.Increment(ref _authEpoch);
                return _pin;
            }
        }

        private static string GenerateCryptoPin(string avoidPin)
        {
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                byte[] buf = new byte[4];
                for (int i = 0; i < 32; i++)
                {
                    rng.GetBytes(buf);
                    uint val = BitConverter.ToUInt32(buf, 0);
                    string cand = (1000 + (int)(val % 9000)).ToString();
                    if (cand != avoidPin) return cand;
                }
            }
            return avoidPin == "8080" ? "7391" : "8080";
        }

        private static string GenerateCryptoToken()
        {
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                byte[] buf = new byte[24];
                rng.GetBytes(buf);
                return BitConverter.ToString(buf).Replace("-", "").ToLowerInvariant();
            }
        }

        private static string GenerateViewerPin(string mainPin)
        {
            return GenerateCryptoPin(mainPin);
        }

        private static string GetClientAuditIp(HttpRequestData req)
        {
            if (req == null) return "unknown";
            if (req.Headers != null)
            {
                string cfIp;
                if (req.Headers.TryGetValue("cf-connecting-ip", out cfIp) && !string.IsNullOrEmpty(cfIp))
                {
                    return cfIp.Trim();
                }
                string xff;
                if (req.Headers.TryGetValue("x-forwarded-for", out xff) && !string.IsNullOrEmpty(xff))
                {
                    int comma = xff.IndexOf(',');
                    return (comma > 0 ? xff.Substring(0, comma) : xff).Trim();
                }
            }
            return (req.RemoteIp ?? "unknown").Replace("::ffff:", "");
        }

        private bool IsRateLimited(string clientIp, out int retryAfterSec)
        {
            retryAfterSec = 0;
            if (string.IsNullOrEmpty(clientIp)) return false;
            lock (_authFailures)
            {
                AuthFailBucket b;
                if (_authFailures.TryGetValue(clientIp, out b) && b.LockedUntilUtc > DateTime.UtcNow)
                {
                    retryAfterSec = Math.Max(1, (int)Math.Ceiling((b.LockedUntilUtc - DateTime.UtcNow).TotalSeconds));
                    return true;
                }
            }
            return false;
        }

        private int RecordAuthFailure(string clientIp)
        {
            if (string.IsNullOrEmpty(clientIp)) return 0;
            DateTime now = DateTime.UtcNow;
            bool justLocked = false;
            lock (_authFailures)
            {
                AuthFailBucket b;
                if (!_authFailures.TryGetValue(clientIp, out b))
                {
                    b = new AuthFailBucket { Count = 0, WindowStartUtc = now, LockedUntilUtc = DateTime.MinValue };
                    _authFailures[clientIp] = b;
                }
                if ((now - b.WindowStartUtc).TotalSeconds > 120)
                {
                    b.Count = 0;
                    b.WindowStartUtc = now;
                }
                b.Count++;
                if (b.Count >= 5)
                {
                    b.LockedUntilUtc = now.AddSeconds(60);
                    b.Count = 0;
                    justLocked = true;
                }
            }
            if (justLocked)
            {
                _audit.Add("alert", "Khóa IP tạm 60s (dò PIN)", clientIp);
                BroadcastAudit();
            }
            return justLocked ? 60 : 0;
        }

        private void ClearAuthFailure(string clientIp)
        {
            if (string.IsNullOrEmpty(clientIp)) return;
            lock (_authFailures)
            {
                _authFailures.Remove(clientIp);
            }
        }

        private static string ExtractSessionCookie(HttpRequestData req)
        {
            if (req == null || req.Headers == null) return "";
            string cookie;
            if (!req.Headers.TryGetValue("cookie", out cookie) || string.IsNullOrEmpty(cookie)) return "";
            string[] parts = cookie.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string kv = parts[i].Trim();
                if (kv.StartsWith("nexlink_sess=", StringComparison.Ordinal))
                {
                    return kv.Substring("nexlink_sess=".Length).Trim();
                }
            }
            return "";
        }

        private string DeriveUploadSenderIdentity(HttpRequestData req)
        {
            string sess = ExtractSessionCookie(req);
            if (!string.IsNullOrEmpty(sess))
            {
                return "sess_" + (sess.Length > 16 ? sess.Substring(0, 16) : sess);
            }
            if (IsTrueLocal(req))
            {
                return "local_admin";
            }
            return "ip_" + GetClientAuditIp(req);
        }

        private static string ExtractUploadToken(HttpRequestData req, Dictionary<string, object> body)
        {
            if (req != null && req.Headers != null)
            {
                string hdrTok;
                if (req.Headers.TryGetValue("x-upload-token", out hdrTok) && !string.IsNullOrEmpty(hdrTok))
                {
                    return hdrTok.Trim();
                }
            }
            if (req != null && req.Query != null)
            {
                string qTok;
                if (req.Query.TryGetValue("token", out qTok) && !string.IsNullOrEmpty(qTok))
                {
                    return qTok.Trim();
                }
            }
            if (body != null)
            {
                string bTok = Protocol.GetString(body, "token", "");
                if (!string.IsNullOrEmpty(bTok)) return bTok.Trim();
            }
            return "";
        }

        public static bool IsTrueLocal(HttpRequestData req)
        {
            if (req == null || !req.IsLocal) return false;
            if (req.Headers.ContainsKey("cf-connecting-ip") ||
                req.Headers.ContainsKey("cf-ray") ||
                req.Headers.ContainsKey("x-forwarded-for"))
            {
                return false;
            }
            string host;
            if (req.Headers.TryGetValue("host", out host) && host != null &&
                host.IndexOf("trycloudflare.com", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }
            return true;
        }

        private bool IsViewerRequest(HttpRequestData req)
        {
            string mode;
            if (req.Query.TryGetValue("mode", out mode) && string.Equals(mode, "view", StringComparison.OrdinalIgnoreCase))
            {
                string qPin;
                lock (_stateLock)
                {
                    if (req.Query.TryGetValue("pin", out qPin) && string.Equals(qPin, _viewerPin, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }
            string tok = ExtractSessionCookie(req);
            if (!string.IsNullOrEmpty(tok))
            {
                lock (_stateLock)
                {
                    bool isRo;
                    if (_sessions.TryGetValue(tok, out isRo) && isRo) return true;
                }
            }
            return false;
        }

        public bool IsAuthorized(HttpRequestData req)
        {
            if (IsTrueLocal(req)) return true;
            if (IsViewerRequest(req)) return true;
            string tok = ExtractSessionCookie(req);
            lock (_stateLock)
            {
                if (!string.IsNullOrEmpty(tok) && _sessions.ContainsKey(tok))
                {
                    return true;
                }
                if (!_pinRequired) return true;
                string qPin;
                if (req.Query.TryGetValue("pin", out qPin) && string.Equals(qPin, _pin, StringComparison.Ordinal))
                {
                    return true;
                }
                string hPin;
                if (req.Headers.TryGetValue("x-nexlink-pin", out hPin) && string.Equals(hPin, _pin, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private bool PreCheckHttp(HttpRequestData req, out int maxBodyBytes, out HttpResponseData rejectResponse)
        {
            maxBodyBytes = 1024 * 1024; // 1 MB default for JSON API
            rejectResponse = null;
            if (req == null) return false;

            string path = req.Path ?? "/";
            if (path == "/" || path == "/index.html" || path == "/desktop" || path == "/mobile" ||
                path == "/stage" || path == "/manifest.json" ||
                path.StartsWith("/desktop.") || path.StartsWith("/mobile.") || path.StartsWith("/stage.") || path.StartsWith("/shared/"))
            {
                maxBodyBytes = 0;
                return true;
            }

            if (path == "/stream/phone.mjpeg" || path == "/stream/studio.mjpeg")
            {
                maxBodyBytes = 0;
                if (!IsAuthorized(req))
                {
                    rejectResponse = HttpResponseData.Text(401, "Unauthorized", "text/plain");
                    return false;
                }
                return true;
            }

            if (path == "/api/auth")
            {
                if (!HttpWebSocketServer.IsSameOriginRequest(req))
                {
                    rejectResponse = HttpResponseData.Json(403, new Dictionary<string, object> { { "ok", false }, { "error", "Cross-origin auth rejected" } });
                    return false;
                }
                string authIp = GetClientAuditIp(req);
                int ra;
                if (!IsTrueLocal(req) && IsRateLimited(authIp, out ra))
                {
                    rejectResponse = HttpResponseData.Json(429, new Dictionary<string, object>
                    {
                        { "ok", false },
                        { "locked", true },
                        { "retryAfter", ra },
                        { "error", "Nhập sai PIN quá nhiều lần — thử lại sau " + ra + "s." }
                    });
                    return false;
                }
                maxBodyBytes = 16 * 1024;
                return true;
            }

            if (path.StartsWith("/api/"))
            {
                if (!HttpWebSocketServer.IsSameOriginRequest(req))
                {
                    rejectResponse = HttpResponseData.Json(403, new Dictionary<string, object> { { "error", "Cross-origin request rejected" } });
                    return false;
                }

                string clientIp = GetClientAuditIp(req);
                int retryAfter;
                if (!IsTrueLocal(req) && IsRateLimited(clientIp, out retryAfter))
                {
                    rejectResponse = HttpResponseData.Json(429, new Dictionary<string, object>
                    {
                        { "error", "Locked for " + retryAfter + "s due to too many failed PIN attempts" },
                        { "retryAfter", retryAfter }
                    });
                    return false;
                }

                if (!IsAuthorized(req))
                {
                    RecordAuthFailure(clientIp);
                    _audit.Add("warn", "Truy cập bị từ chối (401)", path + " từ " + clientIp);
                    BroadcastAudit();
                    rejectResponse = HttpResponseData.Json(401, new Dictionary<string, object> { { "error", "Invalid or missing PIN" } });
                    return false;
                }

                if (IsViewerRequest(req) && !IsTrueLocal(req) && path != "/api/info")
                {
                    rejectResponse = HttpResponseData.Json(403, new Dictionary<string, object> { { "error", "Read-only viewer cannot modify state" } });
                    return false;
                }

                if (path == "/api/files/upload/chunk")
                {
                    string cBucket = "received";
                    string cId = "";
                    req.Query.TryGetValue("bucket", out cBucket);
                    req.Query.TryGetValue("id", out cId);
                    string cTok = ExtractUploadToken(req, null);
                    if (!_files.ValidateUploadToken(cBucket, cId, cTok))
                    {
                        rejectResponse = HttpResponseData.Json(403, new Dictionary<string, object> { { "ok", false }, { "error", "Không có quyền ghi vào phiên upload này." } });
                        return false;
                    }
                    maxBodyBytes = 2 * 1024 * 1024; // 1 MB chunk + slack
                    return true;
                }

                if (path == "/api/files/upload" || path == "/api/handoff/photo-ocr" || path == "/api/snapshot")
                {
                    maxBodyBytes = 32 * 1024 * 1024;
                    return true;
                }

                if (req.Method == "GET" || req.Method == "DELETE")
                {
                    maxBodyBytes = 0;
                    return true;
                }

                maxBodyBytes = 1024 * 1024;
                return true;
            }

            maxBodyBytes = 0;
            return true;
        }

        private HttpResponseData HandleHttp(HttpRequestData req)
        {
            if (req.Method == "OPTIONS")
            {
                if (!HttpWebSocketServer.IsSameOriginRequest(req))
                {
                    return HttpResponseData.Text(403, "Cross-origin rejected", "text/plain");
                }
                return HttpResponseData.Text(200, "", "text/plain");
            }

            string path = req.Path ?? "/";

            // Static UI routes
            if (path == "/" || path == "/index.html")
            {
                string ua = "";
                req.Headers.TryGetValue("user-agent", out ua);
                bool isMobile = !string.IsNullOrEmpty(ua) &&
                    (ua.IndexOf("Android", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     ua.IndexOf("iPhone", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     ua.IndexOf("iPad", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     ua.IndexOf("Mobile", StringComparison.OrdinalIgnoreCase) >= 0);
                return ServeWebFile(isMobile ? "mobile.html" : "desktop.html");
            }
            if (path == "/desktop") return ServeWebFile("desktop.html");
            if (path == "/mobile") return ServeWebFile("mobile.html");
            if (path == "/stage") return ServeWebFile("stage.html");
            if (path == "/manifest.json") return ServeWebFile("manifest.json");
            if (path.StartsWith("/desktop.") || path.StartsWith("/mobile.") || path.StartsWith("/stage.") || path.StartsWith("/shared/"))
            {
                return ServeWebFile(path.TrimStart('/'));
            }

            // Auth check endpoint for mobile PIN screen
            if (path == "/api/auth" && req.Method == "POST")
            {
                if (!HttpWebSocketServer.IsSameOriginRequest(req))
                {
                    return HttpResponseData.Json(403, new Dictionary<string, object> { { "ok", false }, { "error", "Cross-origin auth rejected" } });
                }

                string clientIp = GetClientAuditIp(req);
                int retryAfter;
                if (IsRateLimited(clientIp, out retryAfter))
                {
                    return HttpResponseData.Json(429, new Dictionary<string, object>
                    {
                        { "ok", false },
                        { "locked", true },
                        { "retryAfterSec", retryAfter },
                        { "error", "Nhập sai quá nhiều lần. Thử lại sau " + retryAfter + " giây." }
                    });
                }

                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string attempt = Protocol.GetString(body, "pin", "");
                string mode = Protocol.GetString(body, "mode", "");
                bool ok = false;
                bool readOnly = false;
                string newToken = "";
                lock (_stateLock)
                {
                    if (string.Equals(mode, "view", StringComparison.OrdinalIgnoreCase) && string.Equals(attempt, _viewerPin, StringComparison.Ordinal))
                    {
                        ok = true;
                        readOnly = true;
                    }
                    else if ((!_pinRequired && IsTrueLocal(req)) || (!_pinRequired && !_tunnel.Running) || string.Equals(attempt, _pin, StringComparison.Ordinal))
                    {
                        ok = true;
                    }
                    if (ok)
                    {
                        newToken = GenerateCryptoToken();
                        if (_sessions.Count > 64) _sessions.Clear();
                        _sessions[newToken] = readOnly;
                    }
                }
                if (ok)
                {
                    ClearAuthFailure(clientIp);
                }
                else
                {
                    RecordAuthFailure(clientIp);
                    _audit.Add("warn", "Sai mã PIN", clientIp);
                    BroadcastAudit();
                }
                Dictionary<string, object> res = new Dictionary<string, object>();
                res["ok"] = ok;
                res["readOnly"] = readOnly;
                HttpResponseData authResp = HttpResponseData.Json(ok ? 200 : 401, res);
                if (ok && !string.IsNullOrEmpty(newToken))
                {
                    authResp.ExtraHeaders["Set-Cookie"] = "nexlink_sess=" + newToken + "; HttpOnly; SameSite=Strict; Path=/";
                }
                return authResp;
            }

            // All other /api/* routes require Same-Origin + Auth
            if (path.StartsWith("/api/"))
            {
                if (!HttpWebSocketServer.IsSameOriginRequest(req))
                {
                    _audit.Add("alert", "Chặn Cross-Origin (403)", path + " từ " + GetClientAuditIp(req));
                    BroadcastAudit();
                    return HttpResponseData.Json(403, new Dictionary<string, object> { { "error", "Cross-origin request forbidden" } });
                }

                string clientIp = GetClientAuditIp(req);
                int retryAfter;
                if (!IsTrueLocal(req) && IsRateLimited(clientIp, out retryAfter))
                {
                    return HttpResponseData.Json(429, new Dictionary<string, object> { { "error", "Too many failed attempts" }, { "retryAfterSec", retryAfter } });
                }

                if (!IsAuthorized(req))
                {
                    RecordAuthFailure(clientIp);
                    _audit.Add("warn", "Truy cập bị từ chối (401)", path + " từ " + clientIp);
                    BroadcastAudit();
                    Dictionary<string, object> err = new Dictionary<string, object>();
                    err["error"] = "Invalid or missing PIN";
                    return HttpResponseData.Json(401, err);
                }
                if (IsViewerRequest(req) && !IsTrueLocal(req) && path != "/api/info")
                {
                    return HttpResponseData.Json(403, new Dictionary<string, object> { { "error", "Read-only viewer cannot modify state" } });
                }
                return HandleApiRoute(req, path, IsTrueLocal(req));
            }

            return HttpResponseData.Text(404, "Not Found", "text/plain");
        }

        private HttpResponseData HandleApiRoute(HttpRequestData req, string path, bool isLocal)
        {
            if (path == "/api/info" && req.Method == "GET")
            {
                return HttpResponseData.Json(200, BuildStatusSnapshot(isLocal));
            }

            if (path == "/api/settings" && req.Method == "POST")
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                if (body.ContainsKey("monitorIndex")) _streamer.MonitorIndex = Protocol.GetInt(body, "monitorIndex", _streamer.MonitorIndex);
                if (body.ContainsKey("quality")) _streamer.Quality = Protocol.GetInt(body, "quality", _streamer.Quality);
                if (body.ContainsKey("maxWidth")) _streamer.MaxWidth = Protocol.GetInt(body, "maxWidth", _streamer.MaxWidth);
                if (body.ContainsKey("targetFps")) _streamer.TargetFps = Protocol.GetInt(body, "targetFps", _streamer.TargetFps);
                if (body.ContainsKey("paused")) _streamer.Paused = Protocol.GetBool(body, "paused", _streamer.Paused);
                if (body.ContainsKey("focusWindow")) _streamer.FocusActiveWindow = Protocol.GetBool(body, "focusWindow", _streamer.FocusActiveWindow);
                _streamer.InvalidateLastFrame();
                if (isLocal && body.ContainsKey("pinRequired"))
                {
                    bool nextReq = Protocol.GetBool(body, "pinRequired", _pinRequired);
                    if (_tunnel.Running) nextReq = true; // Enforce PIN while public tunnel is open
                    lock (_stateLock) { _pinRequired = nextReq; }
                }
                if (isLocal)
                {
                    _settings.UpdateFromDict(body, _pin, false);
                }
                BroadcastStatus();
                return HttpResponseData.Json(200, BuildStatusSnapshot(isLocal));
            }

            if (path == "/api/pin/rotate" && req.Method == "POST" && isLocal)
            {
                string nextPin = RotatePin();
                string nextViewerPin = RotateViewerPin();
                if (_settings.GetSnapshot().KeepFixedPin)
                {
                    _settings.UpdateFromDict(new Dictionary<string, object> { { "fixedPin", nextPin } }, nextPin, false);
                }
                _audit.Add("info", "Đổi mã PIN", "PIN mới đã được tạo");
                BroadcastAudit();
                Dictionary<string, object> res = new Dictionary<string, object>();
                res["pin"] = nextPin;
                res["viewerPin"] = nextViewerPin;
                BroadcastStatus();
                return HttpResponseData.Json(200, res);
            }

            if (path == "/api/https/enable" && req.Method == "POST" && isLocal)
            {
                string err;
                bool ok = EnableHttps(out err);
                Dictionary<string, object> res = new Dictionary<string, object>();
                res["ok"] = ok;
                res["httpsPort"] = _server.HttpsPort;
                res["httpsRunning"] = _server.HttpsRunning;
                res["error"] = err ?? "";
                BroadcastStatus();
                return HttpResponseData.Json(ok ? 200 : 500, res);
            }

            if (path == "/api/https/disable" && req.Method == "POST" && isLocal)
            {
                DisableHttps();
                BroadcastStatus();
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "ok", true },
                    { "httpsRunning", _server.HttpsRunning }
                });
            }

            if (path == "/api/files" && req.Method == "GET")
            {
                string bucket = "received";
                req.Query.TryGetValue("bucket", out bucket);
                Dictionary<string, object> res = new Dictionary<string, object>();
                res["received"] = _files.ListFiles("received");
                res["shared"] = _files.ListFiles("shared");
                res["receivedDir"] = _files.ReceivedDir;
                res["sharedDir"] = _files.SharedDir;
                return HttpResponseData.Json(200, res);
            }

            if (path == "/api/files/upload" && req.Method == "POST")
            {
                string fileName = "upload.bin";
                req.Query.TryGetValue("name", out fileName);
                string bucket = "received";
                req.Query.TryGetValue("bucket", out bucket);
                string spaceErr;
                if (!_files.CheckFreeSpace(bucket, req.Body != null ? req.Body.Length : 0, out spaceErr))
                {
                    return HttpResponseData.Json(507, new Dictionary<string, object> { { "ok", false }, { "error", spaceErr } });
                }
                try
                {
                    string saved = _files.SaveFile(bucket, fileName, req.Body);
                    BroadcastEvent("files_updated", new Dictionary<string, object> { { "saved", saved }, { "bucket", bucket ?? "received" } });
                    return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true }, { "name", saved } });
                }
                catch (Exception ex)
                {
                    return HttpResponseData.Json(500, new Dictionary<string, object> { { "ok", false }, { "error", ex.Message } });
                }
            }

            if (path == "/api/files/upload/init" && req.Method == "POST")
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string bucket = Protocol.GetString(body, "bucket", "received");
                string rawId = Protocol.GetString(body, "id", "");
                string providedTok = Protocol.GetString(body, "token", "");
                string serverSender = DeriveUploadSenderIdentity(req);
                string name = Protocol.GetString(body, "name", "upload.bin");
                long totalSize = (long)Protocol.GetDouble(body, "totalSize", 0);
                string uploadId, uploadToken, err;
                long offset;
                bool alreadyDone;
                bool ok = _files.BeginChunkUploadWithToken(bucket, rawId, serverSender, name, totalSize, providedTok, out uploadId, out uploadToken, out offset, out alreadyDone, out err);
                string savedName = "";
                if (ok && alreadyDone)
                {
                    Dictionary<string, object> st = _files.GetChunkStatus(bucket, uploadId);
                    if (st.ContainsKey("fileName")) savedName = Convert.ToString(st["fileName"] ?? "");
                }
                return HttpResponseData.Json(ok ? 200 : 400, new Dictionary<string, object>
                {
                    { "ok", ok },
                    { "id", uploadId },
                    { "token", uploadToken },
                    { "offset", offset },
                    { "completed", alreadyDone },
                    { "name", savedName },
                    { "error", err ?? "" }
                });
            }

            if (path == "/api/files/upload/status" && req.Method == "GET")
            {
                string bucket = "received";
                string id = "";
                req.Query.TryGetValue("bucket", out bucket);
                req.Query.TryGetValue("id", out id);
                string tok = ExtractUploadToken(req, null);
                if (!_files.ValidateUploadToken(bucket, id, tok))
                {
                    return HttpResponseData.Json(403, new Dictionary<string, object> { { "ok", false }, { "error", "Phiên upload không hợp lệ hoặc sai token." } });
                }
                return HttpResponseData.Json(200, _files.GetChunkStatus(bucket, id));
            }

            if (path == "/api/files/upload/chunk" && req.Method == "POST")
            {
                string bucket = "received";
                string id = "";
                string offStr = "0";
                req.Query.TryGetValue("bucket", out bucket);
                req.Query.TryGetValue("id", out id);
                req.Query.TryGetValue("offset", out offStr);
                string tok = ExtractUploadToken(req, null);
                if (!_files.ValidateUploadToken(bucket, id, tok))
                {
                    return HttpResponseData.Json(403, new Dictionary<string, object> { { "ok", false }, { "error", "Không có quyền ghi vào phiên upload này." } });
                }
                long offset;
                long.TryParse(offStr, out offset);
                long newLen;
                string err;
                bool ok = _files.WriteChunk(bucket, id, offset, req.Body, out newLen, out err);
                return HttpResponseData.Json(ok ? 200 : 400, new Dictionary<string, object>
                {
                    { "ok", ok },
                    { "offset", newLen },
                    { "error", err ?? "" }
                });
            }

            if (path == "/api/files/upload/complete" && req.Method == "POST")
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string bucket = Protocol.GetString(body, "bucket", "received");
                string id = Protocol.GetString(body, "id", "");
                string sha = Protocol.GetString(body, "sha256", "");
                string tok = ExtractUploadToken(req, body);
                if (!_files.ValidateUploadToken(bucket, id, tok))
                {
                    return HttpResponseData.Json(403, new Dictionary<string, object> { { "ok", false }, { "error", "Không có quyền hoàn tất phiên upload này." } });
                }
                string savedName, err;
                bool alreadyDone, transientErr;
                bool ok = _files.FinalizeChunkUpload(bucket, id, sha, out savedName, out alreadyDone, out transientErr, out err);
                if (ok && !alreadyDone)
                {
                    BroadcastEvent("files_updated", new Dictionary<string, object> { { "saved", savedName }, { "bucket", bucket ?? "received" } });
                }
                int completeStatus = ok ? 200 : (transientErr ? 503 : 400);
                return HttpResponseData.Json(completeStatus, new Dictionary<string, object>
                {
                    { "ok", ok },
                    { "retryable", transientErr },
                    { "name", savedName },
                    { "alreadyCompleted", alreadyDone },
                    { "error", err ?? "" }
                });
            }

            if (path == "/api/files/download" && req.Method == "GET")
            {
                // Handled streaming via HandleHttpStream -> StreamFileDownload; reaching here means file is unavailable.
                return HttpResponseData.Text(404, "File not found", "text/plain");
            }

            if (path == "/api/files" && req.Method == "DELETE")
            {
                string fileName = "";
                string bucket = "received";
                req.Query.TryGetValue("name", out fileName);
                req.Query.TryGetValue("bucket", out bucket);
                bool deleted = _files.DeleteFile(bucket, fileName);
                if (deleted)
                {
                    BroadcastEvent("files_updated", new Dictionary<string, object>());
                }
                return HttpResponseData.Json(deleted ? 200 : 404, new Dictionary<string, object> { { "ok", deleted } });
            }

            if (path == "/api/snapshot" && req.Method == "POST")
            {
                string name = "phone_snapshot_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".jpg";
                string saved = _files.SaveFile("received", name, req.Body);
                _lastPhoneSnapshotName = saved;
                BroadcastEvent("files_updated", new Dictionary<string, object> { { "saved", saved }, { "bucket", "received" } });
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true }, { "name", saved } });
            }

            if (path == "/api/adb/status" && req.Method == "GET")
            {
                return HttpResponseData.Json(200, _adb.GetStatus());
            }

            if (path == "/api/adb/launch" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string serial = Protocol.GetString(body, "serial", "");
                int maxSize = Protocol.GetInt(body, "maxSize", 1280);
                int maxFps = Protocol.GetInt(body, "maxFps", 60);
                bool turnOff = Protocol.GetBool(body, "turnScreenOff", false);
                bool ok = _adb.LaunchScrcpy(serial, maxSize, maxFps, turnOff);
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", ok }, { "status", _adb.GetStatus() } });
            }

            if (path == "/api/adb/scrcpy-stop" && req.Method == "POST" && isLocal)
            {
                _adb.StopScrcpy();
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true }, { "status", _adb.GetStatus() } });
            }

            if (path == "/api/adb/tcpip" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string serial = Protocol.GetString(body, "serial", "");
                string msg = _adb.EnableWirelessAdb(serial);
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true }, { "message", msg }, { "status", _adb.GetStatus() } });
            }

            if (path == "/api/adb/open-driver-tools" && req.Method == "POST" && isLocal)
            {
                AdbBridge.OpenUsbDriverTools();
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true } });
            }

            if (path == "/api/adb/usb-reverse" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string serial = Protocol.GetString(body, "serial", "");
                bool ok;
                string msg = _adb.EnableUsbReverse(serial, _server.HttpPort, _server.HttpsPort, out ok);
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "ok", ok },
                    { "message", msg },
                    { "usbUrl", string.Format("http://127.0.0.1:{0}/mobile?pin={1}", _server.HttpPort, Uri.EscapeDataString(_pin)) },
                    { "status", _adb.GetStatus() }
                });
            }

            if (path == "/api/adb/notif/open" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string pkg = Protocol.GetString(body, "package", "");
                string serial = Protocol.GetString(body, "serial", "");
                string adbPath = _adb.FindExecutable("adb.exe");
                bool ok = AdbNotificationWatcher.OpenPackageOnDevice(adbPath, serial, pkg);
                if (ok) { _adb.SendKeyEvent(serial, 224); }
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", ok } });
            }

            if (path == "/api/adb/photo-sync" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                _autoPhotoClip = Protocol.GetBool(body, "enabled", _autoPhotoClip);
                BroadcastStatus();
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true }, { "autoPhotoClip", _autoPhotoClip } });
            }

            if (path == "/api/cam/motion" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                _motionAlertEnabled = Protocol.GetBool(body, "enabled", !_motionAlertEnabled);
                _motionDetector.Reset();
                BroadcastStatus();
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true }, { "enabled", _motionAlertEnabled } });
            }

            if (path == "/api/teleprompter" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                if (body.ContainsKey("text")) _teleprompterText = Protocol.GetString(body, "text", "");
                if (body.ContainsKey("speed")) _teleprompterSpeed = Math.Max(10, Math.Min(120, Protocol.GetInt(body, "speed", 40)));
                if (body.ContainsKey("running")) _teleprompterRunning = Protocol.GetBool(body, "running", false);
                BroadcastEvent("teleprompter", new Dictionary<string, object>
                {
                    { "text", _teleprompterText },
                    { "speed", _teleprompterSpeed },
                    { "running", _teleprompterRunning }
                });
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true } });
            }

            if (path == "/api/display/settings" && req.Method == "POST" && isLocal)
            {
                try { Process.Start("explorer.exe", "ms-settings:display"); } catch { }
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true } });
            }

            if (path == "/api/studio/mode" && req.Method == "POST")
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string mode = Protocol.GetString(body, "mode", "both").ToLowerInvariant();
                if (mode != "screen" && mode != "cam" && mode != "both") mode = "both";
                _studioMode = mode;
                BroadcastEvent("studio_mode", new Dictionary<string, object> { { "mode", _studioMode } });
                BroadcastStatus();
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true }, { "mode", _studioMode } });
            }

            if (path == "/api/replay/save" && req.Method == "POST")
            {
                Dictionary<string, object> res = SaveReplayClip();
                return HttpResponseData.Json((bool)res["ok"] ? 200 : 400, res);
            }

            if (path == "/api/replay/config" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                if (body.ContainsKey("enabled")) _replay.SetEnabled(Protocol.GetBool(body, "enabled", true));
                if (body.ContainsKey("privacyPaused")) _replay.SetPrivacyMode(Protocol.GetBool(body, "privacyPaused", false));
                BroadcastStatus();
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "ok", true },
                    { "enabled", _replay.Enabled },
                    { "privacyPaused", _replay.PrivacyPaused },
                    { "bufferedFrames", _replay.BufferedFrames }
                });
            }

            if (path == "/api/adb/connect" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string host = Protocol.GetString(body, "host", "");
                bool ok;
                string msg = _adb.ConnectWirelessAdb(host, out ok);
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", ok }, { "message", msg }, { "status", _adb.GetStatus() } });
            }

            if (path == "/api/adb/pair" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string host = Protocol.GetString(body, "host", "");
                string code = Protocol.GetString(body, "code", "");
                bool ok;
                string msg = _adb.PairWirelessAdb(host, code, out ok);
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", ok }, { "message", msg }, { "status", _adb.GetStatus() } });
            }

            if (path == "/api/adb/install" && req.Method == "POST" && isLocal)
            {
                bool started = _adb.StartAutoInstall(delegate(bool installing, int pct, string message)
                {
                    _server.BroadcastText("desktop", Protocol.ToJson(new Dictionary<string, object>
                    {
                        { "type", "adb_install" },
                        { "installing", installing },
                        { "progress", pct },
                        { "message", message ?? "" },
                        { "status", _adb.GetStatus() }
                    }));
                });
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "started", started }, { "status", _adb.GetStatus() } });
            }

            if (path == "/api/adb/web-stream" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                bool active = Protocol.GetBool(body, "active", false);
                string serial = Protocol.GetString(body, "serial", "");
                if (active)
                {
                    _adb.StartWebMirror(serial, delegate(byte[] pkt)
                    {
                        _server.BroadcastBinary("desktop", false, pkt);
                    });
                }
                else
                {
                    _adb.StopWebMirror();
                }
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true }, { "status", _adb.GetStatus() } });
            }

            if (path == "/api/adb/disconnect" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string serial = Protocol.GetString(body, "serial", "");
                string msg = _adb.DisconnectDevice(serial);
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true }, { "message", msg }, { "status", _adb.GetStatus() } });
            }

            if (path == "/api/clients/disconnect" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string id = Protocol.GetString(body, "id", "");
                bool ok = _server.DisconnectClient(id);
                BroadcastStatus();
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", ok } });
            }

            if (path == "/api/adb/input" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                bool ok = DispatchAdbInput(body);
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", ok } });
            }

            if (path == "/api/open-folder" && req.Method == "POST" && isLocal)
            {
                string bucket = "received";
                req.Query.TryGetValue("bucket", out bucket);
                string dir = string.Equals(bucket, "shared", StringComparison.OrdinalIgnoreCase) ? _files.SharedDir : _files.ReceivedDir;
                try { Process.Start("explorer.exe", dir); } catch { }
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true } });
            }

            if (path == "/api/shortcut/desktop" && req.Method == "POST" && isLocal)
            {
                string scPath, scErr;
                bool ok = NexLink.Ui.ShortcutHelper.CreateDesktopShortcut(out scPath, out scErr);
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "ok", ok },
                    { "path", scPath },
                    { "error", scErr }
                });
            }

            if (path == "/api/deck" && req.Method == "GET")
            {
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "buttons", _deckProfiles.GetAll() },
                    { "activeWindow", _lastActiveWindow }
                });
            }

            if (path == "/api/deck/save" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                DeckButtonItem item = new DeckButtonItem
                {
                    Id = Protocol.GetString(body, "Id", Protocol.GetString(body, "id", "")),
                    Profile = Protocol.GetString(body, "Profile", Protocol.GetString(body, "profile", "Default")),
                    Label = Protocol.GetString(body, "Label", Protocol.GetString(body, "label", "Nút mới")),
                    Icon = Protocol.GetString(body, "Icon", Protocol.GetString(body, "icon", "⚡")),
                    Accent = Protocol.GetString(body, "Accent", Protocol.GetString(body, "accent", "cyan")),
                    ActionType = Protocol.GetString(body, "ActionType", Protocol.GetString(body, "actionType", "combo")),
                    ActionValue = Protocol.GetString(body, "ActionValue", Protocol.GetString(body, "actionValue", ""))
                };
                DeckButtonItem saved = _deckProfiles.AddOrUpdate(item);
                BroadcastEvent("deck_updated", new Dictionary<string, object> { { "buttons", _deckProfiles.GetAll() } });
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true }, { "item", saved }, { "buttons", _deckProfiles.GetAll() } });
            }

            if (path == "/api/deck" && req.Method == "DELETE" && isLocal)
            {
                string id = "";
                req.Query.TryGetValue("id", out id);
                bool ok = _deckProfiles.Delete(id);
                BroadcastEvent("deck_updated", new Dictionary<string, object> { { "buttons", _deckProfiles.GetAll() } });
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", ok }, { "buttons", _deckProfiles.GetAll() } });
            }

            if (path == "/api/deck/reset" && req.Method == "POST" && isLocal)
            {
                _deckProfiles.ResetDefaults();
                BroadcastEvent("deck_updated", new Dictionary<string, object> { { "buttons", _deckProfiles.GetAll() } });
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true }, { "buttons", _deckProfiles.GetAll() } });
            }

            if (path == "/api/android/sync" && req.Method == "GET" && isLocal)
            {
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "battery", _lastBattery },
                    { "notifications", _lastNotifications }
                });
            }

            if (path == "/api/ocr/scan" && req.Method == "POST")
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string target = Protocol.GetString(body, "target", "laptop");
                bool copyClip = Protocol.GetBool(body, "copyToClipboard", true);
                double nx = Protocol.GetDouble(body, "x", 0.0);
                double ny = Protocol.GetDouble(body, "y", 0.0);
                double nw = Protocol.GetDouble(body, "w", 1.0);
                double nh = Protocol.GetDouble(body, "h", 1.0);

                byte[] imgBytes = null;
                if (string.Equals(target, "phone", StringComparison.OrdinalIgnoreCase))
                {
                    imgBytes = _lastPhoneMirrorJpeg;
                    if (imgBytes == null || imgBytes.Length == 0)
                    {
                        return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", false }, { "text", "" }, { "error", "Chưa có khung hình điện thoại trên Stage." } });
                    }
                }
                else
                {
                    int w, h;
                    imgBytes = _streamer.CaptureJpegFrame(out w, out h);
                }

                imgBytes = OcrAiService.CropImageNormalized(imgBytes, nx, ny, nw, nh);
                string err;
                string txt = OcrAiService.ExtractTextFromImageBytes(imgBytes, out err);
                if (copyClip && !string.IsNullOrEmpty(txt))
                {
                    if (ClipboardBridge.SetText(txt))
                    {
                        _lastClipboard = txt;
                        BroadcastEvent("clipboard_update", new Dictionary<string, object> { { "text", txt }, { "from", "OCR" } });
                    }
                }
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "ok", string.IsNullOrEmpty(err) },
                    { "text", txt },
                    { "error", err ?? "" }
                });
            }

            if (path == "/api/ai/status" && req.Method == "GET" && isLocal)
            {
                return HttpResponseData.Json(200, OcrAiService.GetOllamaStatus());
            }

            if (path == "/api/ai/ask" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string model = Protocol.GetString(body, "model", "");
                string prompt = Protocol.GetString(body, "prompt", "");
                string context = Protocol.GetString(body, "context", "");
                string err;
                string answer = OcrAiService.AskOllama(model, prompt, context, out err);
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "ok", string.IsNullOrEmpty(err) },
                    { "answer", answer },
                    { "error", err ?? "" }
                });
            }

            if (path == "/api/ai/screen-copilot" && req.Method == "POST")
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string question = Protocol.GetString(body, "question", "");
                Dictionary<string, object> res = RunScreenCoPilot(question);
                return HttpResponseData.Json(200, res);
            }

            if (path == "/api/ai/voice-intent" && req.Method == "POST")
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string spoken = Protocol.GetString(body, "text", "");
                Dictionary<string, object> res = RunVoiceIntent(spoken);
                return HttpResponseData.Json(200, res);
            }

            if (path == "/api/edge/config" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                bool enabled = Protocol.GetBool(body, "enabled", _edgeSwitch.Enabled);
                string edge = Protocol.GetString(body, "edge", _edgeSwitch.Edge);
                string serial = Protocol.GetString(body, "serial", "");
                _edgeSwitch.Configure(enabled, edge, serial);
                _settings.UpdateFromDict(new Dictionary<string, object>
                {
                    { "edgeSwitchEnabled", _edgeSwitch.Enabled },
                    { "edgeSwitchSide", _edgeSwitch.Edge }
                }, _pin, false);
                BroadcastStatus();
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "ok", true },
                    { "enabled", _edgeSwitch.Enabled },
                    { "edge", _edgeSwitch.Edge }
                });
            }

            if (path == "/api/power/config" && req.Method == "POST")
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                if (body.ContainsKey("keepAwake"))
                {
                    SetKeepAwake(Protocol.GetBool(body, "keepAwake", _keepAwake));
                }
                if (isLocal && body.ContainsKey("proximityLock"))
                {
                    _proximityLock = Protocol.GetBool(body, "proximityLock", _proximityLock);
                    _proximityTriggered = false;
                }
                if (isLocal && body.ContainsKey("delaySec"))
                {
                    _proximityDelaySec = Math.Max(5, Math.Min(120, Protocol.GetInt(body, "delaySec", _proximityDelaySec)));
                }
                if (isLocal)
                {
                    Dictionary<string, object> pUpd = new Dictionary<string, object>();
                    if (body.ContainsKey("keepAwake")) pUpd["keepAwake"] = _keepAwake;
                    if (body.ContainsKey("proximityLock")) pUpd["proximityLock"] = _proximityLock;
                    if (body.ContainsKey("delaySec")) pUpd["proximityDelaySec"] = _proximityDelaySec;
                    if (pUpd.Count > 0) _settings.UpdateFromDict(pUpd, _pin, false);
                }
                BroadcastStatus();
                return HttpResponseData.Json(200, BuildStatusSnapshot(isLocal));
            }

            if (path == "/api/power/timer" && req.Method == "POST")
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                bool cancel = Protocol.GetBool(body, "cancel", false);
                if (cancel)
                {
                    _powerTimer.Cancel();
                    _audit.Add("info", "Hủy hẹn giờ nguồn", "Đã hủy hẹn giờ");
                }
                else
                {
                    string action = Protocol.GetString(body, "action", "sleep");
                    int minutes = Protocol.GetInt(body, "minutes", 0);
                    _powerTimer.Schedule(action, minutes);
                    _audit.Add("info", "Hẹn giờ nguồn PC", action + " (" + minutes + " phút)");
                }
                BroadcastAudit();
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "ok", true },
                    { "action", _powerTimer.ScheduledAction },
                    { "remainingSeconds", _powerTimer.RemainingSeconds }
                });
            }

            if (path == "/api/tunnel/install" && req.Method == "POST" && isLocal)
            {
                bool started = _tunnel.StartInstall(delegate(bool running, string pubUrl, string msg)
                {
                    BroadcastEvent("tunnel_status", BuildTunnelSnapshot());
                });
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "started", started }, { "tunnel", BuildTunnelSnapshot() } });
            }

            if (path == "/api/tunnel/start" && req.Method == "POST" && isLocal)
            {
                lock (_stateLock) { _pinRequired = true; }
                bool ok = _tunnel.StartTunnel(_server.HttpPort, delegate(bool running, string pubUrl, string msg)
                {
                    if (!string.IsNullOrEmpty(pubUrl))
                    {
                        _audit.Add("info", "Bật Tunnel Từ Xa", pubUrl);
                        BroadcastAudit();
                    }
                    else if (!running && _tunnel.HasError && !string.IsNullOrEmpty(msg))
                    {
                        _audit.Add("warn", "Lỗi Tunnel Từ Xa", msg);
                        BroadcastAudit();
                    }
                    BroadcastEvent("tunnel_status", BuildTunnelSnapshot());
                });
                BroadcastStatus();
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", ok }, { "tunnel", BuildTunnelSnapshot() } });
            }

            if (path == "/api/tunnel/stop" && req.Method == "POST" && isLocal)
            {
                _tunnel.StopTunnel();
                _audit.Add("info", "Tắt Tunnel Từ Xa", "Đã đóng kết nối Internet");
                BroadcastAudit();
                BroadcastEvent("tunnel_status", BuildTunnelSnapshot());
                BroadcastStatus();
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true }, { "tunnel", BuildTunnelSnapshot() } });
            }

            if (path == "/api/handoff/open-url" && req.Method == "POST")
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string url = Protocol.GetString(body, "url", "").Trim();
                bool ok = TryOpenSafeUrl(url);
                if (ok)
                {
                    _audit.Add("info", "Mở link từ ĐT", url);
                    BroadcastAudit();
                }
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", ok } });
            }

            if (path == "/api/handoff/photo-ocr" && req.Method == "POST")
            {
                string fileName = "aircast_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".jpg";
                req.Query.TryGetValue("name", out fileName);
                string saved = _files.SaveFile("received", fileName, req.Body);
                string err;
                string txt = OcrAiService.ExtractTextFromImageBytes(req.Body, out err);
                if (!string.IsNullOrEmpty(txt) && ClipboardBridge.SetText(txt))
                {
                    _lastClipboard = txt;
                    BroadcastEvent("clipboard_update", new Dictionary<string, object> { { "text", txt }, { "from", "AirCast OCR" } });
                }
                _audit.Add("info", "Air-Cast Ảnh + OCR", saved);
                BroadcastAudit();
                BroadcastEvent("files_updated", new Dictionary<string, object> { { "saved", saved }, { "bucket", "received" } });
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "ok", true },
                    { "saved", saved },
                    { "text", txt },
                    { "error", err ?? "" }
                });
            }

            if (path == "/api/display/mode" && req.Method == "POST")
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string mode = Protocol.GetString(body, "mode", "mirror");
                string action = Protocol.GetString(body, "action", "");
                bool explicitStop = string.Equals(action, "stop_extend", StringComparison.OrdinalIgnoreCase);
                string summary;
                _extended.SetDisplayMode(mode, explicitStop, out summary);
                BroadcastEvent("extended_notice", new Dictionary<string, object> { { "kind", "mode" }, { "message", summary }, { "count", 0 } });
                BroadcastStatus();
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "ok", true },
                    { "summary", summary },
                    { "extended", _extended.BuildSnapshot() }
                });
            }

            if (path == "/api/display/windows" && req.Method == "GET")
            {
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "windows", _extended.ListOpenWindows() },
                    { "extended", _extended.BuildSnapshot() }
                });
            }

            if (path == "/api/display/pin-window" && req.Method == "POST")
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                long hwnd = (long)Protocol.GetDouble(body, "hwnd", 0);
                string resMsg;
                bool ok = _extended.PinWindowByHwnd(hwnd, out resMsg);
                BroadcastStatus();
                return HttpResponseData.Json(ok ? 200 : 400, new Dictionary<string, object>
                {
                    { "ok", ok },
                    { "title", ok ? resMsg : "" },
                    { "error", ok ? "" : resMsg },
                    { "extended", _extended.BuildSnapshot() }
                });
            }

            if (path == "/api/display/shuttle" && req.Method == "POST")
            {
                string summary;
                bool ok = _extended.ShuttleActiveWindow(out summary);
                BroadcastEvent("extended_notice", new Dictionary<string, object> { { "kind", "shuttle" }, { "message", summary }, { "count", ok ? 1 : 0 } });
                BroadcastStatus();
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "ok", ok },
                    { "summary", summary },
                    { "extended", _extended.BuildSnapshot() }
                });
            }

            if (path == "/api/display/rescue" && req.Method == "POST")
            {
                int rescued = _extended.RescueAllWindows();
                string summary = rescued > 0
                    ? ("Đã cứu hộ " + rescued + " cửa sổ về màn hình Laptop!")
                    : "Tất cả cửa sổ đều đang nằm an toàn trên Laptop.";
                BroadcastEvent("extended_notice", new Dictionary<string, object> { { "kind", "rescue" }, { "message", summary }, { "count", rescued } });
                BroadcastStatus();
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "ok", true },
                    { "rescued", rescued },
                    { "summary", summary },
                    { "extended", _extended.BuildSnapshot() }
                });
            }

            if (path == "/api/display/profile" && req.Method == "POST")
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string dev = Protocol.GetString(body, "device", "default");
                string dMode = Protocol.GetString(body, "displayMode", "");
                string ori = Protocol.GetString(body, "orientation", "portrait");
                string side = Protocol.GetString(body, "deskSide", "right");
                string preset = Protocol.GetString(body, "readingPreset", "fit");
                double zoom = Protocol.GetDouble(body, "zoomScale", 1.0);
                TableDisplayProfile saved = _extended.SaveDeviceProfile(dev, dMode, ori, side, preset, zoom);
                BroadcastStatus();
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "ok", true },
                    { "profile", saved }
                });
            }

            if (path == "/api/app-settings" && req.Method == "GET" && isLocal)
            {
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "ok", true },
                    { "settings", _settings.GetSnapshot() },
                    { "dataDir", _dataDir },
                    { "receivedDir", _files.ReceivedDir },
                    { "sharedDir", _files.SharedDir }
                });
            }

            if (path == "/api/app-settings" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                bool applyWin = Protocol.GetBool(body, "applyStartup", true);
                AppSettingsData next = _settings.UpdateFromDict(body, _pin, applyWin);
                ApplySettingsSnapshot(next);
                _audit.Add("info", "Cập nhật Cài đặt", "Đã lưu cấu hình AppSettings.json");
                BroadcastAudit();
                BroadcastStatus();
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "ok", true },
                    { "settings", next },
                    { "receivedDir", _files.ReceivedDir },
                    { "sharedDir", _files.SharedDir }
                });
            }

            if (path == "/api/app-settings/reset" && req.Method == "POST" && isLocal)
            {
                AppSettingsData def = _settings.ResetDefaults(true);
                ApplySettingsSnapshot(def);
                _audit.Add("info", "Khôi phục Cài đặt mặc định", "AppSettings đã đặt lại mặc định");
                BroadcastAudit();
                BroadcastStatus();
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "ok", true },
                    { "settings", def },
                    { "receivedDir", _files.ReceivedDir },
                    { "sharedDir", _files.SharedDir }
                });
            }

            if (path == "/api/security/audit" && req.Method == "GET" && isLocal)
            {
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "entries", _audit.GetAll() } });
            }

            if (path == "/api/security/panic" && req.Method == "POST" && isLocal)
            {
                Interlocked.Increment(ref _panicEpoch);
                Interlocked.Increment(ref _authEpoch);
                int kicked = _server.DisconnectAllMobiles();
                string nextPin = RotatePin();
                string nextViewerPin = RotateViewerPin();
                _audit.Add("alert", "Khóa khẩn cấp (Panic)", "Đã ngắt " + kicked + " thiết bị & đổi PIN mới");
                BroadcastAudit();
                BroadcastStatus();
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "ok", true },
                    { "kicked", kicked },
                    { "pin", nextPin },
                    { "viewerPin", nextViewerPin }
                });
            }

            return HttpResponseData.Json(404, new Dictionary<string, object> { { "error", "Unknown API route" } });
        }

        private string RotateViewerPin()
        {
            lock (_stateLock)
            {
                _viewerPin = GenerateViewerPin(_pin);
                _sessions.Clear();
                Interlocked.Increment(ref _authEpoch);
                return _viewerPin;
            }
        }

        private static bool TryOpenSafeUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            try
            {
                Process.Start(url);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private Dictionary<string, object> BuildTunnelSnapshot()
        {
            string exe = _tunnel.FindCloudflared();
            return new Dictionary<string, object>
            {
                { "available", !string.IsNullOrEmpty(exe) },
                { "running", _tunnel.Running },
                { "installing", _tunnel.Installing },
                { "error", _tunnel.HasError },
                { "publicUrl", _tunnel.PublicUrl },
                { "message", _tunnel.StatusMessage }
            };
        }

        private void BroadcastAudit()
        {
            _server.BroadcastText("desktop", Protocol.ToJson(new Dictionary<string, object>
            {
                { "type", "audit_updated" },
                { "entries", _audit.GetAll() }
            }));
        }

        private void HandleWsConnected(WsClient client, HttpRequestData req)
        {
            string clientIp = GetClientAuditIp(req);
            int retryAfter;
            if (!IsTrueLocal(req) && IsRateLimited(clientIp, out retryAfter))
            {
                _server.SendText(client, Protocol.ToJson(new Dictionary<string, object>
                {
                    { "type", "auth_error" },
                    { "message", "Locked for " + retryAfter + "s due to too many failed PIN attempts" }
                }));
                client.IsClosed = true;
                return;
            }

            if (!IsAuthorized(req))
            {
                RecordAuthFailure(clientIp);
                _audit.Add("warn", "WS sai PIN", clientIp);
                BroadcastAudit();
                _server.SendText(client, Protocol.ToJson(new Dictionary<string, object>
                {
                    { "type", "auth_error" },
                    { "message", "Invalid PIN" }
                }));
                client.IsClosed = true;
                return;
            }
            ClearAuthFailure(clientIp);

            bool trueLocal = IsTrueLocal(req);
            client.IsReadOnly = IsViewerRequest(req) && !trueLocal;
            client.IsAuthenticated = true;
            client.IsAdminLocal = trueLocal && !client.IsReadOnly;
            if (string.Equals(client.Role, "desktop", StringComparison.OrdinalIgnoreCase) && !client.IsAdminLocal)
            {
                client.Role = "viewer";
                client.WantsStream = false;
            }
            TableDisplayProfile tableProf = null;
            if (string.Equals(client.Role, "mobile", StringComparison.OrdinalIgnoreCase))
            {
                _audit.Add("info", client.IsReadOnly ? "Người xem (Chỉ xem)" : "Điện thoại kết nối",
                    client.DeviceName + " (" + (client.RemoteIp ?? "").Replace("::ffff:", "") + ")");
                BroadcastAudit();
                if (!client.IsReadOnly)
                {
                    tableProf = _extended.ApplyProfileOnConnect(client.DeviceName);
                }
            }

            _server.SendText(client, Protocol.ToJson(new Dictionary<string, object>
            {
                { "type", "welcome" },
                { "clientId", client.Id },
                { "readOnly", client.IsReadOnly },
                { "status", BuildStatusSnapshot(client.IsAdminLocal) },
                { "tableProfile", tableProf },
                { "clipboard", _lastClipboard },
                { "deckButtons", _deckProfiles.GetAll() },
                { "activeWindow", _lastActiveWindow },
                { "androidBattery", _lastBattery },
                { "androidNotifications", _lastNotifications },
                { "audit", _audit.GetAll() }
            }));
            _streamer.InvalidateLastFrame();
            BroadcastStatus();
        }

        private void HandleWsText(WsClient client, string message)
        {
            if (client.IsClosed) return;
            Dictionary<string, object> msg = Protocol.ParseJson(message);
            string type = Protocol.GetString(msg, "type", "");

            if (type == "ping")
            {
                _server.SendText(client, Protocol.ToJson(new Dictionary<string, object>
                {
                    { "type", "pong" },
                    { "t", Protocol.GetDouble(msg, "t", 0) }
                }));
                return;
            }

            if (type == "audio_pref")
            {
                client.WantsAudio = Protocol.GetBool(msg, "wantsAudio", false);
                return;
            }

            if (type == "request_keyframe")
            {
                _streamer.InvalidateLastFrame();
                return;
            }

            if (type == "stream_pref")
            {
                if (msg.ContainsKey("wantsStream")) client.WantsStream = Protocol.GetBool(msg, "wantsStream", client.WantsStream);
                if (!client.IsReadOnly)
                {
                    if (msg.ContainsKey("quality")) _streamer.Quality = Protocol.GetInt(msg, "quality", _streamer.Quality);
                    if (msg.ContainsKey("maxWidth")) _streamer.MaxWidth = Protocol.GetInt(msg, "maxWidth", _streamer.MaxWidth);
                    if (msg.ContainsKey("targetFps")) _streamer.TargetFps = Protocol.GetInt(msg, "targetFps", _streamer.TargetFps);
                    if (msg.ContainsKey("monitorIndex")) _streamer.MonitorIndex = Protocol.GetInt(msg, "monitorIndex", _streamer.MonitorIndex);
                    if (msg.ContainsKey("paused")) _streamer.Paused = Protocol.GetBool(msg, "paused", _streamer.Paused);
                    if (msg.ContainsKey("focusWindow")) _streamer.FocusActiveWindow = Protocol.GetBool(msg, "focusWindow", _streamer.FocusActiveWindow);
                    _streamer.InvalidateLastFrame();
                    BroadcastStatus();
                }
                return;
            }

            // Read-Only viewers cannot invoke any input, macro, clipboard, power, or handoff commands
            if (client.IsReadOnly) return;

            if (type == "deck_exec")
            {
                string id = Protocol.GetString(msg, "id", "");
                DeckButtonItem btn = _deckProfiles.FindById(id);
                if (btn != null)
                {
                    DeckProfileManager.ExecuteAction(btn, ExecuteMacro);
                }
                return;
            }

            if (type == "mouse_move")
            {
                double x = Protocol.GetDouble(msg, "x", 0.5);
                double y = Protocol.GetDouble(msg, "y", 0.5);
                InputInjector.MoveMouseNormalized(x, y, _streamer.GetActiveCaptureBounds());
                SendCursorToClient(client);
                return;
            }

            if (type == "mouse_delta")
            {
                int dx = Protocol.GetInt(msg, "dx", 0);
                int dy = Protocol.GetInt(msg, "dy", 0);
                InputInjector.MoveMouseRelative(dx, dy);
                SendCursorToClient(client);
                return;
            }

            if (type == "mouse_btn")
            {
                string btn = Protocol.GetString(msg, "button", "left");
                string act = Protocol.GetString(msg, "action", "click");
                InputInjector.MouseButtonTracked(client.HeldMouseButtons, btn, act);
                return;
            }

            if (type == "mouse_wheel")
            {
                int dy = Protocol.GetInt(msg, "dy", 0);
                int dx = Protocol.GetInt(msg, "dx", 0);
                InputInjector.MouseWheel(dy, dx);
                return;
            }

            if (type == "key_text")
            {
                string text = Protocol.GetString(msg, "text", "");
                InputInjector.TypeUnicodeText(text);
                return;
            }

            if (type == "key_combo")
            {
                string combo = Protocol.GetString(msg, "combo", "");
                InputInjector.SendKeyCombo(combo);
                return;
            }

            if (type == "macro")
            {
                ExecuteMacro(Protocol.GetString(msg, "action", ""));
                return;
            }

            if (type == "clipboard_push")
            {
                string text = Protocol.GetString(msg, "text", "");
                if (ClipboardBridge.SetText(text))
                {
                    _lastClipboard = text;
                    BroadcastEvent("clipboard_update", new Dictionary<string, object>
                    {
                        { "text", text },
                        { "from", client.DeviceName }
                    });
                }
                return;
            }

            if (type == "phone_mirror_meta")
            {
                bool active = Protocol.GetBool(msg, "active", false);
                lock (_camLock)
                {
                    if (active)
                    {
                        bool otherLive = !string.IsNullOrEmpty(_activeCamClientId) &&
                                         !string.Equals(_activeCamClientId, client.Id, StringComparison.Ordinal) &&
                                         _lastPhoneMirrorUtc != DateTime.MinValue &&
                                         (DateTime.UtcNow - _lastPhoneMirrorUtc).TotalSeconds < 3.5;
                        if (otherLive)
                        {
                            // Do NOT switch active source on text meta alone before a valid frame arrives
                            return;
                        }
                    }
                    else
                    {
                        if (!string.IsNullOrEmpty(_activeCamClientId) && !string.Equals(_activeCamClientId, client.Id, StringComparison.Ordinal))
                        {
                            return;
                        }
                        _activeCamClientId = "";
                        _lastPhoneMirrorJpeg = null;
                        _lastPhoneMirrorUtc = DateTime.MinValue;
                        _motionDetector.Reset();
                    }
                }
                _server.BroadcastText("desktop", message);
                _server.BroadcastText("stage", message);
                return;
            }

            if (type == "studio_mode")
            {
                string mode = Protocol.GetString(msg, "mode", "both").ToLowerInvariant();
                if (mode != "screen" && mode != "cam" && mode != "both") mode = "both";
                _studioMode = mode;
                BroadcastEvent("studio_mode", new Dictionary<string, object> { { "mode", _studioMode } });
                BroadcastStatus();
                return;
            }

            if (type == "save_replay")
            {
                Dictionary<string, object> r = SaveReplayClip();
                r["type"] = "replay_saved";
                _server.SendText(client, Protocol.ToJson(r));
                return;
            }

            if (type == "adb_input" && string.Equals(client.Role, "desktop", StringComparison.OrdinalIgnoreCase))
            {
                DispatchAdbInput(msg);
                return;
            }

            if (type == "laser_move")
            {
                double lx = Protocol.GetDouble(msg, "x", 0.5);
                double ly = Protocol.GetDouble(msg, "y", 0.5);
                string color = Protocol.GetString(msg, "color", "red");
                _laser.ShowLaser(lx, ly, _streamer.GetActiveMonitorBounds(), color);
                return;
            }

            if (type == "laser_hide")
            {
                _laser.HideLaser();
                return;
            }

            if (type == "keep_awake")
            {
                SetKeepAwake(Protocol.GetBool(msg, "enabled", !_keepAwake));
                BroadcastStatus();
                return;
            }

            if (type == "ocr_quick")
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    int w, h;
                    byte[] jpg = _streamer.CaptureJpegFrame(out w, out h);
                    string err;
                    string txt = OcrAiService.ExtractTextFromImageBytes(jpg, out err);
                    if (!string.IsNullOrEmpty(txt))
                    {
                        if (ClipboardBridge.SetText(txt))
                        {
                            _lastClipboard = txt;
                            BroadcastEvent("clipboard_update", new Dictionary<string, object> { { "text", txt }, { "from", "OCR" } });
                        }
                    }
                    _server.SendText(client, Protocol.ToJson(new Dictionary<string, object>
                    {
                        { "type", "ocr_result" },
                        { "text", txt },
                        { "error", err ?? "" }
                    }));
                });
                return;
            }

            if (type == "gamepad_keys")
            {
                List<string> desired = new List<string>();
                object rawKeys;
                if (msg.TryGetValue("keys", out rawKeys) && rawKeys is object[])
                {
                    object[] arr = (object[])rawKeys;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        if (arr[i] != null) desired.Add(arr[i].ToString());
                    }
                }
                InputInjector.SyncHeldKeys(client.HeldKeys, desired);
                int mdx = Protocol.GetInt(msg, "dx", 0);
                int mdy = Protocol.GetInt(msg, "dy", 0);
                if (mdx != 0 || mdy != 0) InputInjector.MoveMouseRelative(mdx, mdy);
                return;
            }

            if (type == "gamepad_btn")
            {
                string key = Protocol.GetString(msg, "key", "");
                bool down = Protocol.GetBool(msg, "down", true);
                InputInjector.SetKeyHold(key, down);
                return;
            }

            if (type == "gamepad_release")
            {
                InputInjector.ReleaseAllKeys(client.HeldKeys);
                InputInjector.ReleaseAllMouseButtons(client.HeldMouseButtons);
                return;
            }

            if (type == "handoff_open_url")
            {
                TryOpenSafeUrl(Protocol.GetString(msg, "url", ""));
                return;
            }

            if (type == "power_timer")
            {
                bool cancel = Protocol.GetBool(msg, "cancel", false);
                if (cancel) _powerTimer.Cancel();
                else _powerTimer.Schedule(Protocol.GetString(msg, "action", "sleep"), Protocol.GetInt(msg, "minutes", 0));
                return;
            }

            if (type == "ai_copilot")
            {
                string question = Protocol.GetString(msg, "question", "");
                ThreadPool.QueueUserWorkItem(delegate
                {
                    Dictionary<string, object> res = RunScreenCoPilot(question);
                    res["type"] = "ai_copilot_result";
                    if (!client.IsClosed) _server.SendText(client, Protocol.ToJson(res));
                });
                return;
            }

            if (type == "voice_intent")
            {
                string spoken = Protocol.GetString(msg, "text", "");
                ThreadPool.QueueUserWorkItem(delegate
                {
                    Dictionary<string, object> res = RunVoiceIntent(spoken);
                    res["type"] = "voice_intent_result";
                    if (!client.IsClosed) _server.SendText(client, Protocol.ToJson(res));
                });
                return;
            }

            if (type == "teleprompter_stop")
            {
                _teleprompterRunning = false;
                BroadcastEvent("teleprompter", new Dictionary<string, object>
                {
                    { "text", _teleprompterText },
                    { "speed", _teleprompterSpeed },
                    { "running", false }
                });
                BroadcastStatus();
                return;
            }

            if (type == "display_mode")
            {
                string mode = Protocol.GetString(msg, "mode", "mirror");
                bool stopExt = Protocol.GetBool(msg, "stop", false);
                string summary;
                _extended.SetDisplayMode(mode, stopExt, out summary);
                BroadcastEvent("extended_notice", new Dictionary<string, object> { { "kind", "mode" }, { "message", summary }, { "count", 0 } });
                BroadcastStatus();
                return;
            }

            if (type == "display_shuttle")
            {
                string summary;
                bool ok = _extended.ShuttleActiveWindow(out summary);
                BroadcastEvent("extended_notice", new Dictionary<string, object> { { "kind", "shuttle" }, { "message", summary }, { "count", ok ? 1 : 0 } });
                BroadcastStatus();
                return;
            }

            if (type == "display_rescue")
            {
                int rescued = _extended.RescueAllWindows();
                string summary = rescued > 0
                    ? ("Đã cứu hộ " + rescued + " cửa sổ về Laptop!")
                    : "Tất cả cửa sổ đều đang nằm an toàn trên Laptop.";
                BroadcastEvent("extended_notice", new Dictionary<string, object> { { "kind", "rescue" }, { "message", summary }, { "count", rescued } });
                BroadcastStatus();
                return;
            }

            if (type == "display_profile_save")
            {
                string dev = Protocol.GetString(msg, "device", client.DeviceName);
                string dMode = Protocol.GetString(msg, "displayMode", "");
                string ori = Protocol.GetString(msg, "orientation", "portrait");
                string side = Protocol.GetString(msg, "deskSide", "right");
                string preset = Protocol.GetString(msg, "readingPreset", "fit");
                double zoom = Protocol.GetDouble(msg, "zoomScale", 1.0);
                _extended.SaveDeviceProfile(dev, dMode, ori, side, preset, zoom);
                BroadcastStatus();
                return;
            }
        }

        private void SetKeepAwake(bool enabled)
        {
            _keepAwake = enabled;
            try
            {
                SetThreadExecutionState(enabled ? (ES_CONTINUOUS | ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED) : ES_CONTINUOUS);
            }
            catch { }
        }

        private bool DispatchAdbInput(Dictionary<string, object> msg)
        {
            string serial = Protocol.GetString(msg, "serial", "");
            string kind = Protocol.GetString(msg, "kind", "");
            switch (kind)
            {
                case "tap":
                    return _adb.SendTap(serial, Protocol.GetDouble(msg, "x", 0.5), Protocol.GetDouble(msg, "y", 0.5));
                case "swipe":
                    return _adb.SendSwipe(
                        serial,
                        Protocol.GetDouble(msg, "x1", 0.5),
                        Protocol.GetDouble(msg, "y1", 0.7),
                        Protocol.GetDouble(msg, "x2", 0.5),
                        Protocol.GetDouble(msg, "y2", 0.3),
                        Protocol.GetInt(msg, "durationMs", 240));
                case "key":
                    return _adb.SendKeyEvent(serial, Protocol.GetInt(msg, "keyCode", 4));
                case "text":
                    return _adb.SendText(serial, Protocol.GetString(msg, "text", ""));
                case "url":
                    return _adb.OpenUrl(serial, Protocol.GetString(msg, "url", ""));
                default:
                    return false;
            }
        }

        private void HandleWsBinary(WsClient client, byte[] data)
        {
            if (client.IsClosed || client.IsReadOnly || data == null || data.Length < 9) return;
            if (data[0] == Protocol.FRAME_PHONE_MIRROR)
            {
                byte[] jpg = new byte[data.Length - 9];
                Buffer.BlockCopy(data, 9, jpg, 0, jpg.Length);
                if (jpg.Length < 4 || jpg[0] != 0xFF || jpg[1] != 0xD8) return;
                lock (_camLock)
                {
                    DateTime now = DateTime.UtcNow;
                    bool currentIsAlive = !string.IsNullOrEmpty(_activeCamClientId) &&
                                          !string.Equals(_activeCamClientId, client.Id, StringComparison.Ordinal) &&
                                          _lastPhoneMirrorUtc != DateTime.MinValue &&
                                          (now - _lastPhoneMirrorUtc).TotalSeconds < 3.5;
                    if (currentIsAlive)
                    {
                        // Lock onto active camera source so two simultaneous phones don't interleave or corrupt MotionDetector
                        return;
                    }
                    if (!string.Equals(_activeCamClientId, client.Id, StringComparison.Ordinal))
                    {
                        _activeCamClientId = client.Id;
                        _motionDetector.Reset();
                    }
                    _lastPhoneMirrorJpeg = jpg;
                    _lastPhoneMirrorUtc = now;
                }
                _server.BroadcastBinary("desktop", false, data);
                _server.BroadcastBinary("stage", false, data);

                if (_motionAlertEnabled)
                {
                    double score;
                    lock (_camLock)
                    {
                        score = _motionDetector.ProcessJpegAndScore(jpg);
                    }
                    if (score >= 0.14 && (DateTime.UtcNow - _lastMotionAlertUtc).TotalSeconds >= 5.0)
                    {
                        _lastMotionAlertUtc = DateTime.UtcNow;
                        string saved = _files.SaveFile("received", "motion_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".jpg", jpg);
                        _audit.Add("warn", "Cảnh báo chuyển động Camera", saved + " (" + Math.Round(score * 100) + "%)");
                        BroadcastAudit();
                        BroadcastEvent("files_updated", new Dictionary<string, object> { { "saved", saved }, { "bucket", "received" } });
                        BroadcastEvent("motion_alert", new Dictionary<string, object> { { "score", score }, { "saved", saved } });
                    }
                }
            }
        }

        private void HandleWsDisconnected(WsClient client)
        {
            try { InputInjector.ReleaseAllKeys(client.HeldKeys); } catch { }
            try { InputInjector.ReleaseAllMouseButtons(client.HeldMouseButtons); } catch { }
            if (string.Equals(client.Role, "mobile", StringComparison.OrdinalIgnoreCase))
            {
                bool shouldClearCam = false;
                lock (_camLock)
                {
                    if (string.Equals(_activeCamClientId, client.Id, StringComparison.Ordinal))
                    {
                        _activeCamClientId = "";
                        _lastPhoneMirrorJpeg = null;
                        _lastPhoneMirrorUtc = DateTime.MinValue;
                        _motionDetector.Reset();
                        shouldClearCam = true;
                    }
                }
                if (shouldClearCam)
                {
                    BroadcastEvent("phone_mirror_meta", new Dictionary<string, object>
                    {
                        { "active", false },
                        { "clientId", client.Id }
                    });
                }

                List<WsClient> rem = _server.GetClientsSnapshot();
                int activeMobiles = 0;
                for (int i = 0; i < rem.Count; i++)
                {
                    if (!rem[i].IsClosed && rem[i].Id != client.Id && string.Equals(rem[i].Role, "mobile", StringComparison.OrdinalIgnoreCase))
                    {
                        activeMobiles++;
                    }
                }
                if (activeMobiles == 0)
                {
                    _extended.OnAllMobilesDisconnectedTransient();
                }
            }
            BroadcastStatus();
        }

        private bool HandleHttpStream(HttpRequestData req, Stream stream)
        {
            if (req.Method != "GET") return false;
            if (req.Path == "/api/files/download")
            {
                return StreamFileDownload(req, stream);
            }
            bool isPhone = req.Path == "/stream/phone.mjpeg";
            bool isStudio = req.Path == "/stream/studio.mjpeg";
            if (!isPhone && !isStudio) return false;
            if (!IsAuthorized(req))
            {
                byte[] unauth = Encoding.ASCII.GetBytes("HTTP/1.1 401 Unauthorized\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                stream.Write(unauth, 0, unauth.Length);
                return true;
            }

            byte[] hdr = Encoding.ASCII.GetBytes(
                "HTTP/1.1 200 OK\r\n" +
                "Content-Type: multipart/x-mixed-replace; boundary=nexlinkframe\r\n" +
                "Cache-Control: no-cache\r\n\r\n");
            stream.Write(hdr, 0, hdr.Length);
            stream.Flush();

            byte[] lastSent = null;
            int idleTick = 0;
            bool streamIsLocal = IsTrueLocal(req);
            long startAuthEpoch = Interlocked.Read(ref _authEpoch);
            long startPanicEpoch = Interlocked.Read(ref _panicEpoch);
            while (_running)
            {
                if (Interlocked.Read(ref _panicEpoch) != startPanicEpoch) break;
                if (!streamIsLocal && Interlocked.Read(ref _authEpoch) != startAuthEpoch) break;
                try
                {
                    byte[] cur = null;
                    bool shouldSend = false;
                    if (isStudio)
                    {
                        int sw, sh;
                        byte[] screenJpg = _streamer.Paused
                            ? BuildStudioPausedJpeg(_streamer.JpegCodec)
                            : _streamer.GetCachedOrFreshFullJpeg(60, out sw, out sh);
                        bool camOnline = _lastPhoneMirrorUtc != DateTime.MinValue &&
                                         (DateTime.UtcNow - _lastPhoneMirrorUtc).TotalSeconds < 3.5;
                        cur = ReplayBufferService.ComposeStudioFrame(screenJpg, _lastPhoneMirrorJpeg, _studioMode, camOnline, _streamer.JpegCodec);
                        shouldSend = cur != null && cur.Length > 0;
                    }
                    else
                    {
                        cur = _lastPhoneMirrorJpeg;
                        shouldSend = cur != null && cur.Length > 0 && (!object.ReferenceEquals(cur, lastSent) || idleTick >= 15);
                    }

                    if (shouldSend)
                    {
                        lastSent = cur;
                        idleTick = 0;
                        string partHdr =
                            "--nexlinkframe\r\n" +
                            "Content-Type: image/jpeg\r\n" +
                            "Content-Length: " + cur.Length + "\r\n\r\n";
                        byte[] ph = Encoding.ASCII.GetBytes(partHdr);
                        stream.Write(ph, 0, ph.Length);
                        stream.Write(cur, 0, cur.Length);
                        stream.Write(new byte[] { (byte)'\r', (byte)'\n' }, 0, 2);
                        stream.Flush();
                    }
                    else
                    {
                        idleTick++;
                    }
                    Thread.Sleep(isStudio ? 55 : 45);
                }
                catch
                {
                    break;
                }
            }
            return true;
        }

        private bool StreamFileDownload(HttpRequestData req, Stream stream)
        {
            string fileName = "";
            string bucket = "shared";
            req.Query.TryGetValue("name", out fileName);
            req.Query.TryGetValue("bucket", out bucket);
            string fullPath;
            if (!_files.TryResolveFilePath(bucket, fileName, out fullPath))
            {
                return false;
            }

            FileStream fs;
            try
            {
                // Share Read only so concurrent writers cannot mutate/grow the file mid-stream against Content-Length.
                fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
            catch
            {
                return false;
            }

            try
            {
                using (fs)
                {
                    long totalLen = fs.Length;
                    string safeDispositionName = Path.GetFileName(fullPath).Replace("\"", "").Replace("\r", "").Replace("\n", "");
                    StringBuilder sb = new StringBuilder();
                    sb.Append("HTTP/1.1 200 OK\r\n");
                    sb.Append("Content-Type: application/octet-stream\r\n");
                    sb.AppendFormat("Content-Length: {0}\r\n", totalLen);
                    sb.Append("X-Content-Type-Options: nosniff\r\n");
                    sb.Append("X-Frame-Options: SAMEORIGIN\r\n");
                    sb.Append("Referrer-Policy: no-referrer\r\n");
                    sb.Append("Connection: close\r\n");
                    sb.AppendFormat("Content-Disposition: attachment; filename=\"{0}\"\r\n\r\n", safeDispositionName);
                    byte[] hdr = Encoding.UTF8.GetBytes(sb.ToString());
                    stream.Write(hdr, 0, hdr.Length);

                    long remaining = totalLen;
                    byte[] buf = new byte[65536];
                    while (remaining > 0)
                    {
                        int toRead = (int)Math.Min(buf.Length, remaining);
                        int read = fs.Read(buf, 0, toRead);
                        if (read <= 0) break;
                        stream.Write(buf, 0, read);
                        remaining -= read;
                    }
                    stream.Flush();
                }
            }
            catch { }
            return true;
        }

        private byte[] _cachedStudioPausedJpg = null;
        private byte[] BuildStudioPausedJpeg(System.Drawing.Imaging.ImageCodecInfo codec)
        {
            if (_cachedStudioPausedJpg != null) return _cachedStudioPausedJpg;
            try
            {
                using (Bitmap bmp = new Bitmap(960, 540))
                using (Graphics g = Graphics.FromImage(bmp))
                using (MemoryStream ms = new MemoryStream())
                {
                    g.Clear(Color.FromArgb(10, 15, 28));
                    using (Font f = new Font("Segoe UI", 22f, FontStyle.Bold))
                    using (Brush b = new SolidBrush(Color.FromArgb(203, 213, 225)))
                    using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    {
                        g.DrawString("Man hinh Laptop dang tam dung Stream", f, b, new RectangleF(20, 20, 920, 500), sf);
                    }
                    bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Jpeg);
                    _cachedStudioPausedJpg = ms.ToArray();
                    return _cachedStudioPausedJpg;
                }
            }
            catch
            {
                return null;
            }
        }

        private Dictionary<string, object> SaveReplayClip()
        {
            int count;
            string err;
            string savedName = _replay.SaveAviToDirectory(_files.ReceivedDir, MonotonicMs(), out count, out err);
            bool ok = !string.IsNullOrEmpty(savedName);
            if (ok)
            {
                _audit.Add("info", "Lưu Replay 30s", savedName + " (" + count + " khung hình)");
                BroadcastAudit();
                BroadcastEvent("files_updated", new Dictionary<string, object> { { "saved", savedName }, { "bucket", "received" } });
                BroadcastEvent("replay_saved", new Dictionary<string, object> { { "ok", true }, { "name", savedName }, { "frames", count } });
            }
            return new Dictionary<string, object>
            {
                { "ok", ok },
                { "name", savedName ?? "" },
                { "frames", count },
                { "error", err ?? "" }
            };
        }

        private void ExecuteMacro(string action)
        {
            if (string.IsNullOrEmpty(action)) return;
            switch (action.ToLowerInvariant())
            {
                case "play_pause": InputInjector.SendKeyCombo("MEDIA_PLAY_PAUSE"); break;
                case "next": InputInjector.SendKeyCombo("MEDIA_NEXT"); break;
                case "prev": InputInjector.SendKeyCombo("MEDIA_PREV"); break;
                case "vol_up": InputInjector.SendKeyCombo("VOLUME_UP"); break;
                case "vol_down": InputInjector.SendKeyCombo("VOLUME_DOWN"); break;
                case "vol_mute": InputInjector.SendKeyCombo("VOLUME_MUTE"); break;
                case "show_desktop": InputInjector.SendKeyCombo("WIN+D"); break;
                case "task_view": InputInjector.SendKeyCombo("WIN+TAB"); break;
                case "alt_tab": InputInjector.SendKeyCombo("ALT+TAB"); break;
                case "copy": InputInjector.SendKeyCombo("CTRL+C"); break;
                case "paste": InputInjector.SendKeyCombo("CTRL+V"); break;
                case "undo": InputInjector.SendKeyCombo("CTRL+Z"); break;
                case "screenshot":
                    int w, h;
                    byte[] jpg = _streamer.CaptureJpegFrame(out w, out h);
                    string saved = _files.SaveFile("received", "laptop_shot_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".jpg", jpg);
                    BroadcastEvent("files_updated", new Dictionary<string, object> { { "saved", saved }, { "bucket", "received" } });
                    break;
                case "save_replay":
                    SaveReplayClip();
                    break;
                case "lock":
                    try { Process.Start("rundll32.exe", "user32.dll,LockWorkStation"); } catch { }
                    break;
            }
        }

        private void StreamLoop()
        {
            Stopwatch fpsWatch = Stopwatch.StartNew();
            Stopwatch keyframeWatch = Stopwatch.StartNew();
            Stopwatch replaySampleWatch = Stopwatch.StartNew();
            int frameCount = 0;
            long byteSum = 0;
            double lastCx = -1, lastCy = -1;

            while (_running)
            {
                try
                {
                    bool anyWatcher = false;
                    bool anyStage = false;
                    List<WsClient> clients = _server.GetClientsSnapshot();
                    for (int i = 0; i < clients.Count; i++)
                    {
                        if (!clients[i].IsClosed && string.Equals(clients[i].Role, "stage", StringComparison.OrdinalIgnoreCase))
                        {
                            anyStage = true;
                        }
                        if (!clients[i].IsClosed && clients[i].WantsStream)
                        {
                            anyWatcher = true;
                        }
                    }

                    if (!anyWatcher && !anyStage)
                    {
                        _actualFps = 0;
                        _bytesPerSec = 0;
                        if (_replay.Enabled && !_streamer.Paused && replaySampleWatch.ElapsedMilliseconds >= 150)
                        {
                            replaySampleWatch.Restart();
                            int rw, rh;
                            byte[] rJpg = _streamer.CaptureJpegFrame(out rw, out rh);
                            _replay.PushFrame(rJpg, rw, rh, MonotonicMs());
                        }
                        Thread.Sleep(110);
                        continue;
                    }

                    if (_streamer.Paused)
                    {
                        _actualFps = 0;
                        _bytesPerSec = 0;
                        Thread.Sleep(120);
                        continue;
                    }

                    Stopwatch frameWatch = Stopwatch.StartNew();
                    bool forceKey = keyframeWatch.ElapsedMilliseconds >= 2000;
                    int w, h, tx, ty, tw, th;
                    bool isTile;
                    byte[] jpeg = _streamer.CaptureSmartFrame(forceKey, out w, out h, out isTile, out tx, out ty, out tw, out th);
                    if (jpeg != null)
                    {
                        if (forceKey || !isTile) keyframeWatch.Restart();
                        if (_replay.Enabled)
                        {
                            if (!isTile)
                            {
                                _replay.PushFrame(jpeg, w, h, MonotonicMs());
                                replaySampleWatch.Restart();
                            }
                            else if (replaySampleWatch.ElapsedMilliseconds >= 160)
                            {
                                replaySampleWatch.Restart();
                                int rw, rh;
                                byte[] fullR = _streamer.EncodeLastCapturedFullJpeg(out rw, out rh);
                                _replay.PushFrame(fullR, rw, rh, MonotonicMs());
                            }
                        }

                        byte[] packet;
                        if (isTile)
                        {
                            packet = Protocol.PackTileFrame(w, h, tx, ty, tw, th, jpeg);
                        }
                        else
                        {
                            uint ts = (uint)(Environment.TickCount & 0x7FFFFFFF);
                            packet = Protocol.PackMediaFrame(Protocol.FRAME_LAPTOP_SCREEN, w, h, ts, jpeg);
                        }
                        Stopwatch sendWatch = Stopwatch.StartNew();
                        if (anyWatcher) _server.BroadcastBinary("mobile", true, packet);
                        if (anyStage) _server.BroadcastBinary("stage", false, packet);
                        sendWatch.Stop();
                        _streamer.ReportSendLatencyMs(sendWatch.ElapsedMilliseconds, packet.Length);
                        frameCount++;
                        byteSum += packet.Length;
                    }

                    double cx, cy;
                    if (_streamer.TryGetNormalizedCursor(out cx, out cy) &&
                        (Math.Abs(cx - lastCx) > 0.0012 || Math.Abs(cy - lastCy) > 0.0012))
                    {
                        lastCx = cx;
                        lastCy = cy;
                        _server.BroadcastText("mobile", Protocol.ToJson(new Dictionary<string, object>
                        {
                            { "type", "cursor" },
                            { "x", Math.Round(cx, 4) },
                            { "y", Math.Round(cy, 4) }
                        }));
                    }

                    if (fpsWatch.ElapsedMilliseconds >= 1000)
                    {
                        double sec = fpsWatch.ElapsedMilliseconds / 1000.0;
                        _actualFps = Math.Round(frameCount / sec, 1);
                        _bytesPerSec = (long)(byteSum / sec);
                        frameCount = 0;
                        byteSum = 0;
                        fpsWatch.Restart();
                        BroadcastTelemetry();
                    }

                    int targetMs = Math.Max(16, 1000 / Math.Max(1, _streamer.TargetFps));
                    int elapsed = (int)frameWatch.ElapsedMilliseconds;
                    if (elapsed < targetMs)
                    {
                        Thread.Sleep(targetMs - elapsed);
                    }
                }
                catch
                {
                    Thread.Sleep(200);
                }
            }
        }

        private static long MonotonicMs()
        {
            return (long)((Stopwatch.GetTimestamp() * 1000.0) / Math.Max(1L, Stopwatch.Frequency));
        }

        private void AudioLoop()
        {
            while (_running)
            {
                try
                {
                    bool anyAudio = false;
                    List<WsClient> clients = _server.GetClientsSnapshot();
                    for (int i = 0; i < clients.Count; i++)
                    {
                        if (!clients[i].IsClosed && clients[i].WantsAudio)
                        {
                            anyAudio = true;
                            break;
                        }
                    }

                    if (!anyAudio)
                    {
                        if (_audio.IsInitialized) _audio.Dispose();
                        Thread.Sleep(150);
                        continue;
                    }

                    if (!_audio.IsInitialized)
                    {
                        string err;
                        if (!_audio.TryStart(out err))
                        {
                            Thread.Sleep(1000);
                            continue;
                        }
                    }

                    bool hasSound;
                    byte[] pcm = _audio.ReadAvailablePcm16(out hasSound);
                    if (pcm != null && pcm.Length > 0 && hasSound)
                    {
                        byte[] pkt = Protocol.PackAudioFrame(_audio.SampleRate, _audio.Channels, pcm);
                        _server.BroadcastAudioBinary(pkt);
                    }
                    Thread.Sleep(25);
                }
                catch
                {
                    Thread.Sleep(250);
                }
            }
        }

        private void SmartWatcherLoop()
        {
            string lastProfile = "";
            string lastProc = "";
            int tick = 0;
            HashSet<string> seenNotifKeys = new HashSet<string>();

            while (_running)
            {
                Thread.Sleep(800);
                tick++;

                try
                {
                    ActiveWindowSnapshot win = WindowTracker.GetActiveWindow();
                    if (!string.Equals(win.ProcessName, "NexLink", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrEmpty(win.ProcessName))
                    {
                        _lastActiveWindow = win;
                        if (!string.Equals(win.Profile, lastProfile, StringComparison.Ordinal) ||
                            !string.Equals(win.ProcessName, lastProc, StringComparison.OrdinalIgnoreCase))
                        {
                            lastProfile = win.Profile;
                            lastProc = win.ProcessName;
                            BroadcastEvent("active_app", new Dictionary<string, object> { { "window", win } });
                        }
                    }
                }
                catch { }

                // Poll Android battery & notifications every ~4.8s if ADB device is attached
                if (tick % 6 == 0)
                {
                    try
                    {
                        string adbPath = _adb.FindExecutable("adb.exe");
                        if (!string.IsNullOrEmpty(adbPath))
                        {
                            AdbStatusSnapshot st = _adb.GetStatus();
                            string activeSerial = null;
                            string usbSerial = null;
                            for (int i = 0; i < st.Devices.Count; i++)
                            {
                                if (st.Devices[i].State == "device")
                                {
                                    if (activeSerial == null) activeSerial = st.Devices[i].Serial;
                                    if (usbSerial == null && st.Devices[i].Transport == "USB") usbSerial = st.Devices[i].Serial;
                                }
                            }
                            if (string.IsNullOrEmpty(usbSerial))
                            {
                                _lastUsbReversedSerial = "";
                            }
                            else if (!string.Equals(usbSerial, _lastUsbReversedSerial, StringComparison.Ordinal))
                            {
                                bool revOk;
                                _adb.EnableUsbReverse(usbSerial, _server.HttpPort, _server.HttpsPort, out revOk);
                                if (revOk)
                                {
                                    _lastUsbReversedSerial = usbSerial;
                                    _audit.Add("info", "Tự động bật USB 1ms", usbSerial + " -> 127.0.0.1:" + _server.HttpPort);
                                    BroadcastAudit();
                                }
                            }
                            if (!string.IsNullOrEmpty(activeSerial))
                            {
                                _lastBattery = AdbNotificationWatcher.QueryBattery(adbPath, activeSerial);
                                List<AndroidNotificationItem> notifs = AdbNotificationWatcher.QueryNotifications(adbPath, activeSerial);
                                List<AndroidNotificationItem> fresh = new List<AndroidNotificationItem>();
                                for (int n = 0; n < notifs.Count; n++)
                                {
                                    if (!seenNotifKeys.Contains(notifs[n].Key))
                                    {
                                        seenNotifKeys.Add(notifs[n].Key);
                                        fresh.Add(notifs[n]);
                                    }
                                }
                                if (seenNotifKeys.Count > 200) seenNotifKeys.Clear();
                                _lastNotifications = notifs;

                                _server.BroadcastText("desktop", Protocol.ToJson(new Dictionary<string, object>
                                {
                                    { "type", "android_sync" },
                                    { "battery", _lastBattery },
                                    { "notifications", notifs },
                                    { "fresh", fresh }
                                }));

                                if (_autoPhotoClip)
                                {
                                    string newestImg = _adb.GetNewestPhoneMediaPath(adbPath, activeSerial);
                                    if (!string.IsNullOrEmpty(newestImg))
                                    {
                                        if (string.IsNullOrEmpty(_lastAutoPhotoPath))
                                        {
                                            _lastAutoPhotoPath = newestImg;
                                        }
                                        else if (!string.Equals(newestImg, _lastAutoPhotoPath, StringComparison.Ordinal))
                                        {
                                            _lastAutoPhotoPath = newestImg;
                                            byte[] imgBytes = _adb.PullFileBytes(adbPath, activeSerial, newestImg);
                                            if (imgBytes != null && imgBytes.Length > 32)
                                            {
                                                string photoName = "phone_" + Path.GetFileName(newestImg);
                                                string savedPhoto = _files.SaveFile("received", photoName, imgBytes);
                                                bool clipOk = ClipboardBridge.SetImageBytes(imgBytes);
                                                BroadcastEvent("files_updated", new Dictionary<string, object> { { "saved", savedPhoto }, { "bucket", "received" } });
                                                BroadcastEvent("instant_photo", new Dictionary<string, object> { { "name", savedPhoto }, { "copiedToClipboard", clipOk } });
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                }

                // Proximity Auto-Lock check
                try
                {
                    int mobileCount = 0;
                    List<WsClient> clients = _server.GetClientsSnapshot();
                    for (int c = 0; c < clients.Count; c++)
                    {
                        if (!clients[c].IsClosed && string.Equals(clients[c].Role, "mobile", StringComparison.OrdinalIgnoreCase))
                        {
                            mobileCount++;
                        }
                    }

                    if (mobileCount > 0)
                    {
                        _everHadMobile = true;
                        _allMobileLostUtc = DateTime.MinValue;
                        _proximityTriggered = false;
                    }
                    else if (_proximityLock && _everHadMobile && !_proximityTriggered)
                    {
                        if (_allMobileLostUtc == DateTime.MinValue)
                        {
                            _allMobileLostUtc = DateTime.UtcNow;
                            BroadcastEvent("proximity_warning", new Dictionary<string, object> { { "seconds", _proximityDelaySec } });
                        }
                        else if ((DateTime.UtcNow - _allMobileLostUtc).TotalSeconds >= _proximityDelaySec)
                        {
                            _proximityTriggered = true;
                            InputInjector.SendKeyCombo("MEDIA_PLAY_PAUSE");
                            try { Process.Start("rundll32.exe", "user32.dll,LockWorkStation"); } catch { }
                        }
                    }
                }
                catch { }
            }
        }

        private void ClipboardLoop()
        {
            try { _lastClipboard = ClipboardBridge.GetText(); } catch { }
            while (_running)
            {
                Thread.Sleep(750);
                try
                {
                    string current = ClipboardBridge.GetText();
                    if (!string.Equals(current, _lastClipboard, StringComparison.Ordinal))
                    {
                        _lastClipboard = current;
                        BroadcastEvent("clipboard_update", new Dictionary<string, object>
                        {
                            { "text", current },
                            { "from", "Laptop" }
                        });
                    }
                }
                catch { }
            }
        }

        private void SendCursorToClient(WsClient client)
        {
            double cx, cy;
            if (client != null && !client.IsClosed && _streamer.TryGetNormalizedCursor(out cx, out cy))
            {
                _server.SendText(client, Protocol.ToJson(new Dictionary<string, object>
                {
                    { "type", "cursor" },
                    { "x", Math.Round(cx, 4) },
                    { "y", Math.Round(cy, 4) }
                }));
            }
        }

        private void BroadcastStatus()
        {
            _server.BroadcastAdminText(Protocol.ToJson(new Dictionary<string, object>
            {
                { "type", "status" },
                { "status", BuildStatusSnapshot(true) }
            }));
            string safeStatusJson = Protocol.ToJson(new Dictionary<string, object>
            {
                { "type", "status" },
                { "status", BuildStatusSnapshot(false) }
            });
            _server.BroadcastText("mobile", safeStatusJson);
            _server.BroadcastText("stage", safeStatusJson);
        }

        private void BroadcastTelemetry()
        {
            _server.BroadcastText(null, Protocol.ToJson(new Dictionary<string, object>
            {
                { "type", "telemetry" },
                { "fps", _actualFps },
                { "bytesPerSec", _bytesPerSec },
                { "skippedFrames", _streamer.SkippedFrames }
            }));
        }

        private void BroadcastEvent(string type, Dictionary<string, object> data)
        {
            if (data == null) data = new Dictionary<string, object>();
            data["type"] = type;
            _server.BroadcastText(null, Protocol.ToJson(data));
        }

        public Dictionary<string, object> BuildStatusSnapshot(bool includePin)
        {
            List<WsClient> wsClients = _server.GetClientsSnapshot();
            List<Dictionary<string, object>> clientList = new List<Dictionary<string, object>>();
            for (int i = 0; i < wsClients.Count; i++)
            {
                WsClient c = wsClients[i];
                string cleanIp = (c.RemoteIp ?? "").Replace("::ffff:", "");
                clientList.Add(new Dictionary<string, object>
                {
                    { "id", c.Id },
                    { "role", c.Role },
                    { "deviceName", c.DeviceName },
                    { "remoteIp", cleanIp },
                    { "wantsStream", c.WantsStream },
                    { "framesSent", c.FramesSent }
                });
            }

            Dictionary<string, object> snap = new Dictionary<string, object>();
            snap["machineName"] = Environment.MachineName;
            snap["httpPort"] = _server.HttpPort;
            snap["httpsPort"] = _server.HttpsPort;
            snap["httpsRunning"] = _server.HttpsRunning;
            snap["addresses"] = NetworkHelper.GetLanAddresses();
            snap["monitors"] = _streamer.GetMonitors();
            snap["stream"] = new Dictionary<string, object>
            {
                { "monitorIndex", _streamer.MonitorIndex },
                { "quality", _streamer.Quality },
                { "maxWidth", _streamer.MaxWidth },
                { "targetFps", _streamer.TargetFps },
                { "paused", _streamer.Paused },
                { "focusWindow", _streamer.FocusActiveWindow },
                { "actualFps", _actualFps },
                { "bytesPerSec", _bytesPerSec }
            };
            snap["clients"] = clientList;
            snap["pinRequired"] = _pinRequired;
            snap["lastSnapshot"] = _lastPhoneSnapshotName;
            snap["keepAwake"] = _keepAwake;
            snap["proximityLock"] = _proximityLock;
            snap["proximityDelaySec"] = _proximityDelaySec;
            snap["tunnel"] = BuildTunnelSnapshot();
            snap["powerTimer"] = new Dictionary<string, object>
            {
                { "action", _powerTimer.ScheduledAction },
                { "remainingSeconds", _powerTimer.RemainingSeconds }
            };
            snap["edgeSwitch"] = new Dictionary<string, object>
            {
                { "enabled", _edgeSwitch.Enabled },
                { "edge", _edgeSwitch.Edge },
                { "inPhone", _edgeSwitch.InPhone }
            };
            snap["autoPhotoClip"] = _autoPhotoClip;
            snap["motionAlertEnabled"] = _motionAlertEnabled;
            snap["studioMode"] = _studioMode;
            snap["camOnline"] = _lastPhoneMirrorUtc != DateTime.MinValue && (DateTime.UtcNow - _lastPhoneMirrorUtc).TotalSeconds < 3.5;
            snap["replay"] = new Dictionary<string, object>
            {
                { "enabled", _replay.Enabled },
                { "privacyPaused", _replay.PrivacyPaused },
                { "bufferedFrames", _replay.BufferedFrames },
                { "bufferedMB", Math.Round(_replay.BufferedBytes / 1048576.0, 1) },
                { "savedCount", _replay.SavedCount }
            };
            snap["teleprompter"] = new Dictionary<string, object>
            {
                { "text", _teleprompterText },
                { "speed", _teleprompterSpeed },
                { "running", _teleprompterRunning }
            };
            snap["extended"] = _extended.BuildSnapshot();
            if (includePin)
            {
                snap["pin"] = _pin;
                snap["viewerPin"] = _viewerPin;
                snap["appSettings"] = _settings.GetSnapshot();
                snap["dataDir"] = _dataDir;
                snap["receivedDir"] = _files.ReceivedDir;
                snap["sharedDir"] = _files.SharedDir;
            }
            return snap;
        }

        private void ApplySettingsSnapshot(AppSettingsData s)
        {
            if (s == null) return;
            _streamer.Quality = s.Quality;
            _streamer.MaxWidth = s.MaxWidth;
            _streamer.TargetFps = s.TargetFps;
            _streamer.FocusActiveWindow = s.FocusActiveWindow;
            _streamer.InvalidateLastFrame();

            lock (_stateLock)
            {
                _pinRequired = _tunnel.Running ? true : s.PinRequired;
                if (s.KeepFixedPin && !string.IsNullOrEmpty(s.FixedPin) && _pin != s.FixedPin)
                {
                    _pin = s.FixedPin;
                    _viewerPin = GenerateViewerPin(_pin);
                    _sessions.Clear();
                }
            }
            SetKeepAwake(s.KeepAwake);
            _proximityLock = s.ProximityLock;
            _proximityDelaySec = s.ProximityDelaySec;
            _autoPhotoClip = s.AutoPhotoClip;
            _replay.SetEnabled(s.ReplayEnabled);
            _edgeSwitch.Configure(s.EdgeSwitchEnabled, s.EdgeSwitchSide, "");
            _files.SetBaseRoot(s.CustomFilesRoot);
        }

        private Dictionary<string, object> RunScreenCoPilot(string question)
        {
            int w, h;
            byte[] jpeg = _streamer.CaptureJpegFrame(out w, out h);
            string ocrErr;
            string ocrText = OcrAiService.ExtractTextFromImageBytes(jpeg, out ocrErr);
            if (string.IsNullOrEmpty(ocrText))
            {
                return new Dictionary<string, object>
                {
                    { "ok", false },
                    { "ocr", "" },
                    { "model", "" },
                    { "answer", "" },
                    { "error", string.IsNullOrEmpty(ocrErr) ? "Không tìm thấy chữ nào trên màn hình Laptop." : ocrErr }
                };
            }

            Dictionary<string, object> st = OcrAiService.GetOllamaStatus();
            List<string> models = st["models"] as List<string>;
            if (models == null || models.Count == 0)
            {
                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "ocr", ocrText },
                    { "model", "" },
                    { "answer", ocrText },
                    { "error", "Ollama chưa bật — hiển thị bản OCR thô." }
                };
            }

            string pickedModel = OcrAiService.PickBestModel(models, ocrText + " " + (question ?? ""));
            string prompt = string.IsNullOrEmpty(question)
                ? "Hãy tóm tắt ngắn gọn nội dung/lỗi đang hiển thị trên màn hình PC bằng tiếng Việt. Nếu là lỗi code hoặc lỗi lệnh, hãy đưa đúng 1 câu lệnh/bước sửa ngắn gọn."
                : question;
            string clippedOcr = ocrText.Length > 3500 ? ocrText.Substring(0, 3500) : ocrText;
            string aiErr;
            string answer = OcrAiService.AskOllama(pickedModel, prompt, clippedOcr, out aiErr);
            return new Dictionary<string, object>
            {
                { "ok", string.IsNullOrEmpty(aiErr) },
                { "ocr", ocrText },
                { "model", pickedModel },
                { "answer", answer },
                { "error", aiErr ?? "" }
            };
        }

        private Dictionary<string, object> RunVoiceIntent(string spoken)
        {
            string raw = (spoken ?? "").Trim();
            if (string.IsNullOrEmpty(raw))
            {
                return new Dictionary<string, object> { { "ok", false }, { "summary", "Không nghe rõ câu lệnh." } };
            }

            string quickSummary = TryQuickVoiceActions(raw);
            if (!string.IsNullOrEmpty(quickSummary))
            {
                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "mode", "instant" },
                    { "summary", quickSummary }
                };
            }

            string aiErr;
            string aiRaw = OcrAiService.ParseVoiceIntentActions(raw, out aiErr);
            if (!string.IsNullOrEmpty(aiErr) || string.IsNullOrEmpty(aiRaw))
            {
                return new Dictionary<string, object>
                {
                    { "ok", false },
                    { "mode", "ai" },
                    { "summary", string.IsNullOrEmpty(aiErr) ? "AI không hiểu câu lệnh." : aiErr }
                };
            }

            string jsonText = ExtractFirstJsonObject(aiRaw);
            Dictionary<string, object> act = Protocol.ParseJson(jsonText);
            string summary = Protocol.GetString(act, "summary", "Đã thực thi lệnh AI");
            string openUrl = Protocol.GetString(act, "openUrl", "");
            string pwrAction = Protocol.GetString(act, "powerAction", "");
            int pwrMin = Protocol.GetInt(act, "powerMinutes", 0);
            string keyCombo = Protocol.GetString(act, "keyCombo", "");
            string typeText = Protocol.GetString(act, "typeText", "");

            if (!string.IsNullOrEmpty(openUrl)) TryOpenSafeUrl(openUrl);
            if (!string.IsNullOrEmpty(pwrAction)) _powerTimer.Schedule(pwrAction, pwrMin);
            if (!string.IsNullOrEmpty(keyCombo)) InputInjector.SendKeyCombo(keyCombo);
            if (!string.IsNullOrEmpty(typeText)) InputInjector.TypeUnicodeText(typeText);

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "mode", "ai" },
                { "summary", summary }
            };
        }

        private string TryQuickVoiceActions(string spoken)
        {
            string lower = spoken.ToLowerInvariant();
            List<string> done = new List<string>();

            if (lower.Contains("youtube")) { TryOpenSafeUrl("https://www.youtube.com"); done.Add("Mở YouTube"); }
            else if (lower.Contains("facebook")) { TryOpenSafeUrl("https://www.facebook.com"); done.Add("Mở Facebook"); }
            else if (lower.Contains("google")) { TryOpenSafeUrl("https://www.google.com"); done.Add("Mở Google"); }

            Match hm = Regex.Match(lower, @"(\d+)\s*(phút|min)");
            int mins = hm.Success ? int.Parse(hm.Groups[1].Value) : 0;
            if (lower.Contains("tắt màn hình")) { _powerTimer.Schedule("monitor_off", mins); done.Add(mins > 0 ? ("Hẹn " + mins + "p tắt màn hình") : "Tắt màn hình"); }
            else if (lower.Contains("khóa máy") || lower.Contains("khoá máy")) { _powerTimer.Schedule("lock", mins); done.Add(mins > 0 ? ("Hẹn " + mins + "p khóa máy") : "Khóa máy"); }
            else if (lower.Contains("ngủ") || lower.Contains("sleep")) { _powerTimer.Schedule("sleep", mins); done.Add(mins > 0 ? ("Hẹn " + mins + "p ngủ") : "Đưa PC về Sleep"); }
            else if (lower.Contains("tắt máy") && mins > 0) { _powerTimer.Schedule("shutdown", mins); done.Add("Hẹn " + mins + "p tắt máy"); }

            if (lower.Contains("tăng âm")) { InputInjector.SendKeyCombo("VOLUME_UP"); done.Add("Tăng âm lượng"); }
            else if (lower.Contains("giảm âm")) { InputInjector.SendKeyCombo("VOLUME_DOWN"); done.Add("Giảm âm lượng"); }
            else if (lower.Contains("tạm dừng") || lower.Contains("dừng nhạc") || lower.Contains("phát nhạc")) { InputInjector.SendKeyCombo("MEDIA_PLAY_PAUSE"); done.Add("Play/Pause Media"); }
            else if (lower.Contains("chụp màn hình")) { InputInjector.SendKeyCombo("WIN+PRINT"); done.Add("Chụp màn hình PC"); }

            return done.Count > 0 ? string.Join(" + ", done.ToArray()) : "";
        }

        public static string ExtractFirstJsonObject(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "{}";
            int s = raw.IndexOf('{');
            int e = raw.LastIndexOf('}');
            if (s >= 0 && e > s) return raw.Substring(s, e - s + 1);
            return "{}";
        }

        private HttpResponseData ServeWebFile(string relativePath)
        {
            string normalized = (relativePath ?? "").TrimStart('/');
            string clean = normalized.Replace('/', Path.DirectorySeparatorChar);
            string full = Path.GetFullPath(Path.Combine(_webDir, clean));
            if (Directory.Exists(_webDir) &&
                full.StartsWith(_webDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                File.Exists(full))
            {
                HttpResponseData resp = new HttpResponseData();
                resp.StatusCode = 200;
                resp.StatusText = "OK";
                resp.ContentType = GetMimeType(full);
                resp.Body = File.ReadAllBytes(full);
                resp.ExtraHeaders["Cache-Control"] = "no-cache";
                return resp;
            }

            string resName = "web." + normalized.Replace('/', '.');
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream rs = asm.GetManifestResourceStream(resName))
            {
                if (rs != null)
                {
                    using (MemoryStream ms = new MemoryStream())
                    {
                        rs.CopyTo(ms);
                        HttpResponseData resp = new HttpResponseData();
                        resp.StatusCode = 200;
                        resp.StatusText = "OK";
                        resp.ContentType = GetMimeType(normalized);
                        resp.Body = ms.ToArray();
                        resp.ExtraHeaders["Cache-Control"] = "no-cache";
                        return resp;
                    }
                }
            }

            return HttpResponseData.Text(404, "Web asset not found: " + relativePath, "text/plain");
        }

        private static string GetMimeType(string filePath)
        {
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            switch (ext)
            {
                case ".html": return "text/html; charset=utf-8";
                case ".css": return "text/css; charset=utf-8";
                case ".js": return "application/javascript; charset=utf-8";
                case ".json": return "application/json; charset=utf-8";
                case ".svg": return "image/svg+xml";
                case ".png": return "image/png";
                case ".jpg":
                case ".jpeg": return "image/jpeg";
                default: return "application/octet-stream";
            }
        }
    }
}
