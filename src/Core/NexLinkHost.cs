using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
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
        private readonly string _webDir;
        private readonly string _dataDir;
        private readonly HttpWebSocketServer _server;
        private readonly ScreenStreamer _streamer;
        private readonly FileTransferManager _files;
        private readonly AdbBridge _adb;

        private readonly object _stateLock = new object();
        private string _pin;
        private bool _pinRequired = true;
        private volatile bool _running = false;
        private string _lastClipboard = "";
        private double _actualFps = 0;
        private long _bytesPerSec = 0;
        private string _lastPhoneSnapshotName = "";

        public NexLinkHost(int port, string webDir, string dataDir, string initialPin)
        {
            _webDir = Path.GetFullPath(webDir);
            _dataDir = Path.GetFullPath(dataDir);
            Directory.CreateDirectory(_dataDir);

            _server = new HttpWebSocketServer(port);
            _streamer = new ScreenStreamer();
            _files = new FileTransferManager(_dataDir);
            _adb = new AdbBridge(AppDomain.CurrentDomain.BaseDirectory);

            if (!string.IsNullOrEmpty(initialPin))
            {
                _pin = initialPin;
            }
            else
            {
                _pin = new Random().Next(1000, 9999).ToString();
            }

            _server.OnHttpRequest = HandleHttp;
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
        }

        public void Stop()
        {
            _running = false;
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

        public bool IsAuthorized(HttpRequestData req)
        {
            if (req.IsLocal) return true;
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
                bool ok;
                lock (_stateLock)
                {
                    ok = !_pinRequired || string.Equals(attempt, _pin, StringComparison.Ordinal);
                }
                Dictionary<string, object> res = new Dictionary<string, object>();
                res["ok"] = ok;
                return HttpResponseData.Json(ok ? 200 : 401, res);
            }

            // All other /api/* routes require auth
            if (path.StartsWith("/api/"))
            {
                if (!IsAuthorized(req))
                {
                    Dictionary<string, object> err = new Dictionary<string, object>();
                    err["error"] = "Invalid or missing PIN";
                    return HttpResponseData.Json(401, err);
                }
                return HandleApiRoute(req, path);
            }

            return HttpResponseData.Text(404, "Not Found", "text/plain");
        }

        private HttpResponseData HandleApiRoute(HttpRequestData req, string path)
        {
            if (path == "/api/info" && req.Method == "GET")
            {
                return HttpResponseData.Json(200, BuildStatusSnapshot(req.IsLocal));
            }

            if (path == "/api/settings" && req.Method == "POST")
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                if (body.ContainsKey("monitorIndex")) _streamer.MonitorIndex = Protocol.GetInt(body, "monitorIndex", _streamer.MonitorIndex);
                if (body.ContainsKey("quality")) _streamer.Quality = Protocol.GetInt(body, "quality", _streamer.Quality);
                if (body.ContainsKey("maxWidth")) _streamer.MaxWidth = Protocol.GetInt(body, "maxWidth", _streamer.MaxWidth);
                if (body.ContainsKey("targetFps")) _streamer.TargetFps = Protocol.GetInt(body, "targetFps", _streamer.TargetFps);
                if (body.ContainsKey("paused")) _streamer.Paused = Protocol.GetBool(body, "paused", _streamer.Paused);
                if (req.IsLocal && body.ContainsKey("pinRequired"))
                {
                    lock (_stateLock) { _pinRequired = Protocol.GetBool(body, "pinRequired", _pinRequired); }
                }
                BroadcastStatus();
                return HttpResponseData.Json(200, BuildStatusSnapshot(req.IsLocal));
            }

            if (path == "/api/pin/rotate" && req.Method == "POST" && req.IsLocal)
            {
                string nextPin = RotatePin();
                Dictionary<string, object> res = new Dictionary<string, object>();
                res["pin"] = nextPin;
                BroadcastStatus();
                return HttpResponseData.Json(200, res);
            }

            if (path == "/api/https/enable" && req.Method == "POST" && req.IsLocal)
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

            if (path == "/api/adb/launch" && req.Method == "POST" && req.IsLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string serial = Protocol.GetString(body, "serial", "");
                int maxSize = Protocol.GetInt(body, "maxSize", 1280);
                int maxFps = Protocol.GetInt(body, "maxFps", 60);
                bool turnOff = Protocol.GetBool(body, "turnScreenOff", false);
                bool ok = _adb.LaunchScrcpy(serial, maxSize, maxFps, turnOff);
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", ok }, { "status", _adb.GetStatus() } });
            }

            if (path == "/api/adb/tcpip" && req.Method == "POST" && req.IsLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string serial = Protocol.GetString(body, "serial", "");
                string msg = _adb.EnableWirelessAdb(serial);
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "message", msg }, { "status", _adb.GetStatus() } });
            }

            if (path == "/api/adb/connect" && req.Method == "POST" && req.IsLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string host = Protocol.GetString(body, "host", "");
                string msg = _adb.ConnectWirelessAdb(host);
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "message", msg }, { "status", _adb.GetStatus() } });
            }

            if (path == "/api/adb/pair" && req.Method == "POST" && req.IsLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                string host = Protocol.GetString(body, "host", "");
                string code = Protocol.GetString(body, "code", "");
                string msg = _adb.PairWirelessAdb(host, code);
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "message", msg }, { "status", _adb.GetStatus() } });
            }

            if (path == "/api/adb/install" && req.Method == "POST" && req.IsLocal)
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

            if (path == "/api/adb/web-stream" && req.Method == "POST" && req.IsLocal)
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

            if (path == "/api/adb/input" && req.Method == "POST" && req.IsLocal)
            {
                Dictionary<string, object> body = Protocol.ParseJson(Encoding.UTF8.GetString(req.Body));
                bool ok = DispatchAdbInput(body);
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", ok } });
            }

            if (path == "/api/open-folder" && req.Method == "POST" && req.IsLocal)
            {
                string bucket = "received";
                req.Query.TryGetValue("bucket", out bucket);
                string dir = string.Equals(bucket, "shared", StringComparison.OrdinalIgnoreCase) ? _files.SharedDir : _files.ReceivedDir;
                try { Process.Start("explorer.exe", dir); } catch { }
                return HttpResponseData.Json(200, new Dictionary<string, object> { { "ok", true } });
            }

            return HttpResponseData.Json(404, new Dictionary<string, object> { { "error", "Unknown API route" } });
        }

        private void HandleWsConnected(WsClient client, HttpRequestData req)
        {
            if (!IsAuthorized(req))
            {
                _server.SendText(client, Protocol.ToJson(new Dictionary<string, object>
                {
                    { "type", "auth_error" },
                    { "message", "Invalid PIN" }
                }));
                client.IsClosed = true;
                return;
            }

            _server.SendText(client, Protocol.ToJson(new Dictionary<string, object>
            {
                { "type", "welcome" },
                { "clientId", client.Id },
                { "status", BuildStatusSnapshot(req.IsLocal) },
                { "clipboard", _lastClipboard }
            }));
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

            if (type == "stream_pref")
            {
                if (msg.ContainsKey("wantsStream")) client.WantsStream = Protocol.GetBool(msg, "wantsStream", client.WantsStream);
                if (msg.ContainsKey("quality")) _streamer.Quality = Protocol.GetInt(msg, "quality", _streamer.Quality);
                if (msg.ContainsKey("maxWidth")) _streamer.MaxWidth = Protocol.GetInt(msg, "maxWidth", _streamer.MaxWidth);
                if (msg.ContainsKey("targetFps")) _streamer.TargetFps = Protocol.GetInt(msg, "targetFps", _streamer.TargetFps);
                if (msg.ContainsKey("monitorIndex")) _streamer.MonitorIndex = Protocol.GetInt(msg, "monitorIndex", _streamer.MonitorIndex);
                if (msg.ContainsKey("paused")) _streamer.Paused = Protocol.GetBool(msg, "paused", _streamer.Paused);
                BroadcastStatus();
                return;
            }

            if (type == "mouse_move")
            {
                double x = Protocol.GetDouble(msg, "x", 0.5);
                double y = Protocol.GetDouble(msg, "y", 0.5);
                InputInjector.MoveMouseNormalized(x, y, _streamer.GetActiveMonitorBounds());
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
                _server.BroadcastBinary("desktop", false, data);
            }
        }

        private void HandleWsDisconnected(WsClient client)
        {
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
            int frameCount = 0;
            long byteSum = 0;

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
                    int w, h;
                    byte[] jpeg = _streamer.CaptureJpegFrame(out w, out h);
                    uint ts = (uint)(Environment.TickCount & 0x7FFFFFFF);
                    byte[] packet = Protocol.PackMediaFrame(Protocol.FRAME_LAPTOP_SCREEN, w, h, ts, jpeg);

                    _server.BroadcastBinary("mobile", true, packet);

                    frameCount++;
                    byteSum += packet.Length;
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
                { "bytesPerSec", _bytesPerSec }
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
                { "actualFps", _actualFps },
                { "bytesPerSec", _bytesPerSec }
            };
            snap["clients"] = clientList;
            snap["pinRequired"] = _pinRequired;
            snap["lastSnapshot"] = _lastPhoneSnapshotName;
            if (includePin)
            {
                snap["pin"] = _pin;
            }
            return snap;
        }

        private HttpResponseData ServeWebFile(string relativePath)
        {
            string clean = (relativePath ?? "").Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            string full = Path.GetFullPath(Path.Combine(_webDir, clean));
            if (!full.StartsWith(_webDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
            {
                return HttpResponseData.Text(404, "Web asset not found: " + relativePath, "text/plain");
            }
            HttpResponseData resp = new HttpResponseData();
            resp.StatusCode = 200;
            resp.StatusText = "OK";
            resp.ContentType = GetMimeType(full);
            resp.Body = File.ReadAllBytes(full);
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
