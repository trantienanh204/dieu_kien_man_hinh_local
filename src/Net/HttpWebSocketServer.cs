using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;

namespace NexLink.Net
{
    public class WsClient
    {
        public string Id { get; set; }
        public string Role { get; set; }
        public string DeviceName { get; set; }
        public string RemoteIp { get; set; }
        public DateTime ConnectedAtUtc { get; set; }
        public bool WantsStream { get; set; }
        public bool WantsAudio { get; set; }
        public bool IsReadOnly { get; set; }
        public bool IsAuthenticated { get; set; }
        public bool IsAdminLocal { get; set; }
        internal bool CanExitApp { get; set; }
        private volatile bool _closed;
        public bool IsClosed { get { return _closed; } set { _closed = value; } }
        internal long AuthEpoch { get; set; }
        internal string DeviceKey { get; set; }
        internal readonly Queue<KeyValuePair<byte, byte[]>> Pending = new Queue<KeyValuePair<byte, byte[]>>();
        internal bool Sending;
        internal int PendingBytes;
        internal int ScreenWriteMs;
        internal long LastNetworkReportMs;
        public long BytesSent { get; set; }
        public long FramesSent { get; set; }
        public HashSet<ushort> HeldKeys { get; set; }
        public HashSet<string> HeldMouseButtons { get; set; }
        internal Stream NetStream { get; set; }
        internal object WriteLock { get; set; }
    }

    public class HttpRequestData
    {
        public string Method { get; set; }
        public string RawUrl { get; set; }
        public string Path { get; set; }
        public Dictionary<string, string> Query { get; set; }
        public Dictionary<string, string> Headers { get; set; }
        public byte[] Body { get; set; }
        public string RemoteIp { get; set; }
        public bool IsLocal { get; set; }
        public bool IsHttps { get; set; }
        internal Socket Connection { get; set; }
        public bool PeerClosed()
        {
            try { return Connection != null && Connection.Poll(0, SelectMode.SelectRead) && Connection.Available == 0; }
            catch (SocketException) { return true; }
            catch (ObjectDisposedException) { return true; }
        }
    }

    public class HttpResponseData
    {
        public int StatusCode { get; set; }
        public string StatusText { get; set; }
        public string ContentType { get; set; }
        public byte[] Body { get; set; }
        public Dictionary<string, string> ExtraHeaders { get; set; }

        public HttpResponseData()
        {
            StatusCode = 200;
            StatusText = "OK";
            ContentType = "text/plain; charset=utf-8";
            Body = new byte[0];
            ExtraHeaders = new Dictionary<string, string>();
        }

        public static HttpResponseData Json(int code, object obj)
        {
            HttpResponseData r = new HttpResponseData();
            r.StatusCode = code;
            r.StatusText = code == 200 ? "OK" : (code == 400 ? "Bad Request" : (code == 401 ? "Unauthorized" : (code == 403 ? "Forbidden" : (code == 413 ? "Payload Too Large" : (code == 429 ? "Too Many Requests" : (code == 501 ? "Not Implemented" : (code == 503 ? "Service Unavailable" : (code == 404 ? "Not Found" : "Error"))))))));
            r.ContentType = "application/json; charset=utf-8";
            r.Body = Encoding.UTF8.GetBytes(Protocol.ToJson(obj));
            return r;
        }

        public static HttpResponseData Text(int code, string text, string contentType)
        {
            HttpResponseData r = new HttpResponseData();
            r.StatusCode = code;
            r.StatusText = code == 200 ? "OK" : "Error";
            r.ContentType = contentType ?? "text/plain; charset=utf-8";
            r.Body = Encoding.UTF8.GetBytes(text ?? "");
            return r;
        }
    }

    public delegate bool HttpPreCheckHandler(HttpRequestData headerOnlyReq, out int maxBodyBytes, out HttpResponseData rejectResponse);
    public delegate HttpResponseData HttpRouteHandler(HttpRequestData req);
    public delegate bool HttpStreamHandler(HttpRequestData req, Stream stream);
    public delegate void WsConnectedHandler(WsClient client, HttpRequestData req);
    public delegate void WsTextMessageHandler(WsClient client, string message);
    public delegate void WsBinaryMessageHandler(WsClient client, byte[] data);
    public delegate void WsDisconnectedHandler(WsClient client);

    public class HttpWebSocketServer
    {
        private const uint HANDLE_FLAG_INHERIT = 0x00000001;
        private const int MAX_CONCURRENT_HTTP = 64;
        private const int MAX_CONCURRENT_WS = 32;
        private const int MAX_CONCURRENT_CONNECTIONS = 128;
        private const int MAX_CONCURRENT_PER_IP = 32;
        private const int HEADER_STEP_READ_TIMEOUT_MS = 4000;
        private const int HEADER_TOTAL_TIMEOUT_MS = 10000;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetHandleInformation(IntPtr hObject, uint dwMask, uint dwFlags);

        private int _httpPort;
        private int _httpsPort;
        private TcpListener _httpListener;
        private volatile TcpListener _httpsListener;
        private X509Certificate2 _tlsCert;
        private volatile bool _running;
        private int _activeConnections = 0;
        private int _activeHttpWorkers = 0;
        private readonly object _ipCountLock = new object();
        private readonly Dictionary<string, int> _connectionsPerIp = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly object _clientsLock = new object();
        private readonly List<WsClient> _clients = new List<WsClient>();

