using System;
using System.Collections.Generic;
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
        public bool IsClosed { get; set; }
        public long BytesSent { get; set; }
        public long FramesSent { get; set; }
        public HashSet<ushort> HeldKeys { get; set; }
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
            r.StatusText = code == 200 ? "OK" : (code == 401 ? "Unauthorized" : (code == 404 ? "Not Found" : "Error"));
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

    public delegate HttpResponseData HttpRouteHandler(HttpRequestData req);
    public delegate bool HttpStreamHandler(HttpRequestData req, Stream stream);
    public delegate void WsConnectedHandler(WsClient client, HttpRequestData req);
    public delegate void WsTextMessageHandler(WsClient client, string message);
    public delegate void WsBinaryMessageHandler(WsClient client, byte[] data);
    public delegate void WsDisconnectedHandler(WsClient client);

    /// <summary>
    /// Zero-dependency TCP HTTP + RFC 6455 WebSocket server with optional TLS/SslStream listener.
    /// </summary>
    public class HttpWebSocketServer
    {
        private const uint HANDLE_FLAG_INHERIT = 0x00000001;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetHandleInformation(IntPtr hObject, uint dwMask, uint dwFlags);

        private int _httpPort;
        private int _httpsPort;
        private TcpListener _httpListener;
        private TcpListener _httpsListener;
        private X509Certificate2 _tlsCert;
        private volatile bool _running;
        private readonly object _clientsLock = new object();
        private readonly List<WsClient> _clients = new List<WsClient>();

        public HttpRouteHandler OnHttpRequest { get; set; }
        public HttpStreamHandler OnHttpStream { get; set; }
        public WsConnectedHandler OnWsConnected { get; set; }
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

                    Thread tlsThread = new Thread(delegate() { AcceptLoop(_httpsListener, true); });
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
            try { if (_httpsListener != null) _httpsListener.Stop(); } catch { }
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
                if (!c.IsClosed && string.Equals(c.Role, "mobile", StringComparison.OrdinalIgnoreCase))
                {
                    try { SendText(c, "{\"type\":\"kicked\",\"reason\":\"Ngắt toàn bộ thiết bị & Đổi PIN\"}"); } catch { }
                    c.IsClosed = true;
                    try { if (c.NetStream != null) c.NetStream.Close(); } catch { }
                    count++;
                }
            }
            return count;
        }

        public void BroadcastText(string roleFilter, string jsonText)
        {
            byte[] payload = Encoding.UTF8.GetBytes(jsonText ?? "");
            List<WsClient> targets = GetClientsSnapshot();
            for (int i = 0; i < targets.Count; i++)
            {
                WsClient c = targets[i];
                if (c.IsClosed) continue;
                if (!string.IsNullOrEmpty(roleFilter) && !string.Equals(c.Role, roleFilter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                SendWsFrame(c, 0x01, payload);
            }
        }

        public void BroadcastBinary(string roleFilter, bool requireWantsStream, byte[] data)
        {
            if (data == null) return;
            List<WsClient> targets = GetClientsSnapshot();
            for (int i = 0; i < targets.Count; i++)
            {
                WsClient c = targets[i];
                if (c.IsClosed) continue;
                if (!string.IsNullOrEmpty(roleFilter) && !string.Equals(c.Role, roleFilter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (requireWantsStream && !c.WantsStream) continue;
                if (SendWsFrame(c, 0x02, data))
                {
                    c.FramesSent++;
                    c.BytesSent += data.Length;
                }
            }
        }

        public void BroadcastAudioBinary(byte[] data)
        {
            if (data == null) return;
            List<WsClient> targets = GetClientsSnapshot();
            for (int i = 0; i < targets.Count; i++)
            {
                WsClient c = targets[i];
                if (c.IsClosed || !c.WantsAudio) continue;
                if (!string.Equals(c.Role, "mobile", StringComparison.OrdinalIgnoreCase)) continue;
                SendWsFrame(c, 0x02, data);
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
            while (_running)
            {
                try
                {
                    TcpClient tcp = listener.AcceptTcpClient();
                    try { SetHandleInformation(tcp.Client.Handle, HANDLE_FLAG_INHERIT, 0); } catch { }
                    tcp.NoDelay = true;
                    tcp.ReceiveTimeout = 60000;
                    tcp.SendTimeout = 15000;
                    Thread clientThread = new Thread(delegate() { HandleConnection(tcp, useTls); });
                    clientThread.IsBackground = true;
                    clientThread.Start();
                }
                catch
                {
                    if (!_running) break;
                }
            }
        }

        private void HandleConnection(TcpClient tcp, bool useTls)
        {
            Stream stream = null;
            string remoteIp = "unknown";
            try
            {
                IPEndPoint ep = tcp.Client.RemoteEndPoint as IPEndPoint;
                if (ep != null) remoteIp = ep.Address.ToString();

                NetworkStream netStream = tcp.GetStream();
                if (useTls && _tlsCert != null)
                {
                    SslStream ssl = new SslStream(netStream, false);
                    ssl.AuthenticateAsServer(_tlsCert, false, SslProtocols.Tls12 | SslProtocols.Tls11 | SslProtocols.Tls, false);
                    stream = ssl;
                }
                else
                {
                    stream = netStream;
                }

                HttpRequestData req = ReadHttpRequest(stream, remoteIp);
                if (req == null)
                {
                    tcp.Close();
                    return;
                }

                string upgrade;
                if (req.Headers.TryGetValue("upgrade", out upgrade) &&
                    string.Equals(upgrade, "websocket", StringComparison.OrdinalIgnoreCase))
                {
                    HandleWebSocket(tcp, stream, req);
                    return;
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
            catch
            {
                try { if (stream != null) stream.Close(); } catch { }
                try { tcp.Close(); } catch { }
            }
        }

        private void HandleWebSocket(TcpClient tcp, Stream stream, HttpRequestData req)
        {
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
                IsClosed = false,
                HeldKeys = new HashSet<ushort>(),
                NetStream = stream,
                WriteLock = new object()
            };

            lock (_clientsLock)
            {
                _clients.Add(client);
            }

            if (OnWsConnected != null)
            {
                OnWsConnected(client, req);
            }

            try
            {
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

                if (payloadLen > 32 * 1024 * 1024)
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
                client.IsClosed = true;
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

        private static HttpRequestData ReadHttpRequest(Stream stream, string remoteIp)
        {
            MemoryStream headerBuf = new MemoryStream();
            byte[] one = new byte[1];
            int match = 0;
            while (headerBuf.Length < 65536)
            {
                int r = stream.Read(one, 0, 1);
                if (r <= 0) return null;
                headerBuf.WriteByte(one[0]);
                byte b = one[0];
                if ((match == 0 && b == '\r') ||
                    (match == 1 && b == '\n') ||
                    (match == 2 && b == '\r') ||
                    (match == 3 && b == '\n'))
                {
                    match++;
                    if (match == 4) break;
                }
                else
                {
                    match = (b == '\r') ? 1 : 0;
                }
            }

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

            int contentLen = 0;
            string clStr;
            if (req.Headers.TryGetValue("content-length", out clStr))
            {
                int.TryParse(clStr, out contentLen);
            }

            if (contentLen > 0 && contentLen <= 128 * 1024 * 1024)
            {
                req.Body = ReadExact(stream, contentLen) ?? new byte[0];
            }
            else
            {
                req.Body = new byte[0];
            }

            return req;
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
                    string k = Uri.UnescapeDataString(pairs[i].Substring(0, eq).Replace('+', ' '));
                    string v = Uri.UnescapeDataString(pairs[i].Substring(eq + 1).Replace('+', ' '));
                    target[k] = v;
                }
                else
                {
                    target[Uri.UnescapeDataString(pairs[i].Replace('+', ' '))] = "";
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

        private static void WriteHttpResponse(Stream stream, HttpResponseData resp)
        {
            if (resp == null) resp = new HttpResponseData();
            byte[] body = resp.Body ?? new byte[0];
            StringBuilder sb = new StringBuilder();
            sb.AppendFormat("HTTP/1.1 {0} {1}\r\n", resp.StatusCode, resp.StatusText ?? "OK");
            sb.AppendFormat("Content-Type: {0}\r\n", resp.ContentType ?? "application/octet-stream");
            sb.AppendFormat("Content-Length: {0}\r\n", body.Length);
            sb.Append("Access-Control-Allow-Origin: *\r\n");
            sb.Append("Access-Control-Allow-Headers: Content-Type, X-NexLink-Pin\r\n");
            sb.Append("Access-Control-Allow-Methods: GET, POST, DELETE, OPTIONS\r\n");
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
    }
}
