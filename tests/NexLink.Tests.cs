using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using NexLink.Core;
using NexLink.Net;

namespace NexLink.Tests
{
    public static class TestRunner
    {
        private static int _passed = 0;
        private static int _failed = 0;

        public static int Main(string[] args)
        {
            Console.WriteLine("Running NexLink Studio Automated Tests...");
            Run("Protocol_PackUnpack", TestProtocolPackUnpack);
            Run("FileTransfer_SecurityAndCrud", TestFileTransferSecurityAndCrud);
            Run("ScreenStreamer_CapturesValidJpeg", TestScreenStreamer);
            Run("InputInjector_MappingAndKeys", TestInputInjector);
            Run("AdbBridge_ParseDevices", TestAdbParseDevices);
            Run("AdbBridge_HelpersAndReleaseUrl", TestAdbHelpers);
            Run("Server_FindAvailablePortPair", TestPortFallback);
            Run("LiveHost_HttpAndWebSocketE2E", TestLiveHostE2E);

            Console.WriteLine(string.Format("\nResults: {0} passed, {1} failed", _passed, _failed));
            return _failed == 0 ? 0 : 1;
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("  [PASS] " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("  [FAIL] " + name + " -> " + ex.Message);
            }
        }

        private static void Assert(bool cond, string msg)
        {
            if (!cond) throw new Exception(msg);
        }

        private static void TestProtocolPackUnpack()
        {
            byte[] payload = new byte[] { 0xFF, 0xD8, 0xAA, 0xBB, 0xFF, 0xD9 };
            byte[] pkt = Protocol.PackMediaFrame(Protocol.FRAME_PHONE_MIRROR, 1280, 720, 123456, payload);

            byte type;
            int w, h;
            uint ts;
            byte[] outPayload;
            bool ok = Protocol.TryUnpackMediaFrame(pkt, out type, out w, out h, out ts, out outPayload);
            Assert(ok, "Unpack failed");
            Assert(type == Protocol.FRAME_PHONE_MIRROR, "Frame type mismatch");
            Assert(w == 1280 && h == 720, "Dimensions mismatch");
            Assert(ts == 123456, "Timestamp mismatch");
            Assert(outPayload.Length == payload.Length && outPayload[2] == 0xAA, "Payload mismatch");

            bool bad = Protocol.TryUnpackMediaFrame(new byte[] { 1, 2, 3 }, out type, out w, out h, out ts, out outPayload);
            Assert(!bad, "Short packet should fail");
        }