        public HttpPreCheckHandler OnHttpPreCheck { get; set; }
        public HttpRouteHandler OnHttpRequest { get; set; }
        public HttpStreamHandler OnHttpStream { get; set; }
        public WsConnectedHandler OnWsConnected { get; set; }
        public Action<WsClient> OnWsRegistered { get; set; }
        public WsTextMessageHandler OnWsText { get; set; }
        public WsBinaryMessageHandler OnWsBinary { get; set; }
        public WsDisconnectedHandler OnWsDisconnected { get; set; }

        public int HttpPort { get { return _httpPort; } }
        public int HttpsPort { get { return _httpsPort; } }
        public bool HttpsRunning { get { return _httpsListener != null && _running; } }

        public HttpWebSocketServer(int httpPort)
        {
            _httpPort = httpPort;
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            _httpListener = TcpListener.Create(_httpPort);
            try { SetHandleInformation(_httpListener.Server.Handle, HANDLE_FLAG_INHERIT, 0); } catch { }
            _httpListener.Start();

            Thread acceptThread = new Thread(delegate() { AcceptLoop(_httpListener, false); });
            acceptThread.IsBackground = true;
            acceptThread.Start();
        }

        public bool StartHttps(int httpsPort, X509Certificate2 cert, out string error)
        {
            error = null;
            if (cert == null)
            {
                error = "Certificate is null.";
                return false;
            }
            if (_httpsListener != null)
            {
                return true;
            }
            int[] candidates = new int[] { httpsPort, httpsPort + 2, httpsPort + 4, httpsPort + 6, 0 };
            for (int i = 0; i < candidates.Length; i++)
            {
                try
                {
                    int tryPort = candidates[i];
                    TcpListener listener = TcpListener.Create(tryPort);
                    try { SetHandleInformation(listener.Server.Handle, HANDLE_FLAG_INHERIT, 0); } catch { }
                    listener.Start();
                    _httpsPort = ((IPEndPoint)listener.LocalEndpoint).Port;
                    _tlsCert = cert;
                    _httpsListener = listener;

                    Thread tlsThread = new Thread(delegate() { AcceptLoop(listener, true); });
                    tlsThread.IsBackground = true;
                    tlsThread.Start();
                    return true;
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }
            }
            _httpsListener = null;
            return false;
        }

        public void StopHttps()
        {
            TcpListener listener = _httpsListener;
            _httpsListener = null;
            _httpsPort = 0;
            try
            {
                if (listener != null) listener.Stop();
            }
            catch { }
        }

        public static bool IsPortAvailable(int port)
        {
            try
            {
                TcpListener probe = TcpListener.Create(port);
                probe.Start();
                probe.Stop();
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static int FindAvailablePortPair(int preferredPort)
        {
            if (IsPortAvailable(preferredPort) && IsPortAvailable(preferredPort + 1))
            {
                return preferredPort;
            }
            for (int p = preferredPort + 2; p <= preferredPort + 40; p += 2)
            {
                if (IsPortAvailable(p) && IsPortAvailable(p + 1))
                {
                    return p;
                }
            }
            TcpListener ephem = TcpListener.Create(0);
            ephem.Start();
            int free = ((IPEndPoint)ephem.LocalEndpoint).Port;
            ephem.Stop();
            return free;
        }

        public void Stop()
        {
            _running = false;
            try { if (_httpListener != null) _httpListener.Stop(); } catch { }
            StopHttps();
            lock (_clientsLock)
            {
                for (int i = 0; i < _clients.Count; i++)
                {
                    _clients[i].IsClosed = true;
                    try { _clients[i].NetStream.Close(); } catch { }
                }
                _clients.Clear();
            }
        }

        public List<WsClient> GetClientsSnapshot()
        {
            lock (_clientsLock)
            {
                return new List<WsClient>(_clients);
            }
        }

        public bool DisconnectClient(string clientId)
        {
            WsClient target = null;
            lock (_clientsLock)
            {
                for (int i = 0; i < _clients.Count; i++)
                {
                    if (string.Equals(_clients[i].Id, clientId, StringComparison.Ordinal))
                    {
                        target = _clients[i];
                        break;
                    }
                }
            }
            if (target == null) return false;
            try { SendText(target, "{\"type\":\"kicked\",\"reason\":\"Ngắt kết nối từ Laptop\"}"); } catch { }
            target.IsClosed = true;
            try { if (target.NetStream != null) target.NetStream.Close(); } catch { }
            return true;
        }

        public int DisconnectAllMobiles()
        {
            List<WsClient> targets = GetClientsSnapshot();
            int count = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                WsClient c = targets[i];
                if (!c.IsClosed && !c.IsAdminLocal)
                {
                    c.IsAuthenticated = false;
                    // Never wait behind a stalled media write while revoking a session.
                    if (Monitor.TryEnter(c.WriteLock))
                    {
                        try { SendText(c, "{\"type\":\"kicked\",\"reason\":\"PIN đã thay đổi\"}"); }
                        finally { Monitor.Exit(c.WriteLock); }
                    }
                    CloseClient(c);
                    count++;
                }
            }
            return count;
        }

        private static void CloseClient(WsClient client)
        {
            client.IsClosed = true;
            try { if (client.NetStream != null) client.NetStream.Close(); } catch { }
        }

        internal static void Enqueue(WsClient client, byte opcode, byte[] payload)
        {
            lock (client.Pending)
            {
                if (client.IsClosed || !client.IsAuthenticated) return;
                // A full image supersedes earlier unsent screen updates, unlike a dependent tile.
                if (opcode == 2 && payload.Length > 0 && payload[0] == Protocol.FRAME_LAPTOP_SCREEN)
                {
                    for (int n = client.Pending.Count; n > 0; n--)
                    {
                        var previous = client.Pending.Dequeue();
                        byte[] data = previous.Value;
                        if (previous.Key == 2 && data.Length > 0 &&
                            (data[0] == Protocol.FRAME_LAPTOP_SCREEN || data[0] == Protocol.FRAME_LAPTOP_TILE))
                            client.PendingBytes -= data.Length;
                        else client.Pending.Enqueue(previous);
                    }
                }
                if (client.Pending.Count >= 64 || client.PendingBytes + payload.Length > 16 * 1024 * 1024)
                {
                    client.IsClosed = true;
                    ThreadPool.QueueUserWorkItem(delegate { CloseClient(client); });
                    return;
                }
                client.Pending.Enqueue(new KeyValuePair<byte, byte[]>(opcode, payload));
                client.PendingBytes += payload.Length;
                if (client.Sending) return;
                client.Sending = true;
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                while (true)
                {
                    KeyValuePair<byte, byte[]> item;
                    lock (client.Pending)
                    {
                        if (client.IsClosed || !client.IsAuthenticated || client.Pending.Count == 0)
                        {
                            client.Pending.Clear();
                            client.PendingBytes = 0;
                            client.Sending = false;
                            return;
                        }
                        item = client.Pending.Dequeue();
                        client.PendingBytes -= item.Value.Length;
                    }
                    int started = Environment.TickCount;
                    if (SendWsFrame(client, item.Key, item.Value) && item.Key == 2 &&
                        item.Value.Length > 0 && item.Value[0] != Protocol.FRAME_LAPTOP_AUDIO)
                    {
                        client.FramesSent++;
                        client.BytesSent += item.Value.Length;
                        if (item.Value[0] == Protocol.FRAME_LAPTOP_SCREEN || item.Value[0] == Protocol.FRAME_LAPTOP_TILE)
                            Interlocked.Exchange(ref client.ScreenWriteMs, unchecked(Environment.TickCount - started));
                    }
                }
            });
        }

