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

[assembly: AssemblyVersion("2026.12.22.3")]

namespace NexLink.Core
{
    public class NexLinkHost
    {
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
        private sealed class SessionEntry
        {
            public bool ReadOnly;
            public DateTime LastSeenUtc;
            public DateTime ExpiresUtc;
        }

        private sealed class PendingAiAction
        {
            public string Owner;
            public long AuthEpoch;
            public DateTime ExpiresUtc;
            public Dictionary<string, object> Action;
        }

        private readonly Dictionary<string, SessionEntry> _sessions = new Dictionary<string, SessionEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, AuthFailBucket> _authFailures = new Dictionary<string, AuthFailBucket>(StringComparer.OrdinalIgnoreCase);
        private readonly object _pendingAiLock = new object();
        private readonly Dictionary<string, PendingAiAction> _pendingAi = new Dictionary<string, PendingAiAction>(StringComparer.Ordinal);
        private static readonly TimeSpan PendingAiTtl = TimeSpan.FromSeconds(60);
        private readonly string _adminToken = GenerateCryptoToken();
        private int _globalRemoteFails = 0;
        private DateTime _globalRemoteWindowStartUtc = DateTime.MinValue;
        private DateTime _globalRemoteLockedUntilUtc = DateTime.MinValue;
        private static readonly TimeSpan SessionTtl = TimeSpan.FromHours(24);

        private class AuthFailBucket
        {
            public int Count;
            public int StrikeCount;
            public DateTime WindowStartUtc;
            public DateTime LockedUntilUtc;
        }

        private string _pin;
        private string _viewerPin;
        private bool _pinRequired = true;
        private long _authEpoch = 0;
        private long _panicEpoch = 0;
        private volatile bool _running = false;
        private int _exitPending;
        public Action ExitRequested { get; set; }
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
        private volatile bool _autoPhotoClip;
        private string _lastAutoPhotoPath = "";
        private string _lastAutoPhotoSerial = "";
        private int _lastUsbHttpsPort = -1;
        private string _lastUsbReversedSerial = "";
        private string _httpsCertFingerprint = "";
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
            _files = new FileTransferManager(_dataDir, cfg.CustomFilesRoot);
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
            _keepAwake = cfg.KeepAwake;
            if (cfg.EdgeSwitchEnabled) _edgeSwitch.Configure(true, cfg.EdgeSwitchSide, "");
            else _edgeSwitch.Configure(false, cfg.EdgeSwitchSide, "");
            _viewerPin = GenerateViewerPin(_pin);

            _server.OnHttpPreCheck = PreCheckHttp;
            _server.OnHttpRequest = HandleHttp;
            _server.OnHttpStream = HandleHttpStream;
            _server.OnWsConnected = HandleWsConnected;
            _server.OnWsRegistered = delegate(WsClient client)
            {
                if (IsCurrent(client)) BroadcastStatus();
            };
            _server.OnWsText = HandleWsText;
            _server.OnWsBinary = HandleWsBinary;
            _server.OnWsDisconnected = HandleWsDisconnected;
        }