        private static void TestFileTransferSecurityAndCrud()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "nexlink_test_" + Guid.NewGuid().ToString("N"));
            try
            {
                FileTransferManager ftm = new FileTransferManager(tempDir);
                string saved1 = ftm.SaveFile("received", "../../evil.txt", Encoding.UTF8.GetBytes("hello1"));
                Assert(saved1 == "evil.txt", "Should strip traversal: " + saved1);

                string saved2 = ftm.SaveFile("received", "evil.txt", Encoding.UTF8.GetBytes("hello2"));
                Assert(saved2 == "evil_1.txt", "Should auto-rename duplicate: " + saved2);

                string full;
                Assert(!ftm.TryResolveFilePath("received", "..\\..\\Windows\\win.ini", out full), "Traversal must be rejected");
                Assert(ftm.TryResolveFilePath("received", "evil.txt", out full), "Saved file should resolve");
                Assert(File.ReadAllText(full) == "hello1", "Saved content mismatch");

                List<FileEntryItem> list = ftm.ListFiles("received");
                Assert(list.Count == 2, "Expected 2 files in received");
                Assert(ftm.DeleteFile("received", "evil.txt"), "Delete should succeed");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static void TestScreenStreamer()
        {
            ScreenStreamer s = new ScreenStreamer();
            List<MonitorInfoItem> mons = s.GetMonitors();
            Assert(mons.Count >= 1, "Expected at least 1 monitor");

            int w, h;
            byte[] jpg = s.CaptureJpegFrame(out w, out h);
            Assert(w > 0 && h > 0, "Invalid capture dimensions");
            Assert(jpg != null && jpg.Length > 100, "JPEG too small");
            Assert(jpg[0] == 0xFF && jpg[1] == 0xD8, "Missing JPEG SOI marker");
        }

        private static void TestInputInjector()
        {
            ushort vk;
            Assert(InputInjector.TryResolveKey("CTRL", out vk) && vk == 0x11, "CTRL key failed");
            Assert(InputInjector.TryResolveKey("MEDIA_PLAY_PAUSE", out vk) && vk == 0xB3, "Media key failed");
            Assert(InputInjector.TryResolveKey("F12", out vk) && vk == 0x7B, "F12 key failed");

            Rectangle bounds = new Rectangle(0, 0, 1920, 1080);
            Point pMin = InputInjector.MapNormalizedToAbsoluteVirtual(-0.5, -0.5, bounds);
            Point pMax = InputInjector.MapNormalizedToAbsoluteVirtual(1.5, 1.5, bounds);
            Assert(pMin.X >= 0 && pMin.Y >= 0, "Negative clamp failed");
            Assert(pMax.X <= 65535 && pMax.Y <= 65535, "Max clamp failed");
        }

        private static void TestAdbParseDevices()
        {
            string sample =
                "List of devices attached\n" +
                "R58M12345AB            device product:beyond1 model:SM_G973F transport_id:1\n" +
                "192.168.1.44:5555      device product:redfin model:Pixel_5 transport_id:2\n";
            List<AdbDeviceInfo> devs = AdbBridge.ParseDevices(sample);
            Assert(devs.Count == 2, "Expected 2 parsed ADB devices");
            Assert(devs[0].Transport == "USB" && devs[0].Model == "SM G973F", "First device parse mismatch");
            Assert(devs[1].Transport == "Wi-Fi" && devs[1].Model == "Pixel 5", "Second device parse mismatch");
        }

        private static void TestAdbHelpers()
        {
            Size sz = AdbBridge.ParseWmSize("Physical size: 1080x2400\nOverride size: 720x1600");
            Assert(sz.Width == 720 && sz.Height == 1600, "Should prefer override wm size");

            Size fallback = AdbBridge.ParseWmSize("error: no devices");
            Assert(fallback.Width == 1080 && fallback.Height == 2400, "Fallback wm size mismatch");

            string esc = AdbBridge.EscapeAdbInputText("hello world & test");
            Assert(esc == "hello%sworld%s\\&%stest", "ADB input text escape mismatch: " + esc);

            string json = "{\"assets\":[{\"browser_download_url\":\"https://github.com/Genymobile/scrcpy/releases/download/v3.1/scrcpy-win64-v3.1.zip\"}]}";
            string url = AdbBridge.ExtractWin64ZipUrl(json);
            Assert(url == "https://github.com/Genymobile/scrcpy/releases/download/v3.1/scrcpy-win64-v3.1.zip", "Release zip URL mismatch");

            string mdnsRaw =
                "List of discovered mdns services\n" +
                "adb-Z57LPV-abc\t_adb-tls-pairing._tcp\t192.168.1.21:41523\n" +
                "adb-Z57LPV-xyz\t_adb-tls-connect._tcp\t192.168.1.21:39201\n";
            List<AdbMdnsService> svcs = AdbBridge.ParseMdnsServices(mdnsRaw);
            Assert(svcs.Count == 2, "Expected 2 mDNS services");
            Assert(svcs[0].IsPairing && svcs[0].HostPort == "192.168.1.21:41523", "mDNS pairing parse mismatch");
            Assert(!svcs[1].IsPairing && svcs[1].HostPort == "192.168.1.21:39201", "mDNS connect parse mismatch");
        }

        private static void TestPortFallback()
        {
            TcpListener blocker = TcpListener.Create(19920);
            blocker.Start();
            try
            {
                Assert(!HttpWebSocketServer.IsPortAvailable(19920), "Port 19920 should appear busy");
                int free = HttpWebSocketServer.FindAvailablePortPair(19920);
                Assert(free != 19920 && free > 19920, "Should pick fallback port > 19920, got " + free);
                Assert(HttpWebSocketServer.IsPortAvailable(free), "Fallback port should be available");
            }
            finally
            {
                blocker.Stop();
            }
        }

        private static void TestLiveHostE2E()
        {
            string root = AppDomain.CurrentDomain.BaseDirectory;
            string webDir = Path.Combine(root, "web");
            if (!Directory.Exists(webDir))
            {
                webDir = Path.GetFullPath(Path.Combine(root, "..", "web"));
            }
            Assert(Directory.Exists(webDir), "webDir missing: " + webDir);

            string dataDir = Path.Combine(Path.GetTempPath(), "nexlink_e2e_" + Guid.NewGuid().ToString("N"));
            int port = 19876;
            NexLinkHost host = new NexLinkHost(port, webDir, dataDir, "4321");
            host.Start();

            try
            {
                Thread.Sleep(150);
                using (WebClient wc = new WebClient())
                {
                    wc.Encoding = Encoding.UTF8;
                    string deskHtml = wc.DownloadString("http://127.0.0.1:" + port + "/desktop");
                    Assert(deskHtml.IndexOf("NexLink Studio", StringComparison.Ordinal) >= 0, "Desktop HTML missing title");

                    string mobHtml = wc.DownloadString("http://127.0.0.1:" + port + "/mobile");
                    Assert(mobHtml.IndexOf("pcCanvas", StringComparison.Ordinal) >= 0, "Mobile HTML missing canvas");

                    string qrJs = wc.DownloadString("http://127.0.0.1:" + port + "/shared/qrcode.js");
                    Assert(qrJs.IndexOf("NexQR", StringComparison.Ordinal) >= 0, "qrcode.js missing NexQR");

                    // Auth checks
                    wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                    string okAuth = wc.UploadString("http://127.0.0.1:" + port + "/api/auth", "{\"pin\":\"4321\"}");
                    Assert(okAuth.IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0, "Valid PIN should succeed");

                    bool rejectedWrongPin = false;
                    try
                    {
                        wc.UploadString("http://127.0.0.1:" + port + "/api/auth", "{\"pin\":\"0000\"}");
                    }
                    catch (WebException wex)
                    {
                        HttpWebResponse r = wex.Response as HttpWebResponse;
                        if (r != null && (int)r.StatusCode == 401) rejectedWrongPin = true;
                    }
                    Assert(rejectedWrongPin, "Wrong PIN must return 401");

                    // Upload & Download round-trip
                    byte[] sampleBytes = Encoding.UTF8.GetBytes("NexLink_File_Payload_12345");
                    wc.UploadData("http://127.0.0.1:" + port + "/api/files/upload?bucket=shared&name=hello.txt", "POST", sampleBytes);
                    byte[] downloaded = wc.DownloadData("http://127.0.0.1:" + port + "/api/files/download?bucket=shared&name=hello.txt");
                    Assert(Encoding.UTF8.GetString(downloaded) == "NexLink_File_Payload_12345", "File download mismatch");
                }

                // WebSocket E2E: connect Desktop + Mobile, verify welcome, pong, Laptop Screen frame (0x01), and Phone Mirror forwarding (0x02)
                using (TcpClient deskTcp = new TcpClient("127.0.0.1", port))
                using (TcpClient mobTcp = new TcpClient("127.0.0.1", port))
                {
                    deskTcp.ReceiveTimeout = 4000;
                    mobTcp.ReceiveTimeout = 4000;
                    Stream deskStream = deskTcp.GetStream();
                    Stream mobStream = mobTcp.GetStream();

                    WsHandshake(deskStream, "127.0.0.1:" + port, "/ws?role=desktop&device=TestDesktop");
                    WsHandshake(mobStream, "127.0.0.1:" + port, "/ws?role=mobile&device=TestPhone&pin=4321");

                    // Read welcome + screen frame on mobile
                    bool gotWelcome = false;
                    bool gotScreenFrame = false;
                    for (int i = 0; i < 8 && (!gotWelcome || !gotScreenFrame); i++)
                    {
                        int op;
                        byte[] data = ReadClientWsFrame(mobStream, out op);
                        if (op == 0x01)
                        {
                            string txt = Encoding.UTF8.GetString(data);
                            if (txt.IndexOf("\"welcome\"", StringComparison.Ordinal) >= 0) gotWelcome = true;
                        }
                        else if (op == 0x02 && data.Length > 11 && data[0] == Protocol.FRAME_LAPTOP_SCREEN)
                        {
                            if (data[9] == 0xFF && data[10] == 0xD8) gotScreenFrame = true;
                        }
                    }
                    Assert(gotWelcome, "Mobile WS did not receive welcome");
                    Assert(gotScreenFrame, "Mobile WS did not receive Laptop JPEG screen frame");

                    // Ping -> Pong
                    SendMaskedWsFrame(mobStream, 0x01, Encoding.UTF8.GetBytes("{\"type\":\"ping\",\"t\":99.5}"));
                    bool gotPong = false;
                    for (int i = 0; i < 10 && !gotPong; i++)
                    {
                        int op;
                        byte[] data = ReadClientWsFrame(mobStream, out op);
                        if (op == 0x01)
                        {
                            string txt = Encoding.UTF8.GetString(data);
                            if (txt.IndexOf("\"pong\"", StringComparison.Ordinal) >= 0) gotPong = true;
                        }
                    }
                    Assert(gotPong, "Mobile WS did not receive pong");

                    // Phone Mirror (0x02) forwarded from mobile -> desktop
                    byte[] mirrorPkt = Protocol.PackMediaFrame(Protocol.FRAME_PHONE_MIRROR, 640, 360, 42, new byte[] { 0xFF, 0xD8, 0x11, 0x22, 0xFF, 0xD9 });
                    SendMaskedWsFrame(mobStream, 0x02, mirrorPkt);
                    bool deskGotMirror = false;
                    for (int i = 0; i < 8 && !deskGotMirror; i++)
                    {
                        int op;
                        byte[] data = ReadClientWsFrame(deskStream, out op);
                        if (op == 0x02 && data.Length == mirrorPkt.Length && data[0] == Protocol.FRAME_PHONE_MIRROR)
                        {
                            deskGotMirror = true;
                        }
                    }
                    Assert(deskGotMirror, "Desktop WS did not receive forwarded phone mirror frame");
                }
            }
            finally
            {
                host.Stop();
                try { if (Directory.Exists(dataDir)) Directory.Delete(dataDir, true); } catch { }
            }
        }

        private static void WsHandshake(Stream stream, string hostHeader, string path)
        {
            string key = Convert.ToBase64String(Guid.NewGuid().ToByteArray());
            string req =
                "GET " + path + " HTTP/1.1\r\n" +
                "Host: " + hostHeader + "\r\n" +
                "Upgrade: websocket\r\n" +
                "Connection: Upgrade\r\n" +
                "Sec-WebSocket-Key: " + key + "\r\n" +
                "Sec-WebSocket-Version: 13\r\n\r\n";
            byte[] bytes = Encoding.ASCII.GetBytes(req);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();

            MemoryStream hdr = new MemoryStream();
            int match = 0;
            while (hdr.Length < 8192)
            {
                int b = stream.ReadByte();
                if (b < 0) throw new Exception("WS handshake EOF");
                hdr.WriteByte((byte)b);
                if ((match == 0 && b == '\r') || (match == 1 && b == '\n') || (match == 2 && b == '\r') || (match == 3 && b == '\n'))
                {
                    match++;
                    if (match == 4) break;
                }
                else match = (b == '\r') ? 1 : 0;
            }
            string resp = Encoding.ASCII.GetString(hdr.ToArray());
            Assert(resp.StartsWith("HTTP/1.1 101"), "Expected 101 Switching Protocols, got: " + resp);
        }

        private static byte[] ReadClientWsFrame(Stream stream, out int opcode)
        {
            int b0 = stream.ReadByte();
            int b1 = stream.ReadByte();
            if (b0 < 0 || b1 < 0) throw new Exception("WS EOF");
            opcode = b0 & 0x0F;
            long len = b1 & 0x7F;
            if (len == 126)
            {
                byte[] lb = ReadExact(stream, 2);
                len = (lb[0] << 8) | lb[1];
            }
            else if (len == 127)
            {
                byte[] lb = ReadExact(stream, 8);
                len = 0;
                for (int i = 0; i < 8; i++) len = (len << 8) | lb[i];
            }
            return ReadExact(stream, (int)len);
        }

        private static void SendMaskedWsFrame(Stream stream, byte opcode, byte[] payload)
        {
            byte[] mask = new byte[] { 0x12, 0x34, 0x56, 0x78 };
            int len = payload.Length;
            int headerLen = (len < 126 ? 2 : 4) + 4;
            byte[] frame = new byte[headerLen + len];
            frame[0] = (byte)(0x80 | opcode);
            int idx = 2;
            if (len < 126)
            {
                frame[1] = (byte)(0x80 | len);
            }
            else
            {
                frame[1] = (byte)(0x80 | 126);
                frame[2] = (byte)((len >> 8) & 0xFF);
                frame[3] = (byte)(len & 0xFF);
                idx = 4;
            }
            Buffer.BlockCopy(mask, 0, frame, idx, 4);
            idx += 4;
            for (int i = 0; i < len; i++) frame[idx + i] = (byte)(payload[i] ^ mask[i % 4]);
            stream.Write(frame, 0, frame.Length);
            stream.Flush();
        }

        private static byte[] ReadExact(Stream s, int count)
        {
            byte[] buf = new byte[count];
            int off = 0;
            while (off < count)
            {
                int r = s.Read(buf, off, count - off);
                if (r <= 0) throw new Exception("Unexpected EOF");
                off += r;
            }
            return buf;
        }
    }
}