        public void BroadcastText(string roleFilter, string jsonText, bool includeViewers = true)
        {
            byte[] payload = Encoding.UTF8.GetBytes(jsonText ?? "");
            List<WsClient> targets = GetClientsSnapshot();
            for (int i = 0; i < targets.Count; i++)
            {
                WsClient c = targets[i];
                if (c.IsClosed || !c.IsAuthenticated || (!includeViewers && c.IsReadOnly)) continue;
                if (!string.IsNullOrEmpty(roleFilter) && !string.Equals(c.Role, roleFilter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                Enqueue(c, 0x01, payload);
            }
        }

        public void BroadcastAdminText(string jsonText)
        {
            byte[] payload = Encoding.UTF8.GetBytes(jsonText ?? "");
            List<WsClient> targets = GetClientsSnapshot();
            for (int i = 0; i < targets.Count; i++)
            {
                WsClient c = targets[i];
                if (c.IsClosed || !c.IsAuthenticated || !c.IsAdminLocal) continue;
                if (!string.Equals(c.Role, "desktop", StringComparison.OrdinalIgnoreCase)) continue;
                Enqueue(c, 0x01, payload);
            }
        }

        public void BroadcastBinary(string roleFilter, bool requireWantsStream, byte[] data)
        {
            if (data == null) return;
            List<WsClient> targets = GetClientsSnapshot();
            for (int i = 0; i < targets.Count; i++)
            {
                WsClient c = targets[i];
                if (c.IsClosed || !c.IsAuthenticated) continue;
                if (!string.IsNullOrEmpty(roleFilter) && !string.Equals(c.Role, roleFilter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (requireWantsStream && !c.WantsStream) continue;
                Enqueue(c, 0x02, data);
            }
        }

        public void BroadcastAudioBinary(byte[] data)
        {
            if (data == null) return;
            List<WsClient> targets = GetClientsSnapshot();
            for (int i = 0; i < targets.Count; i++)
            {
                WsClient c = targets[i];
                if (c.IsClosed || !c.IsAuthenticated || !c.WantsAudio) continue;
                if (!string.Equals(c.Role, "mobile", StringComparison.OrdinalIgnoreCase)) continue;
                Enqueue(c, 0x02, data);
            }
        }

        public bool SendText(WsClient client, string text)
        {
            if (client == null || client.IsClosed) return false;
            return SendWsFrame(client, 0x01, Encoding.UTF8.GetBytes(text ?? ""));
        }

        public bool SendBinary(WsClient client, byte[] data)
        {
            if (client == null || client.IsClosed || data == null) return false;
            return SendWsFrame(client, 0x02, data);
        }

        private void AcceptLoop(TcpListener listener, bool useTls)
        {
            while (_running && listener != null && (!useTls || listener == _httpsListener))
            {
                try
                {
                    TcpClient tcp = listener.AcceptTcpClient();
                    try { SetHandleInformation(tcp.Client.Handle, HANDLE_FLAG_INHERIT, 0); } catch { }
                    int conns = Interlocked.Increment(ref _activeConnections);
                    if (conns > MAX_CONCURRENT_CONNECTIONS)
                    {
                        Interlocked.Decrement(ref _activeConnections);
                        try { tcp.Close(); } catch { }
                        continue;
                    }
                    string acceptedIp = "unknown";
                    try
                    {
                        IPEndPoint aep = tcp.Client.RemoteEndPoint as IPEndPoint;
                        if (aep != null) acceptedIp = aep.Address.ToString().Replace("::ffff:", "");
                    }
                    catch { }
                    bool isLoopbackPeer = acceptedIp == "127.0.0.1" || acceptedIp == "::1";
                    if (!isLoopbackPeer)
                    {
                        bool ipLimited = false;
                        lock (_ipCountLock)
                        {
                            int cur;
                            _connectionsPerIp.TryGetValue(acceptedIp, out cur);
                            if (cur >= MAX_CONCURRENT_PER_IP) ipLimited = true;
                            else _connectionsPerIp[acceptedIp] = cur + 1;
                        }
                        if (ipLimited)
                        {
                            Interlocked.Decrement(ref _activeConnections);
                            try { tcp.Close(); } catch { }
                            continue;
                        }
                    }
                    tcp.NoDelay = true;
                    tcp.ReceiveTimeout = HEADER_STEP_READ_TIMEOUT_MS;
                    tcp.SendTimeout = 15000;
                    try
                    {
                        string ipToken = isLoopbackPeer ? null : acceptedIp;
                        Thread clientThread = new Thread(delegate() { HandleConnection(tcp, useTls, ipToken); });
                        clientThread.IsBackground = true;
                        clientThread.Start();
                    }
                    catch
                    {
                        if (!isLoopbackPeer) DecrementIpCount(acceptedIp);
                        Interlocked.Decrement(ref _activeConnections);
                        try { tcp.Close(); } catch { }
                    }
                }
                catch
                {
                    if (!_running || (useTls && listener != _httpsListener)) break;
                    Thread.Sleep(25);
                }
            }
        }

        private void DecrementIpCount(string ip)
        {
            if (string.IsNullOrEmpty(ip)) return;
            lock (_ipCountLock)
            {
                int cur;
                if (_connectionsPerIp.TryGetValue(ip, out cur))
                {
                    if (cur <= 1) _connectionsPerIp.Remove(ip);
                    else _connectionsPerIp[ip] = cur - 1;
                }
            }
        }

        private void HandleConnection(TcpClient tcp, bool useTls, string trackedIp)
        {
            Stream stream = null;
            string remoteIp = "unknown";
            try
            {
                IPEndPoint ep = tcp.Client.RemoteEndPoint as IPEndPoint;
                if (ep != null) remoteIp = ep.Address.ToString();

                Stopwatch headerTimer = Stopwatch.StartNew();
                NetworkStream netStream = tcp.GetStream();
                netStream.ReadTimeout = HEADER_STEP_READ_TIMEOUT_MS;
                if (useTls && _tlsCert != null)
                {
                    SslStream ssl = new SslStream(netStream, false);
                    ssl.ReadTimeout = HEADER_STEP_READ_TIMEOUT_MS;
                    ssl.AuthenticateAsServer(_tlsCert, false, SslProtocols.Tls12, false);
                    stream = ssl;
                }
                else
                {
                    stream = netStream;
                }

                HttpRequestData req = ReadHttpHeaders(ref stream, remoteIp, useTls, headerTimer, HEADER_TOTAL_TIMEOUT_MS);
                if (req == null)
                {
                    tcp.Close();
                    return;
                }
                req.Connection = tcp.Client;
                try
                {
                    tcp.ReceiveTimeout = 60000;
                    stream.ReadTimeout = 60000;
                }
                catch { }

                string upgrade;
                if (req.Headers.TryGetValue("upgrade", out upgrade) &&
                    string.Equals(upgrade, "websocket", StringComparison.OrdinalIgnoreCase))
                {
                    HandleWebSocket(tcp, stream, req);
                    return;
                }

                int activeHttp = Interlocked.Increment(ref _activeHttpWorkers);
                try
                {
                    if (activeHttp > MAX_CONCURRENT_HTTP)
                    {
                        RejectAndCloseCleanly(tcp, stream, HttpResponseData.Json(503, new Dictionary<string, object> { { "ok", false }, { "error", "Server busy — too many concurrent requests" } }));
                        return;
                    }

                    int maxBodyBytes = 1024 * 1024;
                    if (OnHttpPreCheck != null)
                    {
                        HttpResponseData rejectResp;
                        if (!OnHttpPreCheck(req, out maxBodyBytes, out rejectResp))
                        {
                            RejectAndCloseCleanly(tcp, stream, rejectResp ?? HttpResponseData.Json(403, new Dictionary<string, object> { { "ok", false }, { "error", "Forbidden" } }));
                            return;
                        }
                    }

                    string teStr;
                    if (req.Headers.TryGetValue("transfer-encoding", out teStr) &&
                        !string.IsNullOrEmpty(teStr) &&
                        !string.Equals(teStr.Trim(), "identity", StringComparison.OrdinalIgnoreCase))
                    {
                        RejectAndCloseCleanly(tcp, stream, HttpResponseData.Json(501, new Dictionary<string, object>
                        {
                            { "ok", false },
                            { "error", "Transfer-Encoding not supported" }
                        }));
                        return;
                    }

                    long contentLen = 0;
                    string clStr;
                    if (req.Headers.TryGetValue("content-length", out clStr))
                    {
                        if (!long.TryParse(clStr, out contentLen) || contentLen < 0)
                        {
                            RejectAndCloseCleanly(tcp, stream, HttpResponseData.Json(400, new Dictionary<string, object> { { "ok", false }, { "error", "Invalid Content-Length" } }));
                            return;
                        }
                    }

                    if (contentLen > maxBodyBytes)
                    {
                        RejectAndCloseCleanly(tcp, stream, HttpResponseData.Json(413, new Dictionary<string, object>
                        {
                            { "ok", false },
                            { "error", "Payload exceeds limit (" + maxBodyBytes + " bytes)" }
                        }));
                        return;
                    }

                    if (contentLen > 0)
                    {
                        byte[] exactBody = ReadExact(stream, (int)contentLen);
                        if (exactBody == null)
                        {
                            RejectAndCloseCleanly(tcp, stream, HttpResponseData.Json(400, new Dictionary<string, object>
                            {
                                { "ok", false },
                                { "error", "Incomplete request body" }
                            }));
                            return;
                        }
                        req.Body = exactBody;
                    }
                    else
                    {
                        req.Body = new byte[0];
                    }

                    if (OnHttpStream != null && OnHttpStream(req, stream))
                    {
                        tcp.Close();
                        return;
                    }

                    HttpResponseData resp = OnHttpRequest != null
                        ? OnHttpRequest(req)
                        : HttpResponseData.Text(404, "Not Found", "text/plain");
                    WriteHttpResponse(stream, resp);
                    stream.Flush();
                    tcp.Close();
                }
                finally
                {
                    Interlocked.Decrement(ref _activeHttpWorkers);
                }
            }
            catch
            {
                try { if (stream != null) stream.Close(); } catch { }
                try { tcp.Close(); } catch { }
            }
            finally
            {
                DecrementIpCount(trackedIp);
                Interlocked.Decrement(ref _activeConnections);
            }
        }

        private void HandleWebSocket(TcpClient tcp, Stream stream, HttpRequestData req)
        {
            int wsCount;
            lock (_clientsLock) { wsCount = _clients.Count; }
            if (wsCount >= MAX_CONCURRENT_WS)
            {
                RejectAndCloseCleanly(tcp, stream, HttpResponseData.Json(503, new Dictionary<string, object> { { "ok", false }, { "error", "Too many WebSocket connections" } }));
                return;
            }
            if (!IsSameOriginRequest(req))
            {
                WriteHttpResponse(stream, HttpResponseData.Text(403, "Cross-origin WebSocket rejected", "text/plain"));
                tcp.Close();
                return;
            }

            string wsKey;
            if (!req.Headers.TryGetValue("sec-websocket-key", out wsKey) || string.IsNullOrEmpty(wsKey))
            {
                WriteHttpResponse(stream, HttpResponseData.Text(400, "Missing Sec-WebSocket-Key", "text/plain"));
                tcp.Close();
                return;
            }

            string acceptKey = ComputeWebSocketAcceptKey(wsKey.Trim());
            string handshake =
                "HTTP/1.1 101 Switching Protocols\r\n" +
                "Upgrade: websocket\r\n" +
                "Connection: Upgrade\r\n" +
                "Sec-WebSocket-Accept: " + acceptKey + "\r\n\r\n";
            byte[] handshakeBytes = Encoding.ASCII.GetBytes(handshake);
            stream.Write(handshakeBytes, 0, handshakeBytes.Length);
            stream.Flush();

            tcp.ReceiveTimeout = 0; // Persistent WS connection

            string role = "mobile";
            string qRole;
            if (req.Query.TryGetValue("role", out qRole) && !string.IsNullOrEmpty(qRole))
            {
                role = qRole;
            }

            string device = "Device";
            string qDevice;
            if (req.Query.TryGetValue("device", out qDevice) && !string.IsNullOrEmpty(qDevice))
            {
                device = qDevice;
            }

            WsClient client = new WsClient
            {
                Id = Guid.NewGuid().ToString("N").Substring(0, 8),
                Role = role,
                DeviceName = device,
                RemoteIp = req.RemoteIp,
                ConnectedAtUtc = DateTime.UtcNow,
                WantsStream = string.Equals(role, "mobile", StringComparison.OrdinalIgnoreCase),
                IsAuthenticated = false,
                IsAdminLocal = false,
                IsClosed = false,
                HeldKeys = new HashSet<ushort>(),
                HeldMouseButtons = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                NetStream = stream,
                WriteLock = new object()
            };

            if (OnWsConnected != null)
            {
                OnWsConnected(client, req);
            }

            if (client.IsClosed || !client.IsAuthenticated)
            {
                client.IsClosed = true;
                try { stream.Close(); } catch { }
                try { tcp.Close(); } catch { }
                return;
            }

            lock (_clientsLock)
            {
                _clients.Add(client);
            }

            try
            {
                if (OnWsRegistered != null) OnWsRegistered(client);
                ReadWebSocketLoop(client, stream);
            }
            finally
            {
                client.IsClosed = true;
                lock (_clientsLock)
                {
                    _clients.Remove(client);
                }
                if (OnWsDisconnected != null)
                {
                    OnWsDisconnected(client);
                }
                try { stream.Close(); } catch { }
                try { tcp.Close(); } catch { }
            }
        }

        private void ReadWebSocketLoop(WsClient client, Stream stream)
        {
            MemoryStream fragmented = null;
            int fragmentedOpcode = 0;

            while (_running && !client.IsClosed)
            {
                int b0 = stream.ReadByte();
                if (b0 < 0) break;
                int b1 = stream.ReadByte();
                if (b1 < 0) break;

                bool fin = (b0 & 0x80) != 0;
                int opcode = b0 & 0x0F;
                bool masked = (b1 & 0x80) != 0;
                long payloadLen = b1 & 0x7F;

                if (payloadLen == 126)
                {
                    byte[] lenBytes = ReadExact(stream, 2);
                    if (lenBytes == null) break;
                    payloadLen = (lenBytes[0] << 8) | lenBytes[1];
                }
                else if (payloadLen == 127)
                {
                    byte[] lenBytes = ReadExact(stream, 8);
                    if (lenBytes == null) break;
                    payloadLen = 0;
                    for (int i = 0; i < 8; i++)
                    {
                        payloadLen = (payloadLen << 8) | lenBytes[i];
                    }
                }

                long maxWsPayload = client.IsReadOnly ? 64L * 1024 : 32L * 1024 * 1024;
                if (payloadLen < 0 || payloadLen > maxWsPayload)
                {
                    break;
                }

                byte[] maskKey = null;
                if (masked)
                {
                    maskKey = ReadExact(stream, 4);
                    if (maskKey == null) break;
                }

                byte[] payload = ReadExact(stream, (int)payloadLen);
                if (payload == null) break;

                if (masked && maskKey != null)
                {
                    for (int i = 0; i < payload.Length; i++)
                    {
                        payload[i] = (byte)(payload[i] ^ maskKey[i % 4]);
                    }
                }

                if (opcode == 0x08) // Close
                {
                    SendWsFrame(client, 0x08, new byte[0]);
                    break;
                }
                if (opcode == 0x09) // Ping
                {
                    SendWsFrame(client, 0x0A, payload);
                    continue;
                }
                if (opcode == 0x0A) // Pong
                {
                    continue;
                }

                if (opcode == 0x00) // Continuation
                {
                    if (fragmented != null)
                    {
                        if (fragmented.Length + payload.Length > maxWsPayload)
                        {
                            fragmented.Dispose();
                            fragmented = null;
                            break;
                        }
                        fragmented.Write(payload, 0, payload.Length);
                        if (fin)
                        {
                            byte[] full = fragmented.ToArray();
                            fragmented.Dispose();
                            fragmented = null;
                            DispatchWsMessage(client, fragmentedOpcode, full);
                        }
                    }
                    continue;
                }

                if (!fin)
                {
                    if (fragmented != null)
                    {
                        fragmented.Dispose();
                        fragmented = null;
                    }
                    if (payload.Length > maxWsPayload)
                    {
                        break;
                    }
                    fragmentedOpcode = opcode;
                    fragmented = new MemoryStream();
                    fragmented.Write(payload, 0, payload.Length);
                    continue;
                }

                DispatchWsMessage(client, opcode, payload);
            }

            if (fragmented != null)
            {
                fragmented.Dispose();
            }
        }

        private void DispatchWsMessage(WsClient client, int opcode, byte[] payload)
        {
            if (opcode == 0x01)
            {
                string msg = Encoding.UTF8.GetString(payload);
                if (OnWsText != null)
                {
                    OnWsText(client, msg);
                }
            }
            else if (opcode == 0x02)
            {
                if (OnWsBinary != null)
                {
                    OnWsBinary(client, payload);
                }
            }
        }

        private static bool SendWsFrame(WsClient client, byte opcode, byte[] payload)
        {
            if (client == null || client.IsClosed || client.NetStream == null) return false;
            try
            {
                int len = payload != null ? payload.Length : 0;
                int headerLen = len < 126 ? 2 : (len <= 65535 ? 4 : 10);
                byte[] frame = new byte[headerLen + len];
                frame[0] = (byte)(0x80 | (opcode & 0x0F));

                if (len < 126)
                {
                    frame[1] = (byte)len;
                }
                else if (len <= 65535)
                {
                    frame[1] = 126;
                    frame[2] = (byte)((len >> 8) & 0xFF);
                    frame[3] = (byte)(len & 0xFF);
                }
                else
                {
                    frame[1] = 127;
                    long l64 = len;
                    for (int i = 0; i < 8; i++)
                    {
                        frame[9 - i] = (byte)(l64 & 0xFF);
                        l64 >>= 8;
                    }
                }

                if (len > 0)
                {
                    Buffer.BlockCopy(payload, 0, frame, headerLen, len);
                }

                lock (client.WriteLock)
                {
                    if (client.IsClosed) return false;
                    client.NetStream.Write(frame, 0, frame.Length);
                    client.NetStream.Flush();
                }
                return true;
            }
            catch
            {
                CloseClient(client);
                return false;
            }
        }

        public static string ComputeWebSocketAcceptKey(string secWebSocketKey)
        {
            string combined = secWebSocketKey + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
            using (SHA1 sha1 = SHA1.Create())
            {
                byte[] hash = sha1.ComputeHash(Encoding.ASCII.GetBytes(combined));
                return Convert.ToBase64String(hash);
            }
        }

        private sealed class PrefixedStream : Stream
        {
            private readonly Stream _inner;
            private readonly byte[] _prefix;
            private int _pos;

            public PrefixedStream(Stream inner, byte[] prefix, int offset, int count)
            {
                _inner = inner;
                _prefix = new byte[count];
                Buffer.BlockCopy(prefix, offset, _prefix, 0, count);
            }

            public override bool CanRead { get { return _inner.CanRead; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return _inner.CanWrite; } }
            public override bool CanTimeout { get { return _inner.CanTimeout; } }
            public override int ReadTimeout { get { return _inner.ReadTimeout; } set { _inner.ReadTimeout = value; } }
            public override int WriteTimeout { get { return _inner.WriteTimeout; } set { _inner.WriteTimeout = value; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { _inner.Flush(); }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { _inner.Write(buffer, offset, count); }

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (_pos < _prefix.Length)
                {
                    int take = Math.Min(count, _prefix.Length - _pos);
                    Buffer.BlockCopy(_prefix, _pos, buffer, offset, take);
                    _pos += take;
                    return take;
                }
                return _inner.Read(buffer, offset, count);
            }

            public override void Close()
            {
                _inner.Close();
                base.Close();
            }
        }

        private static HttpRequestData ReadHttpHeaders(ref Stream stream, string remoteIp, bool isHttps, Stopwatch headerTimer, int maxTotalMs)
        {
            MemoryStream headerBuf = new MemoryStream();
            byte[] chunk = new byte[4096];
            int match = 0;
            int headerEndInChunk = -1;
            int chunkRead = 0;
            while (headerBuf.Length < 65536)
            {
                int remaining = maxTotalMs - (int)headerTimer.ElapsedMilliseconds;
                if (remaining <= 0) return null;
                if (remaining < HEADER_STEP_READ_TIMEOUT_MS)
                {
                    try { stream.ReadTimeout = Math.Max(50, remaining); } catch { }
                }
                int maxRead = (int)Math.Min(chunk.Length, 65536 - headerBuf.Length);
                int r = stream.Read(chunk, 0, maxRead);
                if (r <= 0) return null;
                if (headerTimer.ElapsedMilliseconds > maxTotalMs) return null;
                chunkRead = r;
                for (int i = 0; i < r; i++)
                {
                    byte b = chunk[i];
                    if ((match == 0 && b == '\r') ||
                        (match == 1 && b == '\n') ||
                        (match == 2 && b == '\r') ||
                        (match == 3 && b == '\n'))
                    {
                        match++;
                        if (match == 4)
                        {
                            headerEndInChunk = i + 1;
                            break;
                        }
                    }
                    else
                    {
                        match = (b == '\r') ? 1 : 0;
                    }
                }
                if (headerEndInChunk >= 0)
                {
                    headerBuf.Write(chunk, 0, headerEndInChunk);
                    int leftover = chunkRead - headerEndInChunk;
                    if (leftover > 0)
                    {
                        stream = new PrefixedStream(stream, chunk, headerEndInChunk, leftover);
                    }
                    break;
                }
                headerBuf.Write(chunk, 0, r);
            }
            if (match != 4) return null;

            string headerText = Encoding.ASCII.GetString(headerBuf.ToArray());
            string[] lines = headerText.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0 || string.IsNullOrEmpty(lines[0])) return null;

            string[] reqLine = lines[0].Split(' ');
            if (reqLine.Length < 2) return null;

            HttpRequestData req = new HttpRequestData();
            req.Method = reqLine[0].ToUpperInvariant();
            req.RawUrl = reqLine[1];
            req.RemoteIp = remoteIp;
            req.IsLocal = remoteIp == "127.0.0.1" || remoteIp == "::1" || remoteIp == "::ffff:127.0.0.1";
            req.IsHttps = isHttps;
            req.Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            req.Query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            int qIdx = req.RawUrl.IndexOf('?');
            if (qIdx >= 0)
            {
                req.Path = req.RawUrl.Substring(0, qIdx);
                string qs = req.RawUrl.Substring(qIdx + 1);
                ParseQueryString(qs, req.Query);
            }
            else
            {
                req.Path = req.RawUrl;
            }

            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (string.IsNullOrEmpty(line)) continue;
                int colon = line.IndexOf(':');
                if (colon > 0)
                {
                    string k = line.Substring(0, colon).Trim().ToLowerInvariant();
                    string v = line.Substring(colon + 1).Trim();
                    req.Headers[k] = v;
                }
            }

            req.Body = new byte[0];
            return req;
        }

        private static string SafeUnescape(string value)
        {
            try { return Uri.UnescapeDataString(value); }
            catch (UriFormatException) { return value; }
        }

        private static void ParseQueryString(string qs, Dictionary<string, string> target)
        {
            if (string.IsNullOrEmpty(qs)) return;
            string[] pairs = qs.Split('&');
            for (int i = 0; i < pairs.Length; i++)
            {
                if (string.IsNullOrEmpty(pairs[i])) continue;
                int eq = pairs[i].IndexOf('=');
                if (eq >= 0)
                {
                    string k = SafeUnescape(pairs[i].Substring(0, eq).Replace('+', ' '));
                    string v = SafeUnescape(pairs[i].Substring(eq + 1).Replace('+', ' '));
                    target[k] = v;
                }
                else
                {
                    target[SafeUnescape(pairs[i].Replace('+', ' '))] = "";
                }
            }
        }

        private static byte[] ReadExact(Stream stream, int count)
        {
            if (count <= 0) return new byte[0];
            byte[] buf = new byte[count];
            int offset = 0;
            while (offset < count)
            {
                int r = stream.Read(buf, offset, count - offset);
                if (r <= 0) return null;
                offset += r;
            }
            return buf;
        }

        public static bool IsSameOriginRequest(HttpRequestData req)
        {
            if (req == null || req.Headers == null) return true;
            string sfs;
            if (req.Headers.TryGetValue("sec-fetch-site", out sfs) &&
                string.Equals(sfs, "cross-site", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string origin;
            if (!req.Headers.TryGetValue("origin", out origin) || string.IsNullOrEmpty(origin))
            {
                return true;
            }
            if (string.Equals(origin, "null", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            Uri oriUri;
            if (!Uri.TryCreate(origin, UriKind.Absolute, out oriUri))
            {
                return false;
            }

            string hostHeader;
            if (!req.Headers.TryGetValue("host", out hostHeader) || string.IsNullOrEmpty(hostHeader))
            {
                return false;
            }
            string expectedHost = hostHeader.Trim();
            int expectedPort = -1;
            if (expectedHost.StartsWith("[", StringComparison.Ordinal))
            {
                int closeBracket = expectedHost.IndexOf(']');
                if (closeBracket < 0) return false;
                string portPart = expectedHost.Substring(closeBracket + 1);
                expectedHost = expectedHost.Substring(0, closeBracket + 1);
                if (portPart.StartsWith(":", StringComparison.Ordinal))
                {
                    if (!int.TryParse(portPart.Substring(1), out expectedPort)) return false;
                }
                else if (portPart.Length > 0)
                {
                    return false;
                }
            }
            else
            {
                int colon = expectedHost.LastIndexOf(':');
                if (colon > 0)
                {
                    if (!int.TryParse(expectedHost.Substring(colon + 1), out expectedPort)) return false;
                    expectedHost = expectedHost.Substring(0, colon);
                }
            }
            string oriHost = oriUri.Host.Trim('[', ']');
            string expHost = expectedHost.Trim('[', ']');
            IPAddress oriIp, expIp;
            bool hostMatch = (IPAddress.TryParse(oriHost, out oriIp) && IPAddress.TryParse(expHost, out expIp))
                ? oriIp.Equals(expIp)
                : string.Equals(oriHost, expHost, StringComparison.OrdinalIgnoreCase);
            if (!hostMatch)
            {
                return false;
            }
            if (expectedPort > 0)
            {
                if (oriUri.Port != expectedPort) return false;
            }
            else if (!oriUri.IsDefaultPort)
            {
                return false;
            }
            if (req.IsHttps && !string.Equals(oriUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return true;
        }

        private static void WriteHttpResponse(Stream stream, HttpResponseData resp)
        {
            if (resp == null) resp = new HttpResponseData();
            byte[] body = resp.Body ?? new byte[0];
            StringBuilder sb = new StringBuilder();
            sb.AppendFormat("HTTP/1.1 {0} {1}\r\n", resp.StatusCode, resp.StatusText ?? "OK");
            sb.AppendFormat("Content-Type: {0}\r\n", resp.ContentType ?? "application/octet-stream");
            sb.AppendFormat("Content-Length: {0}\r\n", body.Length);
            sb.Append("X-Content-Type-Options: nosniff\r\n");
            sb.Append("X-Frame-Options: SAMEORIGIN\r\n");
            sb.Append("Referrer-Policy: no-referrer\r\n");
            sb.Append("Connection: close\r\n");
            if (resp.ExtraHeaders != null)
            {
                foreach (KeyValuePair<string, string> kv in resp.ExtraHeaders)
                {
                    sb.AppendFormat("{0}: {1}\r\n", kv.Key, kv.Value);
                }
            }
            sb.Append("\r\n");
            byte[] hdr = Encoding.ASCII.GetBytes(sb.ToString());
            stream.Write(hdr, 0, hdr.Length);
            if (body.Length > 0)
            {
                stream.Write(body, 0, body.Length);
            }
        }

        private static void RejectAndCloseCleanly(TcpClient tcp, Stream stream, HttpResponseData resp)
        {
            try
            {
                WriteHttpResponse(stream, resp);
                stream.Flush();
            }
            catch { }
            try
            {
                // Half-close write side first so the client reads the rejection status cleanly
                // before the socket is closed without draining an untrusted request body.
                if (tcp != null && tcp.Client != null) tcp.Client.Shutdown(SocketShutdown.Send);
            }
            catch { }
            try { Thread.Sleep(20); } catch { }
            try { if (tcp != null) tcp.Close(); } catch { }
        }
    }
}
