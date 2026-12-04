using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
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

        private readonly object _stateLock = new object();
        private string _pin;
        private string _viewerPin;
        private bool _pinRequired = true;
        private volatile bool _running = false;
        private string _lastClipboard = "";
        private double _actualFps = 0;
        private long _bytesPerSec = 0;
        private string _lastPhoneSnapshotName = "";
        private ActiveWindowSnapshot _lastActiveWindow = new ActiveWindowSnapshot { ProcessName = "", WindowTitle = "", Profile = "Default" };
        private AndroidBatteryInfo _lastBattery = new AndroidBatteryInfo { Level = -1 };
        private List<AndroidNotificationItem> _lastNotifications = new List<AndroidNotificationItem>();
        private byte[] _lastPhoneMirrorJpeg = null;
        private volatile bool _keepAwake = false;
        private volatile bool _proximityLock = false;
        private int _proximityDelaySec = 15;
        private bool _everHadMobile = false;
        private DateTime _allMobileLostUtc = DateTime.MinValue;
        private bool _proximityTriggered = false;

        public NexLinkHost(int port, string webDir, string dataDir, string initialPin)
        {
            _webDir = Path.GetFullPath(webDir);
            _dataDir = Path.GetFullPath(dataDir);
            Directory.CreateDirectory(_dataDir);

            _server = new HttpWebSocketServer(port);
            _streamer = new ScreenStreamer();
            _files = new FileTransferManager(_dataDir);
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

            if (!string.IsNullOrEmpty(initialPin))
            {
                _pin = initialPin;
            }
            else
            {
                _pin = new Random().Next(1000, 9999).ToString();
            }
            _viewerPin = GenerateViewerPin(_pin);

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
            try { _tunnel.Dispose(); } catch { }
            try { _powerTimer.Dispose(); } catch { }
            try { _edgeSwitch.Dispose(); } catch { }
            try { _laser.Dispose(); } catch { }
            try { _audio.Dispose(); } catch { }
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

        public string RotatePin()
        {
            lock (_stateLock)
            {
                _pin = new Random().Next(1000, 9999).ToString();
                return _pin;
            }
        }

        private static string GenerateViewerPin(string mainPin)
        {
            Random rnd = new Random(Environment.TickCount ^ 0x5A5A);
            for (int i = 0; i < 20; i++)
            {
                string cand = rnd.Next(1000, 9999).ToString();
                if (cand != mainPin) return cand;
            }
            return "8080";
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
            return false;
        }

        public bool IsAuthorized(HttpRequestData req)
        {
            if (IsTrueLocal(req)) return true;
            if (IsViewerRequest(req)) return true;
            lock (_stateLock)
            {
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

        private HttpResponseData HandleHttp(HttpRequestData req)
        {
            if (req.Method == "OPTIONS")
            {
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
            if (path == "/manifest.json") return ServeWebFile("manifest.json");
            if (path.StartsWith("/desktop.") || path.StartsWith("/mobile.") || path.StartsWith("/shared/"))
            {
                return ServeWebFile(path.TrimStart('/'));
            }

            // Auth check endpoint for mobile PIN screen
            if (path == "/api/auth" && req.Method == "POST")
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string attempt = Protocol.GetString(body, "pin", "");
                string mode = Protocol.GetString(body, "mode", "");
                bool ok = false;
                bool readOnly = false;
                lock (_stateLock)
                {
                    if (string.Equals(mode, "view", StringComparison.OrdinalIgnoreCase) && string.Equals(attempt, _viewerPin, StringComparison.Ordinal))
                    {
                        ok = true;
                        readOnly = true;
                    }
                    else if (!_pinRequired || string.Equals(attempt, _pin, StringComparison.Ordinal))
                    {
                        ok = true;
                    }
                }
                if (!ok)
                {
                    _audit.Add("warn", "Sai mã PIN", (req.RemoteIp ?? "").Replace("::ffff:", ""));
                    BroadcastAudit();
                }
                Dictionary<string, object> res = new Dictionary<string, object>();
                res["ok"] = ok;
                res["readOnly"] = readOnly;
                return HttpResponseData.Json(ok ? 200 : 401, res);
            }

            // All other /api/* routes require auth
            if (path.StartsWith("/api/"))
            {
                if (!IsAuthorized(req))
                {
                    _audit.Add("warn", "Truy cập bị từ chối (401)", path + " từ " + (req.RemoteIp ?? "").Replace("::ffff:", ""));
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
                if (isLocal && body.ContainsKey("pinRequired"))
                {
                    bool nextReq = Protocol.GetBool(body, "pinRequired", _pinRequired);
                    if (_tunnel.Running) nextReq = true; // Enforce PIN while public tunnel is open
                    lock (_stateLock) { _pinRequired = nextReq; }
                }
                BroadcastStatus();
                return HttpResponseData.Json(200, BuildStatusSnapshot(isLocal));
            }

            if (path == "/api/pin/rotate" && req.Method == "POST" && isLocal)
            {
                string nextPin = RotatePin();
                string nextViewerPin = RotateViewerPin();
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
                res["error"] = err ?? "";
                BroadcastStatus();
                return HttpResponseData.Json(ok ? 200 : 500, res);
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
                string saved = _files.SaveFile(bucket, fileName, req.Body);
                BroadcastEvent("files_updated", new Dictionary<string, object> { { "saved", saved }, { "bucket", bucket ?? "received" } });
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true }, { "name", saved } });
            }

            if (path == "/api/files/download" && req.Method == "GET")
            {
                string fileName = "";
                string bucket = "shared";
                req.Query.TryGetValue("name", out fileName);
                req.Query.TryGetValue("bucket", out bucket);
                string fullPath;
                if (!_files.TryResolveFilePath(bucket, fileName, out fullPath))
                {
                    return HttpResponseData.Text(404, "File not found", "text/plain");
                }
                HttpResponseData r = new HttpResponseData();
                r.StatusCode = 200;
                r.StatusText = "OK";
                r.ContentType = "application/octet-stream";
                r.Body = File.ReadAllBytes(fullPath);
                r.ExtraHeaders["Content-Disposition"] = "attachment; filename=\"" + Path.GetFileName(fullPath).Replace("\"", "") + "\"";
                return r;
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

            if (path == "/api/adb/tcpip" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string serial = Protocol.GetString(body, "serial", "");
                string msg = _adb.EnableWirelessAdb(serial);
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "message", msg }, { "status", _adb.GetStatus() } });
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

            if (path == "/api/edge/config" && req.Method == "POST" && isLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                bool enabled = Protocol.GetBool(body, "enabled", _edgeSwitch.Enabled);
                string edge = Protocol.GetString(body, "edge", _edgeSwitch.Edge);
                string serial = Protocol.GetString(body, "serial", "");
                _edgeSwitch.Configure(enabled, edge, serial);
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

            if (path == "/api/security/audit" && req.Method == "GET" && isLocal)
            {
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "entries", _audit.GetAll() } });
            }

            if (path == "/api/security/panic" && req.Method == "POST" && isLocal)
            {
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
            if (!IsAuthorized(req))
            {
                _audit.Add("warn", "WS sai PIN", (req.RemoteIp ?? "").Replace("::ffff:", ""));
                BroadcastAudit();
                _server.SendText(client, Protocol.ToJson(new Dictionary<string, object>
                {
                    { "type", "auth_error" },
                    { "message", "Invalid PIN" }
                }));
                client.IsClosed = true;
                return;
            }

            bool trueLocal = IsTrueLocal(req);
            client.IsReadOnly = IsViewerRequest(req) && !trueLocal;
            if (string.Equals(client.Role, "mobile", StringComparison.OrdinalIgnoreCase))
            {
                _audit.Add("info", client.IsReadOnly ? "Người xem (Chỉ xem)" : "Điện thoại kết nối",
                    client.DeviceName + " (" + (client.RemoteIp ?? "").Replace("::ffff:", "") + ")");
                BroadcastAudit();
            }

            _server.SendText(client, Protocol.ToJson(new Dictionary<string, object>
            {
                { "type", "welcome" },
                { "clientId", client.Id },
                { "readOnly", client.IsReadOnly },
                { "status", BuildStatusSnapshot(trueLocal) },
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
                InputInjector.MouseButton(btn, act);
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
                _server.BroadcastText("desktop", message);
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
            if (client.IsClosed || data == null || data.Length < 9) return;
            if (data[0] == Protocol.FRAME_PHONE_MIRROR)
            {
                byte[] jpg = new byte[data.Length - 9];
                Buffer.BlockCopy(data, 9, jpg, 0, jpg.Length);
                _lastPhoneMirrorJpeg = jpg;
                _server.BroadcastBinary("desktop", false, data);
            }
        }

        private void HandleWsDisconnected(WsClient client)
        {
            try { InputInjector.ReleaseAllKeys(client.HeldKeys); } catch { }
            if (string.Equals(client.Role, "mobile", StringComparison.OrdinalIgnoreCase))
            {
                BroadcastEvent("phone_mirror_meta", new Dictionary<string, object>
                {
                    { "active", false },
                    { "clientId", client.Id }
                });
            }
            BroadcastStatus();
        }

        private bool HandleHttpStream(HttpRequestData req, Stream stream)
        {
            if (req.Method != "GET" || req.Path != "/stream/phone.mjpeg") return false;
            if (!IsAuthorized(req))
            {
                byte[] unauth = Encoding.ASCII.GetBytes("HTTP/1.1 401 Unauthorized\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                stream.Write(unauth, 0, unauth.Length);
                return true;
            }

            byte[] hdr = Encoding.ASCII.GetBytes(
                "HTTP/1.1 200 OK\r\n" +
                "Content-Type: multipart/x-mixed-replace; boundary=nexlinkframe\r\n" +
                "Cache-Control: no-cache\r\n" +
                "Access-Control-Allow-Origin: *\r\n\r\n");
            stream.Write(hdr, 0, hdr.Length);
            stream.Flush();

            byte[] lastSent = null;
            int idleTick = 0;
            while (_running)
            {
                try
                {
                    byte[] cur = _lastPhoneMirrorJpeg;
                    if (cur != null && cur.Length > 0 && (!object.ReferenceEquals(cur, lastSent) || idleTick >= 15))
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
                    Thread.Sleep(45);
                }
                catch
                {
                    break;
                }
            }
            return true;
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
                case "lock":
                    try { Process.Start("rundll32.exe", "user32.dll,LockWorkStation"); } catch { }
                    break;
            }
        }

        private void StreamLoop()
        {
            Stopwatch fpsWatch = Stopwatch.StartNew();
            Stopwatch keyframeWatch = Stopwatch.StartNew();
            int frameCount = 0;
            long byteSum = 0;
            double lastCx = -1, lastCy = -1;

            while (_running)
            {
                try
                {
                    bool anyWatcher = false;
                    List<WsClient> clients = _server.GetClientsSnapshot();
                    for (int i = 0; i < clients.Count; i++)
                    {
                        if (!clients[i].IsClosed && clients[i].WantsStream)
                        {
                            anyWatcher = true;
                            break;
                        }
                    }

                    if (!anyWatcher || _streamer.Paused)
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
                        _server.BroadcastBinary("mobile", true, packet);
                        frameCount++;
                        byteSum += packet.Length;
                    }

                    double cx, cy;
                    if (_streamer.TryGetNormalizedCursor(out cx, out cy) &&
                        (Math.Abs(cx - lastCx) > 0.008 || Math.Abs(cy - lastCy) > 0.008))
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
                            for (int i = 0; i < st.Devices.Count; i++)
                            {
                                if (st.Devices[i].State == "device")
                                {
                                    activeSerial = st.Devices[i].Serial;
                                    break;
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

        private void BroadcastStatus()
        {
            _server.BroadcastText("desktop", Protocol.ToJson(new Dictionary<string, object>
            {
                { "type", "status" },
                { "status", BuildStatusSnapshot(true) }
            }));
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
            if (includePin)
            {
                snap["pin"] = _pin;
                snap["viewerPin"] = _viewerPin;
            }
            return snap;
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