        public int HttpPort { get { return _server.HttpPort; } }
        public int HttpsPort { get { return _server.HttpsPort; } }
        public bool HttpsRunning { get { return _server.HttpsRunning; } }
        public string AdminToken { get { return _adminToken; } }
        public string DashboardUrl { get { return string.Format("http://127.0.0.1:{0}/desktop?admin={1}", _server.HttpPort, _adminToken); } }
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
            _server.BroadcastText(null, "{\"type\":\"app_exiting\"}");
            try { _adb.StopWebMirror(); } catch { }
            try { _adb.StopScrcpy(); } catch { }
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
            bool started = _server.StartHttps(_server.HttpPort + 1, cert, out error);
            if (started)
            {
                try
                {
                    using (var sha = SHA256.Create())
                    {
                        byte[] digest = sha.ComputeHash(cert.RawData);
                        _httpsCertFingerprint = BitConverter.ToString(digest).Replace("-", ":");
                    }
                }
                catch { _httpsCertFingerprint = ""; }
            }
            return started;
        }

        public void DisableHttps()
        {
            _server.StopHttps();
            _httpsCertFingerprint = "";
        }

        public string RotatePin()
        {
            int kicked;
            return RotatePins(false, out kicked);
        }

        private void ReplacePinLocked(string next)
        {
            string viewer;
            do { viewer = GenerateViewerPin(next); } while (viewer == _viewerPin || viewer == _pin);
            _pin = next;
            _viewerPin = viewer;
            _sessions.Clear();
            Interlocked.Increment(ref _authEpoch);
        }

        private string RotatePins(bool panic, out int kicked)
        {
            string next;
            bool saved = true;
            lock (_stateLock)
            {
                do { next = GenerateCryptoPin(_pin); } while (next == _viewerPin);
                var settings = _settings.GetSnapshot();
                var updates = new Dictionary<string, object>();
                if (settings.KeepFixedPin) updates["fixedPin"] = next;
                if (panic && !settings.PinRequired) updates["pinRequired"] = true;
                try
                {
                    if (updates.Count != 0) _settings.UpdateFromDict(updates, next, false);
                }
                catch (IOException) { if (!panic) throw; saved = false; }
                catch (UnauthorizedAccessException) { if (!panic) throw; saved = false; }
                if (panic)
                {
                    _pinRequired = true;
                    Interlocked.Increment(ref _panicEpoch);
                }
                ReplacePinLocked(next);
            }
            kicked = _server.DisconnectAllMobiles();
            return saved ? next : null;
        }

        private bool EnsureSixDigitPinForTunnel()
        {
            bool rotated = false;
            lock (_stateLock)
            {
                if (string.IsNullOrEmpty(_pin) || _pin.Length < 6 || string.IsNullOrEmpty(_viewerPin) || _viewerPin.Length < 6)
                {
                    string next;
                    do { next = GenerateCryptoPin(_pin); } while (next == _viewerPin);
                    ReplacePinLocked(next);
                    rotated = true;
                }
            }
            if (rotated)
            {
                _server.DisconnectAllMobiles();
                _audit.Add("info", "Tự động nâng PIN lên 6 số", "Bắt buộc khi mở Tunnel từ xa");
                BroadcastAudit();
            }
            return rotated;
        }

        private void SetPinPolicy(bool required, string fixedPin = null)
        {
            bool revoke;
            lock (_stateLock)
            {
                revoke = required && !_pinRequired;
                _pinRequired = required;
                if (!string.IsNullOrEmpty(fixedPin) && _pin != fixedPin)
                {
                    ReplacePinLocked(fixedPin);
                    revoke = true;
                }
                else if (revoke) ReplacePinLocked(_pin);
            }
            if (revoke) _server.DisconnectAllMobiles();
        }

        private bool IsCurrent(WsClient client)
        {
            if (client.IsClosed || !client.IsAuthenticated) return false;
            if (client.IsAdminLocal || client.AuthEpoch == Interlocked.Read(ref _authEpoch)) return true;
            client.IsAuthenticated = false;
            client.IsClosed = true;
            try { if (client.NetStream != null) client.NetStream.Close(); } catch { }
            return false;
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
                    string cand = (100000 + (int)(val % 900000)).ToString();
                    if (cand != avoidPin) return cand;
                }
            }
            return avoidPin == "808142" ? "739154" : "808142";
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

        private string GetClientAuditIp(HttpRequestData req)
        {
            if (req == null) return "unknown";
            string peer = (req.RemoteIp ?? "unknown").Replace("::ffff:", "");
            if (!req.IsLocal) return peer;
            string host, forwarded;
            Uri tunnel;
            System.Net.IPAddress address;
            if (_tunnel.Running && Uri.TryCreate(_tunnel.PublicUrl, UriKind.Absolute, out tunnel) &&
                req.Headers.TryGetValue("host", out host) && string.Equals(host, tunnel.Host, StringComparison.OrdinalIgnoreCase) &&
                req.Headers.TryGetValue("cf-connecting-ip", out forwarded) && System.Net.IPAddress.TryParse(forwarded, out address))
                return "tunnel_" + address;
            return IsTrueLocal(req) ? "local_" + peer : "proxy_" + peer;
        }

        private bool IsRateLimited(string clientIp, out int retryAfterSec)
        {
            retryAfterSec = 0;
            if (string.IsNullOrEmpty(clientIp)) return false;
            DateTime now = DateTime.UtcNow;
            lock (_authFailures)
            {
                if (_globalRemoteLockedUntilUtc > now)
                {
                    retryAfterSec = Math.Max(1, (int)Math.Ceiling((_globalRemoteLockedUntilUtc - now).TotalSeconds));
                    return true;
                }
                AuthFailBucket b;
                if (_authFailures.TryGetValue(clientIp, out b) && b.LockedUntilUtc > now)
                {
                    retryAfterSec = Math.Max(1, (int)Math.Ceiling((b.LockedUntilUtc - now).TotalSeconds));
                    return true;
                }
            }
            return false;
        }

        private int RecordAuthFailure(string clientIp)
        {
            if (string.IsNullOrEmpty(clientIp)) return 0;
            DateTime now = DateTime.UtcNow;
            int lockSec = 0;
            bool globalLocked = false;
            lock (_authFailures)
            {
                if (_authFailures.Count > 256)
                {
                    var staleKeys = new List<string>();
                    foreach (var kv in _authFailures)
                    {
                        if (kv.Value.LockedUntilUtc <= now && (now - kv.Value.WindowStartUtc).TotalMinutes > 30)
                            staleKeys.Add(kv.Key);
                    }
                    foreach (string k in staleKeys) _authFailures.Remove(k);
                }

                AuthFailBucket b;
                if (!_authFailures.TryGetValue(clientIp, out b))
                {
                    b = new AuthFailBucket { Count = 0, StrikeCount = 0, WindowStartUtc = now, LockedUntilUtc = DateTime.MinValue };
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
                    b.StrikeCount++;
                    lockSec = b.StrikeCount == 1 ? 60 : (b.StrikeCount == 2 ? 300 : 1800);
                    b.LockedUntilUtc = now.AddSeconds(lockSec);
                    b.Count = 0;
                }

                if ((now - _globalRemoteWindowStartUtc).TotalMinutes > 10)
                {
                    _globalRemoteWindowStartUtc = now;
                    _globalRemoteFails = 0;
                }
                _globalRemoteFails++;
                if (_globalRemoteFails >= 30)
                {
                    _globalRemoteLockedUntilUtc = now.AddSeconds(300);
                    _globalRemoteFails = 0;
                    globalLocked = true;
                }
            }
            if (lockSec > 0)
            {
                _audit.Add("alert", "Khóa IP tạm " + lockSec + "s (dò PIN)", clientIp);
                BroadcastAudit();
            }
            if (globalLocked)
            {
                _audit.Add("alert", "Tạm khóa xác thực từ xa 300s (quá nhiều lần sai)", clientIp);
                BroadcastAudit();
            }
            return lockSec > 0 ? lockSec : (globalLocked ? 300 : 0);
        }

        private void ClearAuthFailure(string clientIp)
        {
            if (string.IsNullOrEmpty(clientIp)) return;
            lock (_authFailures)
            {
                _authFailures.Remove(clientIp);
            }
        }

        private static string ExtractCookieValue(HttpRequestData req, string name)
        {
            if (req == null || req.Headers == null || string.IsNullOrEmpty(name)) return "";
            string cookie;
            if (!req.Headers.TryGetValue("cookie", out cookie) || string.IsNullOrEmpty(cookie)) return "";
            string prefix = name + "=";
            string[] parts = cookie.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string kv = parts[i].Trim();
                if (kv.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return kv.Substring(prefix.Length).Trim();
                }
            }
            return "";
        }

        private static string ExtractSessionCookie(HttpRequestData req)
        {
            return ExtractCookieValue(req, "nexlink_sess");
        }

        private bool HasValidSession(HttpRequestData req)
        {
            string tok = ExtractSessionCookie(req);
            if (string.IsNullOrEmpty(tok)) return false;
            lock (_stateLock)
            {
                SessionEntry entry;
                return TryGetValidSessionLocked(tok, out entry);
            }
        }

        private bool IsAdminLocal(HttpRequestData req)
        {
            if (!IsTrueLocal(req)) return false;
            string adminCookie = ExtractCookieValue(req, "nexlink_admin");
            return !string.IsNullOrEmpty(adminCookie) && FileTransferManager.FixedTimeEquals(adminCookie, _adminToken);
        }

        private bool IsAllowedHost(HttpRequestData req)
        {
            if (req == null || req.Headers == null) return false;
            string hostHeader;
            if (!req.Headers.TryGetValue("host", out hostHeader) || string.IsNullOrEmpty(hostHeader)) return false;
            Uri hostUri;
            if (!Uri.TryCreate("http://" + hostHeader.Trim(), UriKind.Absolute, out hostUri)) return false;
            if (hostUri.IsLoopback) return true;
            string h = hostUri.Host.Trim('[', ']');
            if (string.Equals(h, Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return true;
            Uri tunnelUri;
            if (_tunnel.Running && Uri.TryCreate(_tunnel.PublicUrl, UriKind.Absolute, out tunnelUri) &&
                string.Equals(h, tunnelUri.Host, StringComparison.OrdinalIgnoreCase)) return true;
            List<NetAddressOption> lans = NetworkHelper.GetLanAddresses();
            for (int i = 0; i < lans.Count; i++)
            {
                if (string.Equals(h, lans[i].Ip, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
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
            Uri hostUri;
            if (string.IsNullOrEmpty(host) ||
                !Uri.TryCreate("http://" + host.Trim(), UriKind.Absolute, out hostUri) ||
                !hostUri.IsLoopback)
            {
                return false;
            }
            return true;
        }

        private bool TryGetValidSessionLocked(string tok, out SessionEntry entry)
        {
            entry = null;
            if (string.IsNullOrEmpty(tok)) return false;
            DateTime now = DateTime.UtcNow;
            if (_sessions.TryGetValue(tok, out entry))
            {
                if (entry.ExpiresUtc <= now)
                {
                    _sessions.Remove(tok);
                    entry = null;
                    return false;
                }
                entry.LastSeenUtc = now;
                return true;
            }
            return false;
        }

        private bool IsViewerRequest(HttpRequestData req)
        {
            string mode;
            if (req.Query.TryGetValue("mode", out mode) && string.Equals(mode, "view", StringComparison.OrdinalIgnoreCase))
            {
                string qPin;
                lock (_stateLock)
                {
                    if (req.Query.TryGetValue("pin", out qPin) && FileTransferManager.FixedTimeEquals(qPin, _viewerPin))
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
                    SessionEntry entry;
                    if (TryGetValidSessionLocked(tok, out entry) && entry.ReadOnly) return true;
                }
            }
            return false;
        }

        public bool IsAuthorized(HttpRequestData req)
        {
            if (IsAdminLocal(req)) return true;
            if (IsViewerRequest(req)) return true;
            string tok = ExtractSessionCookie(req);
            lock (_stateLock)
            {
                SessionEntry entry;
                if (TryGetValidSessionLocked(tok, out entry))
                {
                    return true;
                }
                if (!_pinRequired && IsAllowedHost(req)) return true;
                string qPin;
                if (req.Query.TryGetValue("pin", out qPin) && FileTransferManager.FixedTimeEquals(qPin, _pin))
                {
                    return true;
                }
                string hPin;
                if (req.Headers.TryGetValue("x-nexlink-pin", out hPin) && FileTransferManager.FixedTimeEquals(hPin, _pin))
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

            if (path == "/api/health")
            {
                maxBodyBytes = 0;
                return true;
            }

            if (path == "/stream/phone.mjpeg" || path == "/stream/studio.mjpeg")
            {
                maxBodyBytes = 0;
                string sIp = GetClientAuditIp(req);
                int sWait;
                if (!IsAdminLocal(req) && !HasValidSession(req) && IsRateLimited(sIp, out sWait))
                {
                    rejectResponse = HttpResponseData.Text(429, "Too Many Requests", "text/plain");
                    return false;
                }
                if (!IsAuthorized(req))
                {
                    RecordAuthFailure(sIp);
                    _audit.Add("warn", "Truy cập stream bị từ chối (401)", path + " từ " + sIp);
                    BroadcastAudit();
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
                // Allow cookie-bearing requests to reach HandleHttp so pin="" reload can bypass lockout after parsing attempt.
                if (!IsAdminLocal(req) && !HasValidSession(req) && IsRateLimited(authIp, out ra))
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
                if (!IsAdminLocal(req) && !HasValidSession(req) && IsRateLimited(clientIp, out retryAfter))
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

                if (IsViewerRequest(req) && !IsAdminLocal(req) && path != "/api/info")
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
            if (path == "/api/health" && req.Method == "GET")
            {
                return HttpResponseData.Json(200, new Dictionary<string, object>
                {
                    { "ok", true },
                    { "app", "NexLink" },
                    { "machineName", Environment.MachineName }
                });
            }
            if (path == "/desktop")
            {
                string adminParam;
                if (req.Query.TryGetValue("admin", out adminParam) &&
                    IsTrueLocal(req) &&
                    FileTransferManager.FixedTimeEquals(adminParam, _adminToken))
                {
                    var redirect = new HttpResponseData
                    {
                        StatusCode = 302,
                        StatusText = "Found",
                        ContentType = "text/plain; charset=utf-8",
                        Body = new byte[0]
                    };
                    redirect.ExtraHeaders["Location"] = "/desktop";
                    redirect.ExtraHeaders["Set-Cookie"] = "nexlink_admin=" + _adminToken + "; HttpOnly; SameSite=Strict; Path=/";
                    return redirect;
                }
                return ServeWebFile("desktop.html");
            }
            if (path == "/mobile") return ServeWebFile("mobile.html");
            if (path == "/stage") return ServeWebFile("stage.html");
            if (path == "/manifest.json") return ServeWebFile("manifest.json");
            if (path.StartsWith("/desktop.") || path.StartsWith("/mobile.") || path.StartsWith("/stage.") || path.StartsWith("/shared/"))
            {
                return ServeWebFile(path.TrimStart('/'));
            }

            if (path == "/api/auth" && req.Method == "POST")
            {
                if (!HttpWebSocketServer.IsSameOriginRequest(req))
                {
                    return HttpResponseData.Json(403, new Dictionary<string, object> { { "ok", false }, { "error", "Cross-origin auth rejected" } });
                }

                string clientIp = GetClientAuditIp(req);
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string attempt = Protocol.GetString(body, "pin", "");
                string mode = Protocol.GetString(body, "mode", "");
                bool cookieOnly = string.IsNullOrEmpty(attempt) && HasValidSession(req);
                int retryAfter;
                if (!cookieOnly && IsRateLimited(clientIp, out retryAfter))
                {
                    return HttpResponseData.Json(429, new Dictionary<string, object>
                    {
                        { "ok", false },
                        { "locked", true },
                        { "retryAfterSec", retryAfter },
                        { "error", "Nhập sai quá nhiều lần. Thử lại sau " + retryAfter + " giây." }
                    });
                }
                bool ok = false;
                bool readOnly = false;
                string newToken = "";
                lock (_stateLock)
                {
                    bool requestView = string.Equals(mode, "view", StringComparison.OrdinalIgnoreCase);
                    if (string.IsNullOrEmpty(attempt))
                    {
                        SessionEntry existingSess;
                        string cookieTok = ExtractSessionCookie(req);
                        if (TryGetValidSessionLocked(cookieTok, out existingSess) && existingSess.ReadOnly == requestView)
                        {
                            ok = true;
                            readOnly = existingSess.ReadOnly;
                            newToken = cookieTok;
                        }
                        else if (_pinRequired || _tunnel.Running || requestView)
                        {
                            return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", false }, { "pinRequired", true } });
                        }
                    }
                    if (!ok)
                    {
                        if (requestView)
                        {
                            ok = readOnly = FileTransferManager.FixedTimeEquals(attempt, _viewerPin);
                        }
                        else if ((!_pinRequired && IsAdminLocal(req)) || (!_pinRequired && !_tunnel.Running && IsAllowedHost(req)) || FileTransferManager.FixedTimeEquals(attempt, _pin))
                        {
                            ok = true;
                        }
                    }
                    if (ok)
                    {
                        SessionEntry previousEntry;
                        newToken = ExtractSessionCookie(req);
                        if (!TryGetValidSessionLocked(newToken, out previousEntry) || previousEntry.ReadOnly != readOnly)
                        {
                            newToken = GenerateCryptoToken();
                            DateTime nowUtc = DateTime.UtcNow;
                            if (_sessions.Count >= 64)
                            {
                                var expired = new List<string>();
                                string oldestKey = null;
                                DateTime oldestSeen = DateTime.MaxValue;
                                foreach (var kv in _sessions)
                                {
                                    if (kv.Value.ExpiresUtc <= nowUtc) expired.Add(kv.Key);
                                    else if (kv.Value.LastSeenUtc < oldestSeen) { oldestSeen = kv.Value.LastSeenUtc; oldestKey = kv.Key; }
                                }
                                foreach (string k in expired) _sessions.Remove(k);
                                if (_sessions.Count >= 64 && oldestKey != null) _sessions.Remove(oldestKey);
                            }
                            _sessions[newToken] = new SessionEntry { ReadOnly = readOnly, LastSeenUtc = nowUtc, ExpiresUtc = nowUtc.Add(SessionTtl) };
                        }
                    }
                }
                if (ok)
                {
                    if (!cookieOnly && !readOnly) ClearAuthFailure(clientIp);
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
                    string xfProto;
                    bool isSecure = req.IsHttps ||
                        (req.Headers.TryGetValue("x-forwarded-proto", out xfProto) && string.Equals(xfProto, "https", StringComparison.OrdinalIgnoreCase)) ||
                        req.Headers.ContainsKey("cf-ray");
                    authResp.ExtraHeaders["Set-Cookie"] = "nexlink_sess=" + newToken + "; HttpOnly; SameSite=Strict; Path=/" + (isSecure ? "; Secure" : "");
                }
                return authResp;
            }

            if (path.StartsWith("/api/"))
            {
                // PreCheckHttp enforces same-origin, rate limit, PIN auth, and read-only viewer restrictions before reading request bodies.
                try { return HandleApiRoute(req, path, IsAdminLocal(req)); }
                catch (IOException) { return ApiError(500, "Không thể ghi dữ liệu. Kiểm tra thư mục và quyền ghi."); }
                catch (UnauthorizedAccessException) { return ApiError(500, "Không có quyền ghi dữ liệu."); }
                catch (ArgumentException) { return ApiError(400, "Dữ liệu yêu cầu không hợp lệ."); }
            }

            return HttpResponseData.Text(404, "Not Found", "text/plain");
        }

        // Default-deny policy: any /api/* route not explicitly listed here requires local admin (IsAdminLocal).
        private static readonly HashSet<string> RemoteControlRoutes = new HashSet<string>(StringComparer.Ordinal)
        {
            "GET /api/info",
            "POST /api/settings",
            "GET /api/files",
            "POST /api/files/upload",
            "POST /api/files/upload/init",
            "GET /api/files/upload/status",
            "POST /api/files/upload/chunk",
            "POST /api/files/upload/complete",
            "GET /api/files/download",
            "POST /api/snapshot",
            "GET /api/adb/status",
            "POST /api/studio/mode",
            "POST /api/replay/save",
            "GET /api/deck",
            "POST /api/ocr/scan",
            "POST /api/ai/screen-copilot",
            "POST /api/ai/voice-intent",
            "POST /api/power/config",
            "POST /api/power/timer",
            "POST /api/handoff/open-url",
            "POST /api/handoff/photo-ocr",
            "POST /api/display/mode",
            "GET /api/display/windows",
            "POST /api/display/pin-window",
            "POST /api/display/shuttle",
            "POST /api/display/rescue",
            "POST /api/display/profile"
        };

        private HttpResponseData HandleApiRoute(HttpRequestData req, string path, bool isLocal)
        {
            if (!isLocal && !RemoteControlRoutes.Contains(req.Method + " " + path))
            {
                return HttpResponseData.Json(403, new Dictionary<string, object> { { "error", "Admin permission required" } });
            }

            if (path == "/api/info" && req.Method == "GET")
            {
                return HttpResponseData.Json(200, !isLocal && IsViewerRequest(req) ? ViewerStatus() : BuildStatusSnapshot(isLocal));
            }

            if (path == "/api/settings" && req.Method == "POST")
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                if (isLocal)
                {
                    var updates = new Dictionary<string, object>();
                    foreach (string field in new[] { "quality", "maxWidth", "targetFps", "focusWindow", "pinRequired" })
                        if (body.ContainsKey(field)) updates[field] = body[field];
                    if (_tunnel.Running && updates.ContainsKey("pinRequired")) updates["pinRequired"] = true;
                    if (updates.Count > 0) _settings.UpdateFromDict(updates, _pin, false);
                }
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
                    SetPinPolicy(nextReq);
                }
                BroadcastStatus();
                return HttpResponseData.Json(200, BuildStatusSnapshot(isLocal));
            }

            if (path == "/api/pin/rotate" && req.Method == "POST" && isLocal)
            {
                string nextPin = RotatePin();
                string nextViewerPin = _viewerPin;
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

            if (path == "/api/files/unshare" && req.Method == "POST" && isLocal)
            {
                var body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string saved = _files.StopSharing(Protocol.GetString(body, "name", ""));
                if (saved == null) return ApiError(404, "Tệp không còn được chia sẻ.");
                BroadcastEvent("files_updated", new Dictionary<string, object>());
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true }, { "name", saved } });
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
                    _audit.Add("warn", "Lỗi lưu tệp tải lên", ex.GetType().Name);
                    return HttpResponseData.Json(500, new Dictionary<string, object> { { "ok", false }, { "error", "Không thể lưu tệp. Kiểm tra quyền ghi và dung lượng đĩa." } });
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

            if (path == "/api/files" && req.Method == "DELETE" && isLocal)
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
                if (!IsValidSnapshot(req.Body)) return ApiError(400, "Ảnh chụp bị trống hoặc không hợp lệ.");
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
                bool ok = _adb.StopScrcpy();
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", ok }, { "status", _adb.GetStatus() } });
            }

            if (path == "/api/adb/tcpip" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string serial = Protocol.GetString(body, "serial", "");
                bool ok;
                string msg = _adb.EnableWirelessAdb(serial, out ok);
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", ok }, { "message", msg }, { "status", _adb.GetStatus() } });
            }

            if (path == "/api/adb/open-driver-tools" && req.Method == "POST" && isLocal)
            {
                if (!AdbBridge.OpenUsbDriverTools()) return ApiError(500, "Không mở được công cụ driver USB.");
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
                bool enabled = Protocol.GetBool(body, "enabled", _autoPhotoClip);
                _settings.UpdateFromDict(new Dictionary<string, object> { { "autoPhotoClip", enabled } }, _pin, false);
                if (enabled != _autoPhotoClip) _lastAutoPhotoPath = "";
                _autoPhotoClip = enabled;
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
                try { Process.Start("explorer.exe", "ms-settings:display"); } catch { return ApiError(500, "Không mở được cài đặt màn hình."); }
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
                if (body.ContainsKey("enabled"))
                {
                    var saved = _settings.UpdateFromDict(new Dictionary<string, object> { { "replayEnabled", body["enabled"] } }, _pin, false);
                    _replay.SetEnabled(saved.ReplayEnabled);
                }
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
                bool ok = true;
                if (active)
                {
                    ok = _adb.StartWebMirror(serial, delegate(byte[] pkt) { PublishCameraFrame("adb", pkt); }, delegate { ClearCamera("adb"); });
                }
                else
                {
                    _adb.StopWebMirror();
                }
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", ok }, { "status", _adb.GetStatus() } });
            }

            if (path == "/api/adb/disconnect" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string serial = Protocol.GetString(body, "serial", "");
                bool ok;
                string msg = _adb.DisconnectDevice(serial, out ok);
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", ok }, { "message", msg }, { "status", _adb.GetStatus() } });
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
                if (bucket == "unshared")
                {
                    dir = _files.UnsharedDir;
                    Directory.CreateDirectory(dir);
                }
                try { Process.Start("explorer.exe", dir); } catch { return ApiError(500, "Không mở được thư mục."); }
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
                string pendingId = Protocol.GetString(body, "pendingId", "");
                string ownerKey = "http_" + DeriveUploadSenderIdentity(req);
                Dictionary<string, object> res = RunVoiceIntent(spoken, IsConfirmed(body), pendingId, ownerKey, null);
                return HttpResponseData.Json(200, res);
            }

            if (path == "/api/edge/config" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                bool enabled = Protocol.GetBool(body, "enabled", _edgeSwitch.Enabled);
                string edge = Protocol.GetString(body, "edge", _edgeSwitch.Edge);
                string serial = Protocol.GetString(body, "serial", null);
                AppSettingsData saved = _settings.UpdateFromDict(new Dictionary<string, object>
                {
                    { "edgeSwitchEnabled", enabled }, { "edgeSwitchSide", edge }
                }, _pin, false);
                _edgeSwitch.Configure(saved.EdgeSwitchEnabled, saved.EdgeSwitchSide, serial);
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
                bool awake = Protocol.GetBool(body, "keepAwake", _keepAwake);
                bool proximity = Protocol.GetBool(body, "proximityLock", _proximityLock);
                int delay = Math.Max(5, Math.Min(120, Protocol.GetInt(body, "delaySec", _proximityDelaySec)));
                if (isLocal)
                {
                    var updates = new Dictionary<string, object>();
                    if (body.ContainsKey("keepAwake")) updates["keepAwake"] = awake;
                    if (body.ContainsKey("proximityLock")) updates["proximityLock"] = proximity;
                    if (body.ContainsKey("delaySec")) updates["proximityDelaySec"] = delay;
                    if (updates.Count > 0) _settings.UpdateFromDict(updates, _pin, false);
                    if (body.ContainsKey("proximityLock"))
                    {
                        _proximityLock = proximity;
                        _proximityTriggered = false;
                    }
                    if (body.ContainsKey("delaySec")) _proximityDelaySec = delay;
                }
                if (body.ContainsKey("keepAwake")) _keepAwake = awake;
                BroadcastStatus();
                return HttpResponseData.Json(200, BuildStatusSnapshot(isLocal));
            }

            if (path == "/api/power/timer" && req.Method == "POST")
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                if (!ApplyPowerRequest(body)) return ApiError(400, "Lệnh nguồn hoặc số phút không hợp lệ, hoặc chưa xác nhận.");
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
                string preErr;
                if (!_tunnel.ValidateExecutable(out preErr))
                {
                    _audit.Add("warn", "Không mở được Tunnel Từ Xa", preErr);
                    BroadcastAudit();
                    return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", false }, { "error", preErr }, { "tunnel", BuildTunnelSnapshot() } });
                }
                SetPinPolicy(true);
                EnsureSixDigitPinForTunnel();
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
                if (!_tunnel.StopTunnel()) return ApiError(500, "Không thể dừng Cloudflare Tunnel.");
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
                int kicked;
                string nextPin = RotatePins(true, out kicked);
                string nextViewerPin = _viewerPin;
                _audit.Add("alert", "Khóa khẩn cấp (Panic)", "Đã ngắt " + kicked + " thiết bị & đổi PIN mới");
                BroadcastAudit();
                BroadcastStatus();
                if (nextPin == null)
                    return ApiError(500, "Đã ngắt phiên nhưng không lưu được PIN mới. Đổi lại PIN trước khi khởi động lại.");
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

        private static HttpResponseData ApiError(int status, string reason)
        {
            return HttpResponseData.Json(status, new Dictionary<string, object> { { "ok", false }, { "error", reason } });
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
            client.AuthEpoch = Interlocked.Read(ref _authEpoch);
            string clientIp = GetClientAuditIp(req);
            int retryAfter;
            if (!IsAdminLocal(req) && !HasValidSession(req) && IsRateLimited(clientIp, out retryAfter))
            {
                _server.SendText(client, Protocol.ToJson(new Dictionary<string, object>
                {
                    { "type", "auth_error" },
                    { "message", "Locked for " + retryAfter + "s due to too many failed PIN attempts" }
                }));
                client.IsClosed = true;
                return;
            }

            string mode;
            bool requestView = req.Query.TryGetValue("mode", out mode) && string.Equals(mode, "view", StringComparison.OrdinalIgnoreCase);
            bool viewer = IsViewerRequest(req);
            if ((requestView && !viewer) || !IsAuthorized(req))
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

            bool adminLocal = IsAdminLocal(req);
            client.IsReadOnly = viewer && (!adminLocal || client.Role == "mobile");
            client.IsAuthenticated = true;
            client.IsAdminLocal = adminLocal && !client.IsReadOnly && client.Role != "mobile";
            string origin, authority;
            Uri page;
            client.CanExitApp = client.IsAdminLocal && client.Role == "desktop" && !viewer && !requestView &&
                req.Headers.TryGetValue("origin", out origin) && Uri.TryCreate(origin, UriKind.Absolute, out page) &&
                page.IsLoopback && req.Headers.TryGetValue("host", out authority) &&
                string.Equals(page.Authority, authority, StringComparison.OrdinalIgnoreCase) &&
                ((page.Scheme == "http" && page.Port == HttpPort) ||
                 (page.Scheme == "https" && HttpsRunning && page.Port == HttpsPort));
            if (!IsCurrent(client)) return;
            string deviceKey;
            client.DeviceKey = req.Query.TryGetValue("deviceKey", out deviceKey) &&
                Regex.IsMatch(deviceKey, "^[a-fA-F0-9]{32}$") ? deviceKey : client.DeviceName;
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
                    tableProf = _extended.ApplyProfileOnConnect(client.DeviceKey);
                }
            }

            var welcome = new Dictionary<string, object>
            {
                { "type", "welcome" },
                { "clientId", client.Id },
                { "sessionCode", SessionCode(client) },
                { "canExitApp", client.CanExitApp && ExitRequested != null },
                { "readOnly", client.IsReadOnly },
                { "status", client.IsReadOnly ? ViewerStatus() : BuildStatusSnapshot(client.IsAdminLocal) }
            };
            if (!client.IsReadOnly && client.Role != "stage")
            {
                welcome["tableProfile"] = tableProf;
                welcome["clipboard"] = _lastClipboard;
                welcome["deckButtons"] = _deckProfiles.GetAll();
                welcome["activeWindow"] = _lastActiveWindow;
                welcome["androidBattery"] = _lastBattery;
                welcome["androidNotifications"] = _lastNotifications;
                if (client.IsAdminLocal) welcome["audit"] = _audit.GetAll();
            }
            if (IsCurrent(client)) _server.SendText(client, Protocol.ToJson(welcome));
            _streamer.InvalidateLastFrame();
        }

        private static bool IsValidSnapshot(byte[] data)
        {
            if (data == null || data.Length < 4 || data[0] != 0xff || data[1] != 0xd8) return false;
            try
            {
                using (var stream = new MemoryStream(data))
                using (var image = Image.FromStream(stream, false, true))
                    return image.Width > 0 && image.Height > 0;
            }
            catch (ArgumentException) { return false; }
            catch (OutOfMemoryException) { return false; }
        }

        private static bool IsConfirmed(Dictionary<string, object> body)
        {
            object value;
            return body.TryGetValue("confirmed", out value) && value is bool && (bool)value;
        }

        private bool ApplyPowerRequest(Dictionary<string, object> body)
        {
            if (Protocol.GetBool(body, "cancel", false))
            {
                _powerTimer.Cancel();
                _audit.Add("info", "Hủy hẹn giờ nguồn", "Đã hủy hẹn giờ");
            }
            else
            {
                string action = PowerTimerService.NormalizeAction(Protocol.GetString(body, "action", ""));
                object value;
                if (!body.TryGetValue("minutes", out value) || !(value is int)) return false;
                int minutes = (int)value;
                if ((minutes == 0 && !IsConfirmed(body)) || !_powerTimer.Schedule(action, minutes)) return false;
                _audit.Add("info", "Hẹn giờ nguồn PC", action + " (" + minutes + " phút)");
            }
            BroadcastAudit();
            return true;
        }

        private void CommandResult(WsClient client, Dictionary<string, object> msg, bool ok, string reason = null)
        {
            object requestId;
            msg.TryGetValue("requestId", out requestId);
            _server.SendText(client, Protocol.ToJson(new Dictionary<string, object>
            {
                { "type", "command_result" }, { "command", Protocol.GetString(msg, "type", "") },
                { "requestId", requestId }, { "ok", ok }, { "error", ok ? "" : reason ?? "Không thực hiện được lệnh." }
            }));
        }

        private void HandleWsText(WsClient client, string message)
        {
            if (!IsCurrent(client)) return;
            Dictionary<string, object> msg = Protocol.ParseJson(message);
            string type = Protocol.GetString(msg, "type", "");
            try { DispatchCommand(client, msg, type, message); }
            catch (IOException) { CommandResult(client, msg, false, "Không thể lưu thay đổi."); }
            catch (UnauthorizedAccessException) { CommandResult(client, msg, false, "Không có quyền ghi dữ liệu."); }
            catch (ArgumentException) { CommandResult(client, msg, false, "Dữ liệu lệnh không hợp lệ."); }
        }

        private void DispatchCommand(WsClient client, Dictionary<string, object> msg, string type, string message)
        {

            if (type == "ping")
            {
                HttpWebSocketServer.Enqueue(client, 1, Encoding.UTF8.GetBytes(Protocol.ToJson(new Dictionary<string, object>
                {
                    { "type", "pong" },
                    { "t", Protocol.GetDouble(msg, "t", 0) }
                })));
                long now = MonotonicMs();
                if (client.Role == "mobile" && now - client.LastNetworkReportMs >= 1000)
                {
                    int rtt = Protocol.GetInt(msg, "rttMs", -1);
                    int fps = Protocol.GetInt(msg, "displayFps", -1);
                    if (rtt >= 0 && rtt <= 60000 && fps >= 0 && fps <= 240)
                    {
                        client.LastNetworkReportMs = now;
                        _server.BroadcastAdminText(Protocol.ToJson(new {
                            type = "network", id = client.Id, rttMs = rtt, displayFps = fps
                        }));
                    }
                }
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
            if (type == "app_exit")
            {
                Action exit = ExitRequested;
                if (!client.CanExitApp || !IsConfirmed(msg) || exit == null)
                {
                    CommandResult(client, msg, false, "Hãy xác nhận thoát trên máy tính đang chạy NexLink.");
                    return;
                }
                if (Interlocked.Exchange(ref _exitPending, 1) == 0)
                {
                    _server.SendText(client, "{\"type\":\"app_exiting\"}");
                    exit();
                }
                return;
            }
            if (_streamer.PinWindowEnabled && (type.StartsWith("mouse_", StringComparison.Ordinal) ||
                type.StartsWith("key_", StringComparison.Ordinal) || type.StartsWith("gamepad_", StringComparison.Ordinal) ||
                type == "deck_exec" || type == "macro") &&
                _streamer.GetActiveCaptureBounds().IsEmpty)
            {
                InputInjector.ReleaseAllKeys(client.HeldKeys);
                InputInjector.ReleaseAllMouseButtons(client.HeldMouseButtons);
                CommandResult(client, msg, false, "Cửa sổ ghim không còn khả dụng.");
                return;
            }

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
                Rectangle bounds = _streamer.GetActiveCaptureBounds();
                if (bounds.IsEmpty) return;
                InputInjector.MoveMouseNormalized(x, y, bounds);
                return;
            }

            if (type == "mouse_delta")
            {
                int dx = Protocol.GetInt(msg, "dx", 0);
                int dy = Protocol.GetInt(msg, "dy", 0);
                InputInjector.MoveMouseRelative(dx, dy);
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
                CommandResult(client, msg, InputInjector.TypeUnicodeText(text));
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
                bool copied = ClipboardBridge.SetText(text);
                if (copied)
                {
                    _lastClipboard = text;
                    BroadcastEvent("clipboard_update", new Dictionary<string, object>
                    {
                        { "text", text },
                        { "from", client.DeviceName }
                    });
                }
                CommandResult(client, msg, copied);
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
                CommandResult(client, msg, DispatchAdbInput(msg));
                return;
            }

            if (type == "laser_move")
            {
                Rectangle bounds = _streamer.GetActiveCaptureBounds();
                if (bounds.IsEmpty)
                {
                    _laser.HideLaser(client.Id);
                    CommandResult(client, msg, false, "Cửa sổ ghim không còn khả dụng.");
                    return;
                }
                double lx = Protocol.GetDouble(msg, "x", 0.5);
                double ly = Protocol.GetDouble(msg, "y", 0.5);
                string color = Protocol.GetString(msg, "color", "red");
                _laser.ShowLaser(client.Id, lx, ly, bounds, color, Protocol.GetBool(msg, "hold", false));
                return;
            }

            if (type == "laser_hide")
            {
                _laser.HideLaser(client.Id);
                return;
            }

            if (type == "keep_awake")
            {
                _keepAwake = Protocol.GetBool(msg, "enabled", !_keepAwake);
                BroadcastStatus();
                CommandResult(client, msg, true);
                return;
            }

            if (type == "ocr_quick")
            {
                QueueResult(client, "ocr_result", delegate
                {
                    int w, h;
                    byte[] jpg = _streamer.CaptureJpegFrame(out w, out h);
                    string err;
                    string txt = OcrAiService.ExtractTextFromImageBytes(jpg, out err);
                    if (IsCurrent(client) && !string.IsNullOrEmpty(txt))
                    {
                        if (ClipboardBridge.SetText(txt))
                        {
                            _lastClipboard = txt;
                            BroadcastEvent("clipboard_update", new Dictionary<string, object> { { "text", txt }, { "from", "OCR" } });
                        }
                    }
                    return new Dictionary<string, object> { { "text", txt }, { "error", err ?? "" } };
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
                ushort vk;
                if (InputInjector.TryResolveKey(key, out vk) &&
                    (down ? client.HeldKeys.Add(vk) : client.HeldKeys.Remove(vk)))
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
                CommandResult(client, msg, TryOpenSafeUrl(Protocol.GetString(msg, "url", "")));
                return;
            }

            if (type == "power_timer")
            {
                CommandResult(client, msg, ApplyPowerRequest(msg));
                return;
            }

            if (type == "ai_copilot")
            {
                string question = Protocol.GetString(msg, "question", "");
                QueueResult(client, "ai_copilot_result", () => RunScreenCoPilot(question));
                return;
            }

            if (type == "voice_intent")
            {
                string spoken = Protocol.GetString(msg, "text", "");
                string pendingId = Protocol.GetString(msg, "pendingId", "");
                string ownerKey = "ws_" + client.Id;
                QueueResult(client, "voice_intent_result", () => RunVoiceIntent(spoken, IsConfirmed(msg), pendingId, ownerKey, client));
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
                CommandResult(client, msg, true);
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
                string dev = client.DeviceKey ?? client.DeviceName;
                string dMode = Protocol.GetString(msg, "displayMode", "");
                string ori = Protocol.GetString(msg, "orientation", "portrait");
                string side = Protocol.GetString(msg, "deskSide", "right");
                string preset = Protocol.GetString(msg, "readingPreset", "fit");
                double zoom = Protocol.GetDouble(msg, "zoomScale", 1.0);
                _extended.SaveDeviceProfile(dev, dMode, ori, side, preset, zoom);
                BroadcastStatus();
                CommandResult(client, msg, true);
                return;
            }
        }

        private void QueueResult(WsClient client, string type, Func<Dictionary<string, object>> work)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                if (!IsCurrent(client)) return;
                Dictionary<string, object> result;
                try { result = work(); }
                catch (Exception ex)
                {
                    _audit.Add("warn", type, ex.GetType().Name);
                    result = new Dictionary<string, object> { { "ok", false }, { "error", "Không xử lý được yêu cầu." } };
                }
                result["type"] = type;
                if (IsCurrent(client)) _server.SendText(client, Protocol.ToJson(result));
            });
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
            if (!IsCurrent(client) || client.IsReadOnly) return;
            PublishCameraFrame(client.Id, data);
        }

        private void PublishCameraFrame(string sourceId, byte[] data)
        {
            if (data == null || data.Length < 9) return;
            if (data[0] == Protocol.FRAME_PHONE_MIRROR)
            {
                byte[] jpg = new byte[data.Length - 9];
                Buffer.BlockCopy(data, 9, jpg, 0, jpg.Length);
                if (jpg.Length < 4 || jpg[0] != 0xFF || jpg[1] != 0xD8) return;
                lock (_camLock)
                {
                    DateTime now = DateTime.UtcNow;
                    bool currentIsAlive = !string.IsNullOrEmpty(_activeCamClientId) &&
                                          !string.Equals(_activeCamClientId, sourceId, StringComparison.Ordinal) &&
                                          _lastPhoneMirrorUtc != DateTime.MinValue &&
                                          (now - _lastPhoneMirrorUtc).TotalSeconds < 3.5;
                    if (currentIsAlive)
                    {
                        // Lock onto active camera source so two simultaneous phones don't interleave or corrupt MotionDetector
                        return;
                    }
                    if (!string.Equals(_activeCamClientId, sourceId, StringComparison.Ordinal))
                    {
                        _activeCamClientId = sourceId;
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

        private void ClearCamera(string sourceId)
        {
            lock (_camLock)
            {
                if (!string.Equals(_activeCamClientId, sourceId, StringComparison.Ordinal)) return;
                _activeCamClientId = "";
                _lastPhoneMirrorJpeg = null;
                _lastPhoneMirrorUtc = DateTime.MinValue;
                _motionDetector.Reset();
            }
            BroadcastEvent("phone_mirror_meta", new Dictionary<string, object>
            {
                { "active", false }, { "clientId", sourceId }
            });
        }

        private void HandleWsDisconnected(WsClient client)
        {
            ClearPendingAiForOwner("ws_" + client.Id);
            _laser.HideLaser(client.Id);
            try { InputInjector.ReleaseAllKeys(client.HeldKeys); } catch { }
            try { InputInjector.ReleaseAllMouseButtons(client.HeldMouseButtons); } catch { }
            if (string.Equals(client.Role, "mobile", StringComparison.OrdinalIgnoreCase))
            {
                ClearCamera(client.Id);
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
            bool streamIsLocal = IsAdminLocal(req);
            long startAuthEpoch = Interlocked.Read(ref _authEpoch);
            long startPanicEpoch = Interlocked.Read(ref _panicEpoch);
            while (_running)
            {
                if (Interlocked.Read(ref _panicEpoch) != startPanicEpoch) break;
                if (!streamIsLocal && Interlocked.Read(ref _authEpoch) != startAuthEpoch) break;
                if (req.PeerClosed()) break;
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
                _audit.Add("info", "Lưu Replay", savedName + " (" + count + " khung hình)");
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
            Stopwatch replayStatusWatch = Stopwatch.StartNew();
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

                    if (clients.Count > 0 && replayStatusWatch.ElapsedMilliseconds >= 1000)
                    {
                        replayStatusWatch.Restart();
                        BroadcastEvent("replay_status", _replay.GetStatus());
                    }
                    bool idle = !anyWatcher && !anyStage;
                    if (idle || _streamer.Paused)
                    {
                        lastCx = lastCy = -1;
                        if (_actualFps != 0 || _bytesPerSec != 0 || frameCount > 0)
                        {
                            _actualFps = 0;
                            _bytesPerSec = 0;
                            frameCount = 0;
                            byteSum = 0;
                            BroadcastTelemetry(false);
                        }
                        fpsWatch.Restart();
                    }
                    if (idle)
                    {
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
                        // Writes run on individual clients. Enqueue time does not reflect network congestion.
                        int writeMs = 0;
                        foreach (WsClient recipient in clients)
                            writeMs = Math.Max(writeMs, Interlocked.Exchange(ref recipient.ScreenWriteMs, 0));
                        if (anyWatcher) _server.BroadcastBinary("mobile", true, packet);
                        if (anyStage) _server.BroadcastBinary("stage", false, packet);
                        _streamer.ReportSendLatencyMs(writeMs, MonotonicMs());
                        frameCount++;
                        byteSum += packet.Length;
                    }

                    double cx, cy;
                    if (anyWatcher && _streamer.TryGetNormalizedCursor(out cx, out cy) &&
                        (cx != lastCx || cy != lastCy))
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
                        BroadcastTelemetry(_streamer.AdjustingQuality);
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
                            string activeSerial = st.GetSyncSerial();
                            string usbSerial = null;
                            for (int i = 0; i < st.Devices.Count; i++)
                            {
                                if (st.Devices[i].State == "device")
                                {
                                    if (usbSerial == null && st.Devices[i].Transport == "USB") usbSerial = st.Devices[i].Serial;
                                }
                            }
                            if (string.IsNullOrEmpty(usbSerial))
                            {
                                _lastUsbReversedSerial = "";
                            }
                            else if (!string.Equals(usbSerial, _lastUsbReversedSerial, StringComparison.Ordinal) ||
                                     _lastUsbHttpsPort != _server.HttpsPort)
                            {
                                bool revOk;
                                int httpsPort = _server.HttpsPort;
                                _adb.EnableUsbReverse(usbSerial, _server.HttpPort, httpsPort, out revOk);
                                if (revOk)
                                {
                                    _lastUsbReversedSerial = usbSerial;
                                    _lastUsbHttpsPort = httpsPort;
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
                                        if (_lastAutoPhotoSerial != activeSerial || string.IsNullOrEmpty(_lastAutoPhotoPath))
                                        {
                                            _lastAutoPhotoPath = newestImg;
                                            _lastAutoPhotoSerial = activeSerial;
                                        }
                                        else if (!string.Equals(newestImg, _lastAutoPhotoPath, StringComparison.Ordinal))
                                        {
                                            byte[] imgBytes = _adb.PullFileBytes(adbPath, activeSerial, newestImg);
                                            if (_running && _autoPhotoClip && imgBytes != null && imgBytes.Length > 32)
                                            {
                                                string photoName = "phone_" + Path.GetFileName(newestImg);
                                                string savedPhoto = _files.SaveFile("received", photoName, imgBytes);
                                                _lastAutoPhotoPath = newestImg;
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
                    // Reset idle timers only while enabled. HTTP and socket workers can exit or be reused.
                    if (_keepAwake && _running) SetThreadExecutionState(ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED);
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
            _server.BroadcastText("mobile", safeStatusJson, false);
            _server.BroadcastText("stage", safeStatusJson, false);
            string viewerJson = null;
            foreach (WsClient c in _server.GetClientsSnapshot())
            {
                if (!c.IsReadOnly || !IsCurrent(c)) continue;
                if (viewerJson == null) viewerJson = Protocol.ToJson(new Dictionary<string, object>
                {
                    { "type", "status" }, { "status", ViewerStatus() }
                });
                HttpWebSocketServer.Enqueue(c, 1, Encoding.UTF8.GetBytes(viewerJson));
            }
        }

        private void BroadcastTelemetry(bool adjusting)
        {
            _server.BroadcastText(null, Protocol.ToJson(new Dictionary<string, object>
            {
                { "type", "telemetry" },
                { "adjusting", adjusting },
                { "fps", _actualFps },
                { "bytesPerSec", _bytesPerSec },
                { "skippedFrames", _streamer.SkippedFrames }
            }));
        }

        private void BroadcastEvent(string type, Dictionary<string, object> data)
        {
            if (data == null) data = new Dictionary<string, object>();
            data["type"] = type;
            _server.BroadcastText(null, Protocol.ToJson(data), type == "studio_mode" || type == "phone_mirror_meta");
        }

        private Dictionary<string, object> ViewerStatus()
        {
            var status = BuildStatusSnapshot(false);
            var limited = new Dictionary<string, object>();
            foreach (string name in new[] { "stream", "monitors", "studioMode", "camOnline", "pinRequired", "version" })
                limited[name] = status[name];
            return limited;
        }

        private static string SessionCode(WsClient client)
        {
            string id = client.Id ?? "";
            return id.Substring(0, Math.Min(6, id.Length)).ToUpperInvariant();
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
                    { "sessionCode", SessionCode(c) },
                    { "readOnly", c.IsReadOnly },
                    { "framesSent", c.FramesSent }
                });
            }

            Dictionary<string, object> snap = new Dictionary<string, object>();
            snap["version"] = typeof(NexLinkHost).Assembly.GetName().Version.ToString();
            snap["machineName"] = Environment.MachineName;
            snap["httpPort"] = _server.HttpPort;
            snap["httpsPort"] = _server.HttpsPort;
            snap["httpsRunning"] = _server.HttpsRunning;
            snap["httpsCertFingerprint"] = _server.HttpsRunning ? _httpsCertFingerprint : "";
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
            snap["replay"] = _replay.GetStatus();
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
                var settings = _settings.GetSnapshot();
                snap["appSettings"] = settings;
                snap["privacyConfigured"] = settings.PrivacyConfigured;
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

            string fixedPin = s.KeepFixedPin ? s.FixedPin : null;
            if (_tunnel.Running && fixedPin != null && fixedPin.Length < 6)
            {
                fixedPin = null;
                _audit.Add("warn", "Bỏ qua PIN cố định < 6 số", "Đang mở Tunnel từ xa nên giữ PIN 6 số hiện tại");
                BroadcastAudit();
            }
            SetPinPolicy(_tunnel.Running || s.PinRequired, fixedPin);
            if (_tunnel.Running) EnsureSixDigitPinForTunnel();
            _keepAwake = s.KeepAwake;
            _proximityLock = s.ProximityLock;
            _proximityDelaySec = s.ProximityDelaySec;
            if (_autoPhotoClip != s.AutoPhotoClip) _lastAutoPhotoPath = "";
            _autoPhotoClip = s.AutoPhotoClip;
            _replay.SetMaxBytes(Math.Max(32, s.ReplayMaxMb) * 1024L * 1024L);
            _replay.SetEnabled(s.ReplayEnabled);
            _edgeSwitch.Configure(s.EdgeSwitchEnabled, s.EdgeSwitchSide, null);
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

        private static Dictionary<string, object> VoiceError(string message)
        {
            return new Dictionary<string, object> { { "ok", false }, { "summary", message } };
        }

        private Dictionary<string, object> RunVoiceIntent(string spoken, bool confirmed, string pendingId, string ownerKey, WsClient client)
        {
            try { return ProcessVoiceIntent(spoken, confirmed, pendingId, ownerKey, client); }
            catch (Exception ex)
            {
                _audit.Add("warn", "Không thể thực hiện lệnh thoại", ex.GetType().Name);
                return VoiceError("Không thể xử lý câu lệnh. Hãy thử lại.");
            }
        }

        private string StorePendingAi(string ownerKey, Dictionary<string, object> action)
        {
            DateTime now = DateTime.UtcNow;
            string id = Guid.NewGuid().ToString("N");
            lock (_pendingAiLock)
            {
                if (_pendingAi.Count >= 32)
                {
                    var expired = new List<string>();
                    string oldestKey = null;
                    DateTime oldestExp = DateTime.MaxValue;
                    foreach (var kv in _pendingAi)
                    {
                        if (kv.Value.ExpiresUtc <= now) expired.Add(kv.Key);
                        else if (kv.Value.ExpiresUtc < oldestExp) { oldestExp = kv.Value.ExpiresUtc; oldestKey = kv.Key; }
                    }
                    foreach (string k in expired) _pendingAi.Remove(k);
                    if (_pendingAi.Count >= 32 && oldestKey != null) _pendingAi.Remove(oldestKey);
                }
                _pendingAi[id] = new PendingAiAction
                {
                    Owner = ownerKey ?? "",
                    AuthEpoch = Interlocked.Read(ref _authEpoch),
                    ExpiresUtc = now.Add(PendingAiTtl),
                    Action = new Dictionary<string, object>(action)
                };
            }
            return id;
        }

        private Dictionary<string, object> TakePendingAi(string pendingId, string ownerKey)
        {
            if (string.IsNullOrEmpty(pendingId)) return null;
            DateTime now = DateTime.UtcNow;
            long currentEpoch = Interlocked.Read(ref _authEpoch);
            lock (_pendingAiLock)
            {
                PendingAiAction item;
                if (!_pendingAi.TryGetValue(pendingId, out item)) return null;
                _pendingAi.Remove(pendingId);
                if (item.ExpiresUtc <= now) return null;
                if (item.AuthEpoch != currentEpoch) return null;
                if (!string.Equals(item.Owner, ownerKey ?? "", StringComparison.Ordinal)) return null;
                return item.Action;
            }
        }

        private void ClearPendingAiForOwner(string ownerKey)
        {
            if (string.IsNullOrEmpty(ownerKey)) return;
            lock (_pendingAiLock)
            {
                var toRemove = new List<string>();
                foreach (var kv in _pendingAi)
                {
                    if (string.Equals(kv.Value.Owner, ownerKey, StringComparison.Ordinal)) toRemove.Add(kv.Key);
                }
                foreach (string k in toRemove) _pendingAi.Remove(k);
            }
        }

        private static readonly HashSet<string> AllowedAiKeyCombos = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "MEDIA_PLAY_PAUSE", "VOLUME_UP", "VOLUME_DOWN", "VOLUME_MUTE",
            "CTRL+C", "CTRL+V", "ALT+TAB", "WIN+D", "WIN+PRINTSCREEN", "ESC", "ENTER"
        };

        private Dictionary<string, object> ProcessVoiceIntent(string spoken, bool confirmed, string pendingId, string ownerKey, WsClient client)
        {
            if (confirmed && !string.IsNullOrEmpty(pendingId))
            {
                Dictionary<string, object> stored = TakePendingAi(pendingId, ownerKey);
                if (stored == null || (client != null && !IsCurrent(client)))
                    return VoiceError("Lệnh AI đã hết hạn hoặc không hợp lệ. Vui lòng nói lại.");
                return ExecuteValidatedAiAction(stored);
            }

            string raw = (spoken ?? "").Trim();
            if (string.IsNullOrEmpty(raw))
            {
                return new Dictionary<string, object> { { "ok", false }, { "summary", "Không nghe rõ câu lệnh." } };
            }

            string lower = raw.ToLowerInvariant();
            if (Regex.IsMatch(lower, @"^(?:đừng|không|chớ|khỏi|hủy|huỷ|ngừng|never|don't|do not)\b"))
                return VoiceError("Đã bỏ qua câu phủ định. Không thực hiện lệnh.");
            if (Regex.IsMatch(lower, @"\b(tắt màn hình|tắt máy|khóa máy|khoá máy|ngủ|sleep|shutdown|hẹn)\b"))
            {
                if (Regex.IsMatch(lower, @"\b(đừng|không|chớ|khỏi|hủy|huỷ|ngừng|never|don't|do not)\b"))
                    return VoiceError("Đã bỏ qua câu phủ định. Không thực hiện lệnh.");
                const string actionPattern = @"(?<action>tắt màn hình|khóa máy|khoá máy|ngủ|sleep|tắt máy)";
                const string minutesPattern = @"(?<mins>[0-9]+)\s*(?:phút|min)";
                Match cmd = Regex.Match(lower, @"^(?:ra lệnh\s+)?(?:hẹn\s+)?(?:" +
                    actionPattern + @"(?:\s+(?:sau\s+)?" + minutesPattern + @")?|" +
                    minutesPattern + @"\s+" + actionPattern + @")[.!?]?$");
                if (!cmd.Success || !confirmed) return VoiceError("Cần xác nhận lệnh nguồn rõ ràng.");
                int minutes = 0;
                if (cmd.Groups["mins"].Success &&
                    (!int.TryParse(cmd.Groups["mins"].Value, out minutes) || minutes < 1 || minutes > 720))
                    return VoiceError("Thời gian phải từ 1 đến 720 phút.");
                if (minutes == 0 && lower.Contains("hẹn")) return VoiceError("Thiếu số phút cần hẹn.");
                string label = cmd.Groups["action"].Value;
                string action = label == "tắt máy" ? "shutdown" : label == "tắt màn hình" ? "monitor_off" :
                    label.EndsWith("máy") ? "lock" : "sleep";
                if (!_powerTimer.Schedule(action, minutes)) return VoiceError("Không thực hiện được lệnh nguồn.");
                return new Dictionary<string, object>
                {
                    { "ok", true }, { "mode", "instant" },
                    { "summary", minutes > 0 ? "Đã hẹn " + label + " sau " + minutes + " phút" : "Đã gửi lệnh " + label }
                };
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

            if (confirmed)
            {
                return VoiceError("Thiếu mã xác nhận lệnh AI. Vui lòng nói lại.");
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
            if (act.Count == 0 || (client != null && !IsCurrent(client))) return VoiceError("Phản hồi AI không hợp lệ hoặc phiên đã kết thúc.");
            string summary = Protocol.GetString(act, "summary", "Thực thi lệnh AI");
            string openUrl = Protocol.GetString(act, "openUrl", "").Trim();
            string pwrAction = Protocol.GetString(act, "powerAction", "").Trim();
            string keyCombo = Protocol.GetString(act, "keyCombo", "").Trim();
            string typeText = Protocol.GetString(act, "typeText", "");

            // Power operations require a literal, confirmed request, never an AI inference.
            if (!string.IsNullOrEmpty(pwrAction)) return VoiceError("Hãy dùng nút nguồn để xác nhận thao tác.");
            if (!string.IsNullOrEmpty(keyCombo) && !AllowedAiKeyCombos.Contains(keyCombo))
                return VoiceError("Tổ hợp phím AI đề xuất không nằm trong danh sách an toàn.");
            if (typeText.Length > 500)
                return VoiceError("Nội dung AI muốn gõ quá dài (tối đa 500 ký tự).");

            var parts = new List<string>();
            if (!string.IsNullOrEmpty(openUrl)) parts.Add("Mở URL: " + openUrl);
            if (!string.IsNullOrEmpty(keyCombo)) parts.Add("Phím: " + keyCombo);
            if (!string.IsNullOrEmpty(typeText)) parts.Add("Gõ: " + typeText);
            if (parts.Count == 0) return VoiceError("AI không đề xuất thao tác hợp lệ.");

            string newPendingId = StorePendingAi(ownerKey, act);
            return new Dictionary<string, object>
            {
                { "ok", true },
                { "mode", "ai_preview" },
                { "needsConfirm", true },
                { "pendingId", newPendingId },
                { "spoken", raw },
                { "summary", summary + " (" + string.Join("; ", parts.ToArray()) + ")" }
            };
        }

        private Dictionary<string, object> ExecuteValidatedAiAction(Dictionary<string, object> act)
        {
            string summary = Protocol.GetString(act, "summary", "Đã thực thi lệnh AI");
            string openUrl = Protocol.GetString(act, "openUrl", "").Trim();
            string pwrAction = Protocol.GetString(act, "powerAction", "").Trim();
            string keyCombo = Protocol.GetString(act, "keyCombo", "").Trim();
            string typeText = Protocol.GetString(act, "typeText", "");

            if (!string.IsNullOrEmpty(pwrAction)) return VoiceError("Hãy dùng nút nguồn để xác nhận thao tác.");
            if (!string.IsNullOrEmpty(keyCombo) && !AllowedAiKeyCombos.Contains(keyCombo))
                return VoiceError("Tổ hợp phím AI đề xuất không nằm trong danh sách an toàn.");
            if (typeText.Length > 500)
                return VoiceError("Nội dung AI muốn gõ quá dài (tối đa 500 ký tự).");
            if (!string.IsNullOrEmpty(openUrl) && !TryOpenSafeUrl(openUrl)) return VoiceError("Không thể mở liên kết.");
            if (!string.IsNullOrEmpty(keyCombo) && !InputInjector.SendKeyCombo(keyCombo)) return VoiceError("Không gửi được phím.");
            if (!string.IsNullOrEmpty(typeText) && !InputInjector.TypeUnicodeText(typeText)) return VoiceError("Không nhập được nội dung.");

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "mode", "ai" },
                { "summary", summary }
            };
        }

        private string TryQuickVoiceActions(string spoken)
        {
            string lower = spoken.Trim().ToLowerInvariant();
            if (Regex.IsMatch(lower, @"^(?:ra lệnh\s+)?mở\s+youtube[.!?]?$"))
            {
                TryOpenSafeUrl("https://www.youtube.com");
                return "Mở YouTube";
            }
            if (Regex.IsMatch(lower, @"^(?:ra lệnh\s+)?mở\s+facebook[.!?]?$"))
            {
                TryOpenSafeUrl("https://www.facebook.com");
                return "Mở Facebook";
            }
            if (Regex.IsMatch(lower, @"^(?:ra lệnh\s+)?mở\s+google[.!?]?$"))
            {
                TryOpenSafeUrl("https://www.google.com");
                return "Mở Google";
            }
            if (Regex.IsMatch(lower, @"^(?:ra lệnh\s+)?tăng âm(?:\s+lượng)?[.!?]?$"))
            {
                InputInjector.SendKeyCombo("VOLUME_UP");
                return "Tăng âm lượng";
            }
            if (Regex.IsMatch(lower, @"^(?:ra lệnh\s+)?giảm âm(?:\s+lượng)?[.!?]?$"))
            {
                InputInjector.SendKeyCombo("VOLUME_DOWN");
                return "Giảm âm lượng";
            }
            if (Regex.IsMatch(lower, @"^(?:ra lệnh\s+)?(?:tạm dừng|dừng nhạc|phát nhạc)[.!?]?$"))
            {
                InputInjector.SendKeyCombo("MEDIA_PLAY_PAUSE");
                return "Play/Pause Media";
            }
            if (Regex.IsMatch(lower, @"^(?:ra lệnh\s+)?chụp màn hình[.!?]?$"))
            {
                if (!InputInjector.SendKeyCombo("WIN+PRINTSCREEN")) throw new InvalidOperationException("PrintScreen failed");
                return "Chụp màn hình PC";
            }
            return "";
        }

        public static string ExtractFirstJsonObject(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "{}";
            int s = raw.IndexOf('{');
            if (s < 0) return "{}";
            int depth = 0;
            bool quoted = false;
            for (int i = s; i < raw.Length; i++)
            {
                char ch = raw[i];
                if (quoted && ch == '\\') { i++; continue; }
                if (ch == '"') quoted = !quoted;
                if (quoted) continue;
                if (ch == '{') depth++;
                if (ch == '}' && --depth == 0) return raw.Substring(s, i - s + 1);
            }
            return "{}";
        }

        private HttpResponseData ServeWebFile(string relativePath)
        {
            string normalized = (relativePath ?? "").TrimStart('/');
            // A previous installation can leave incompatible scripts in bin/web.
            string resName = "web." + normalized.Replace('/', '.');
            var resp = new HttpResponseData { StatusCode = 200, StatusText = "OK", ContentType = GetMimeType(normalized) };
            using (Stream rs = Assembly.GetExecutingAssembly().GetManifestResourceStream(resName))
            {
                if (rs != null)
                {
                    using (MemoryStream ms = new MemoryStream())
                    {
                        rs.CopyTo(ms);
                        resp.Body = ms.ToArray();
                    }
                }
                else
                {
                    string full = Path.GetFullPath(Path.Combine(_webDir, normalized.Replace('/', Path.DirectorySeparatorChar)));
                    if (!full.StartsWith(_webDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
                        return HttpResponseData.Text(404, "Web asset not found: " + relativePath, "text/plain");
                    resp.Body = File.ReadAllBytes(full);
                }
            }
            resp.ExtraHeaders["Cache-Control"] = "no-cache";
            return resp;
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
