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
            Run("Protocol_PackAudioFrame", TestProtocolAudio);
            Run("Protocol_PackUnpackTileFrame", TestProtocolTile);
            Run("FileTransfer_SecurityAndCrud", TestFileTransferSecurityAndCrud);
            Run("ScreenStreamer_CapturesValidJpeg", TestScreenStreamer);
            Run("ScreenStreamer_SmartTileDiff", TestScreenStreamerSmart);
            Run("InputInjector_MappingAndKeys", TestInputInjector);
            Run("AdbBridge_ParseDevices", TestAdbParseDevices);
            Run("AdbBridge_HelpersAndReleaseUrl", TestAdbHelpers);
            Run("WindowTracker_Profiles", TestWindowTracker);
            Run("DeckProfileManager_CrudAndPersistence", TestDeckProfileManager);
            Run("AdbNotificationWatcher_Parsers", TestAdbNotificationWatcher);
            Run("AudioStreamer_InitAndDispose", TestAudioStreamer);
            Run("OcrAiService_ExtractTextFromBitmap", TestOcrService);
            Run("EdgeSwitch_ConfigureAndDispose", TestEdgeSwitch);
            Run("Server_FindAvailablePortPair", TestPortFallback);
            Run("EmbeddedWebResources_ServeWithoutDiskWebDir", TestEmbeddedWebFallback);
            Run("V5_TunnelPowerAuditAndLocalSpoofGuard", TestTunnelAndPowerAndAudit);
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

        private static void TestProtocolAudio()
        {
            byte[] pcm = new byte[] { 0x01, 0x02, 0x03, 0x04 };
            byte[] pkt = Protocol.PackAudioFrame(48000, 2, pcm);
            Assert(pkt.Length == 9, "Audio packet length mismatch");
            Assert(pkt[0] == Protocol.FRAME_LAPTOP_AUDIO, "Audio frame type mismatch");
            Assert((pkt[1] | (pkt[2] << 8)) == 48000, "Sample rate mismatch");
            Assert(pkt[3] == 2 && pkt[4] == 16, "Channel/bit depth mismatch");
        }

        private static void TestProtocolTile()
        {
            byte[] jpg = new byte[] { 0xFF, 0xD8, 0x55, 0x66, 0xFF, 0xD9 };
            byte[] pkt = Protocol.PackTileFrame(1280, 720, 320, 180, 640, 360, jpg);
            int fw, fh, tx, ty, tw, th;
            byte[] outJpg;
            bool ok = Protocol.TryUnpackTileFrame(pkt, out fw, out fh, out tx, out ty, out tw, out th, out outJpg);
            Assert(ok && fw == 1280 && fh == 720 && tx == 320 && ty == 180 && tw == 640 && th == 360, "Tile header mismatch");
            Assert(outJpg.Length == jpg.Length && outJpg[2] == 0x55, "Tile payload mismatch");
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

        private static void TestScreenStreamerSmart()
        {
            ScreenStreamer s = new ScreenStreamer();
            int fw, fh, tx, ty, tw, th;
            bool isTile;
            byte[] first = s.CaptureSmartFrame(true, out fw, out fh, out isTile, out tx, out ty, out tw, out th);
            Assert(first != null && first.Length > 100 && !isTile, "First smart frame should be full keyframe");
            byte[] second = s.CaptureSmartFrame(false, out fw, out fh, out isTile, out tx, out ty, out tw, out th);
            // Second frame may be null (idle skip), tile patch, or full depending on desktop activity
            if (second != null)
            {
                Assert(second[0] == 0xFF && second[1] == 0xD8, "Second frame JPEG header invalid");
            }

            s.FocusActiveWindow = true;
            Rectangle cap = s.GetActiveCaptureBounds();
            Assert(cap.Width > 0 && cap.Height > 0, "FocusActiveWindow bounds invalid");
            double cx, cy;
            s.TryGetNormalizedCursor(out cx, out cy);
            Assert(cx >= 0.0 && cx <= 1.0 && cy >= 0.0 && cy <= 1.0, "Normalized cursor out of bounds");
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

        private static void TestWindowTracker()
        {
            Assert(WindowTracker.MapProcessToProfile("code", "main.cs") == "Dev", "VS Code -> Dev");
            Assert(WindowTracker.MapProcessToProfile("chrome", "GitHub") == "Browser", "Chrome -> Browser");
            Assert(WindowTracker.MapProcessToProfile("msedge", "YouTube - Video") == "Media", "YouTube -> Media");
            Assert(WindowTracker.MapProcessToProfile("winword", "Doc1") == "Office", "Word -> Office");
            ActiveWindowSnapshot snap = WindowTracker.GetActiveWindow();
            Assert(snap != null && !string.IsNullOrEmpty(snap.Profile), "ActiveWindow snapshot invalid");
        }

        private static void TestDeckProfileManager()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "nexlink_deck_" + Guid.NewGuid().ToString("N"));
            try
            {
                DeckProfileManager mgr = new DeckProfileManager(tmp);
                List<DeckButtonItem> initial = mgr.GetAll();
                Assert(initial.Count >= 20, "Expected seeded default buttons");

                DeckButtonItem added = mgr.AddOrUpdate(new DeckButtonItem
                {
                    Profile = "Dev",
                    Label = "Build",
                    Icon = "🔨",
                    Accent = "cyan",
                    ActionType = "combo",
                    ActionValue = "CTRL+SHIFT+B"
                });
                Assert(!string.IsNullOrEmpty(added.Id), "Added button should get ID");

                DeckProfileManager reloaded = new DeckProfileManager(tmp);
                Assert(reloaded.FindById(added.Id) != null, "Button should persist to disk");
                Assert(reloaded.Delete(added.Id), "Delete should succeed");
                Assert(reloaded.FindById(added.Id) == null, "Deleted button should be gone");
            }
            finally
            {
                try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
            }
        }

        private static void TestAdbNotificationWatcher()
        {
            string batDump = "Current Battery Service state:\n  AC powered: false\n  USB powered: true\n  level: 78\n  temperature: 345\n";
            AndroidBatteryInfo bat = AdbNotificationWatcher.ParseBattery(batDump);
            Assert(bat.Level == 78 && bat.Charging && Math.Abs(bat.TemperatureC - 34.5) < 0.2, "Battery parse mismatch");

            string notifDump =
                "  NotificationRecord(0x1 pkg=com.android.systemui user=UserHandle{0} id=1)\n    android.title=String (System)\n    android.text=String (USB)\n" +
                "  NotificationRecord(0x4 pkg=com.miui.newhome user=UserHandle{0} id=4)\n    android.title=String (Home)\n    android.text=String (Internal)\n" +
                "  NotificationRecord(0x2 pkg=com.zing.zalo user=UserHandle{0} id=2)\n    android.title=String (Minh)\n    android.text=SpannableString (Quà tặng 9K — Zalo)\n" +
                "  NotificationRecord(0x3 pkg=com.zing.zalo user=UserHandle{0} id=3)\n    android.title=String (Minh)\n    android.text=SpannableString (Quà tặng 9K — Zalo)\n";
            List<AndroidNotificationItem> items = AdbNotificationWatcher.ParseNotifications(notifDump);
            Assert(items.Count == 1, "Expected 1 deduplicated non-system notification, got " + items.Count);
            Assert(items[0].AppLabel == "Zalo" && items[0].Title == "Minh" && items[0].Text == "Quà tặng 9K — Zalo", "Notification fields mismatch: " + items[0].Text);
        }

        private static void TestAudioStreamer()
        {
            using (AudioStreamer audio = new AudioStreamer())
            {
                string err;
                bool started = audio.TryStart(out err);
                if (started)
                {
                    bool hasSound;
                    audio.ReadAvailablePcm16(out hasSound);
                    Assert(audio.SampleRate > 0 && audio.Channels > 0, "Invalid audio format");
                }
                else
                {
                    Assert(!string.IsNullOrEmpty(err), "Failed audio start should return reason");
                }
            }
        }

        private static void TestOcrService()
        {
            byte[] pngBytes;
            using (Bitmap bmp = new Bitmap(520, 120))
            using (Graphics g = Graphics.FromImage(bmp))
            using (Font f = new Font("Arial", 28, FontStyle.Bold))
            using (MemoryStream ms = new MemoryStream())
            {
                g.Clear(Color.White);
                g.DrawString("NEXLINK OCR 3000", f, Brushes.Black, 16, 30);
                bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                pngBytes = ms.ToArray();
            }

            string err;
            string txt = OcrAiService.ExtractTextFromImageBytes(pngBytes, out err);
            Assert(txt.IndexOf("NEXLINK", StringComparison.OrdinalIgnoreCase) >= 0, "OCR missed NEXLINK: " + txt + " err=" + err);
            Assert(txt.IndexOf("3000", StringComparison.OrdinalIgnoreCase) >= 0, "OCR missed 3000: " + txt);
        }

        private static void TestEdgeSwitch()
        {
            ScreenStreamer s = new ScreenStreamer();
            AdbBridge adb = new AdbBridge(AppDomain.CurrentDomain.BaseDirectory);
            using (EdgeSwitchService edge = new EdgeSwitchService(s, adb, null))
            {
                edge.Configure(false, "left", "");
                Assert(!edge.Enabled && edge.Edge == "left", "EdgeSwitch config mismatch");
            }
        }

        private static void TestEmbeddedWebFallback()
        {
            string missingWeb = Path.Combine(Path.GetTempPath(), "nonexistent_web_" + Guid.NewGuid().ToString("N"));
            string dataDir = Path.Combine(Path.GetTempPath(), "nexlink_emb_" + Guid.NewGuid().ToString("N"));
            int port = 19925;
            NexLinkHost host = new NexLinkHost(port, missingWeb, dataDir, "1111");
            host.Start();
            try
            {
                Thread.Sleep(150);
                using (WebClient wc = new WebClient())
                {
                    wc.Encoding = Encoding.UTF8;
                    string desk = wc.DownloadString("http://127.0.0.1:" + port + "/desktop");
                    string mob = wc.DownloadString("http://127.0.0.1:" + port + "/mobile");
                    string qr = wc.DownloadString("http://127.0.0.1:" + port + "/shared/qrcode.js");
                    Assert(desk.IndexOf("NexLink Studio", StringComparison.Ordinal) >= 0, "Embedded desktop.html failed");
                    Assert(mob.IndexOf("pcCanvas", StringComparison.Ordinal) >= 0, "Embedded mobile.html failed");
                    Assert(qr.IndexOf("NexQR", StringComparison.Ordinal) >= 0, "Embedded qrcode.js failed");
                }
            }
            finally
            {
                host.Stop();
                try { if (Directory.Exists(dataDir)) Directory.Delete(dataDir, true); } catch { }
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

                    // ADB disconnect & pair validation checks
                    string discResp = wc.UploadString("http://127.0.0.1:" + port + "/api/adb/disconnect", "{\"serial\":\"\"}");
                    Assert(discResp.IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0, "ADB disconnect should succeed");

                    string pairBad = wc.UploadString("http://127.0.0.1:" + port + "/api/adb/pair", "{\"host\":\"\",\"code\":\"\"}");
                    Assert(pairBad.IndexOf("\"ok\":false", StringComparison.Ordinal) >= 0, "Empty ADB pair should report ok:false");

                    // Deck & Android sync endpoints
                    string deckJson = wc.DownloadString("http://127.0.0.1:" + port + "/api/deck");
                    Assert(deckJson.IndexOf("\"buttons\"", StringComparison.Ordinal) >= 0, "Deck endpoint missing buttons");
                    string syncJson = wc.DownloadString("http://127.0.0.1:" + port + "/api/android/sync");
                    Assert(syncJson.IndexOf("\"battery\"", StringComparison.Ordinal) >= 0, "Android sync missing battery");

                    string pwrResp = wc.UploadString("http://127.0.0.1:" + port + "/api/power/config", "{\"keepAwake\":false,\"proximityLock\":true,\"delaySec\":20}");
                    Assert(pwrResp.IndexOf("\"proximityLock\":true", StringComparison.Ordinal) >= 0, "Power config failed");

                    string edgeResp = wc.UploadString("http://127.0.0.1:" + port + "/api/edge/config", "{\"enabled\":false,\"edge\":\"right\"}");
                    Assert(edgeResp.IndexOf("\"edge\":\"right\"", StringComparison.Ordinal) >= 0, "Edge config failed");

                    // v5.0: viewerPin read-only auth, power timer, handoff URL validation, security audit
                    string infoJson = wc.DownloadString("http://127.0.0.1:" + port + "/api/info");
                    Assert(infoJson.IndexOf("\"viewerPin\":\"", StringComparison.Ordinal) >= 0, "/api/info missing viewerPin");
                    int vpIdx = infoJson.IndexOf("\"viewerPin\":\"", StringComparison.Ordinal) + 13;
                    int vpEnd = infoJson.IndexOf('"', vpIdx);
                    string viewerPin = infoJson.Substring(vpIdx, vpEnd - vpIdx);
                    Assert(viewerPin.Length >= 4, "viewerPin should be at least 4 chars");

                    string viewAuthOk = wc.UploadString("http://127.0.0.1:" + port + "/api/auth", "{\"pin\":\"" + viewerPin + "\",\"mode\":\"view\"}");
                    Assert(viewAuthOk.IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0 && viewAuthOk.IndexOf("\"readOnly\":true", StringComparison.Ordinal) >= 0, "Viewer PIN auth should return readOnly:true");

                    bool rejectedWrongViewPin = false;
                    try
                    {
                        wc.UploadString("http://127.0.0.1:" + port + "/api/auth", "{\"pin\":\"0000\",\"mode\":\"view\"}");
                    }
                    catch (WebException wex)
                    {
                        HttpWebResponse r = wex.Response as HttpWebResponse;
                        if (r != null && (int)r.StatusCode == 401) rejectedWrongViewPin = true;
                    }
                    Assert(rejectedWrongViewPin, "Wrong Viewer PIN must return 401");

                    string pwrTimerOn = wc.UploadString("http://127.0.0.1:" + port + "/api/power/timer", "{\"action\":\"sleep\",\"minutes\":10}");
                    Assert(pwrTimerOn.IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0 && pwrTimerOn.IndexOf("\"sleep\"", StringComparison.Ordinal) >= 0, "Power timer schedule failed");
                    string pwrTimerOff = wc.UploadString("http://127.0.0.1:" + port + "/api/power/timer", "{\"cancel\":true}");
                    Assert(pwrTimerOff.IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0 && pwrTimerOff.IndexOf("\"remainingSeconds\":0", StringComparison.Ordinal) >= 0, "Power timer cancel failed");

                    string badHandoff = wc.UploadString("http://127.0.0.1:" + port + "/api/handoff/open-url", "{\"url\":\"javascript:alert(1)\"}");
                    Assert(badHandoff.IndexOf("\"ok\":false", StringComparison.Ordinal) >= 0, "Unsafe handoff URL scheme must be rejected");

                    string auditJson = wc.DownloadString("http://127.0.0.1:" + port + "/api/security/audit");
                    Assert(auditJson.IndexOf("\"entries\"", StringComparison.Ordinal) >= 0, "/api/security/audit missing entries");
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
                        else if (op == 0x02 && data.Length > 11 && (data[0] == Protocol.FRAME_LAPTOP_SCREEN || data[0] == Protocol.FRAME_LAPTOP_TILE))
                        {
                            int hdrOffset = (data[0] == Protocol.FRAME_LAPTOP_TILE) ? 13 : 9;
                            if (data.Length > hdrOffset + 1 && data[hdrOffset] == 0xFF && data[hdrOffset + 1] == 0xD8) gotScreenFrame = true;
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

                    // Verify MJPEG OBS VirtualCam stream serves the latest 0x02 frame
                    using (TcpClient mjpegTcp = new TcpClient("127.0.0.1", port))
                    {
                        mjpegTcp.ReceiveTimeout = 3000;
                        Stream ms = mjpegTcp.GetStream();
                        byte[] reqBytes = Encoding.ASCII.GetBytes("GET /stream/phone.mjpeg HTTP/1.1\r\nHost: 127.0.0.1:" + port + "\r\n\r\n");
                        ms.Write(reqBytes, 0, reqBytes.Length);
                        ms.Flush();
                        byte[] buf = new byte[1024];
                        int totalRead = 0;
                        string headerAndFrame = "";
                        while (totalRead < 512)
                        {
                            int r = ms.Read(buf, 0, buf.Length);
                            if (r <= 0) break;
                            totalRead += r;
                            headerAndFrame += Encoding.ASCII.GetString(buf, 0, r);
                            if (headerAndFrame.IndexOf("--nexlinkframe", StringComparison.Ordinal) >= 0 &&
                                headerAndFrame.IndexOf("Content-Length: 6", StringComparison.Ordinal) >= 0)
                            {
                                break;
                            }
                        }
                        Assert(headerAndFrame.IndexOf("multipart/x-mixed-replace", StringComparison.Ordinal) >= 0, "MJPEG missing multipart header");
                        Assert(headerAndFrame.IndexOf("--nexlinkframe", StringComparison.Ordinal) >= 0, "MJPEG missing boundary frame");
                    }
                }

                // v5.0: Panic button kicks connected mobile WS clients & rotates PINs
                using (WebClient wcPanic = new WebClient())
                {
                    wcPanic.Encoding = Encoding.UTF8;
                    wcPanic.Headers[HttpRequestHeader.ContentType] = "application/json";
                    string panicResp = wcPanic.UploadString("http://127.0.0.1:" + port + "/api/security/panic", "{}");
                    Assert(panicResp.IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0, "Panic endpoint did not return ok:true");
                    Assert(panicResp.IndexOf("\"pin\":\"", StringComparison.Ordinal) >= 0, "Panic endpoint did not rotate control PIN");
                    Assert(panicResp.IndexOf("\"viewerPin\":\"", StringComparison.Ordinal) >= 0, "Panic endpoint did not rotate viewerPin");
                }
            }
            finally
            {
                host.Stop();
                try { if (Directory.Exists(dataDir)) Directory.Delete(dataDir, true); } catch { }
            }
        }

        private static void TestTunnelAndPowerAndAudit()
        {
            Assert(TunnelManager.ExtractTryCloudflareUrl("2026 INF | https://swift-fox-99.trycloudflare.com |") == "https://swift-fox-99.trycloudflare.com", "ExtractTryCloudflareUrl failed");
            Assert(TunnelManager.ExtractTryCloudflareUrl("no tunnel link here") == null, "ExtractTryCloudflareUrl should return null when absent");

            Assert(PowerTimerService.NormalizeAction("Monitor_Off") == "monitor_off", "NormalizeAction monitor failed");
            Assert(PowerTimerService.NormalizeAction("SLEEP") == "sleep", "NormalizeAction sleep failed");
            Assert(PowerTimerService.NormalizeAction("shutdown") == "shutdown", "NormalizeAction shutdown failed");
            Assert(PowerTimerService.NormalizeAction("lock") == "lock", "NormalizeAction lock failed");
            Assert(PowerTimerService.NormalizeAction("rm_rf") == "", "NormalizeAction invalid action should be empty");

            int callbackCount = 0;
            using (PowerTimerService pts = new PowerTimerService(delegate(string act, int rem) { callbackCount++; }))
            {
                pts.Schedule("sleep", 5);
                Assert(pts.RemainingSeconds > 240, "PowerTimerService remaining seconds mismatch");
                Assert(callbackCount > 0, "PowerTimerService should invoke callback on Schedule");
                pts.Cancel();
                Assert(pts.RemainingSeconds == 0, "PowerTimerService Cancel should reset RemainingSeconds");
            }

            SecurityAuditLog audit = new SecurityAuditLog();
            audit.Add("warn", "TEST_EVENT", "Sample detail");
            Assert(audit.GetAll().Count == 1, "SecurityAuditLog Add/GetAll count mismatch");
            audit.Clear();
            Assert(audit.GetAll().Count == 0, "SecurityAuditLog Clear failed");

            HttpRequestData localClean = new HttpRequestData { IsLocal = true, Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) };
            Assert(NexLinkHost.IsTrueLocal(localClean), "Clean local request should be IsTrueLocal");

            HttpRequestData cfHeader = new HttpRequestData { IsLocal = true, Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) };
            cfHeader.Headers["cf-connecting-ip"] = "203.0.113.5";
            Assert(!NexLinkHost.IsTrueLocal(cfHeader), "cf-connecting-ip must defeat IsTrueLocal spoof");

            HttpRequestData xffHeader = new HttpRequestData { IsLocal = true, Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) };
            xffHeader.Headers["x-forwarded-for"] = "203.0.113.5";
            Assert(!NexLinkHost.IsTrueLocal(xffHeader), "x-forwarded-for must defeat IsTrueLocal spoof");

            HttpRequestData cfHost = new HttpRequestData { IsLocal = true, Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) };
            cfHost.Headers["host"] = "demo-app.trycloudflare.com";
            Assert(!NexLinkHost.IsTrueLocal(cfHost), "trycloudflare.com Host header must defeat IsTrueLocal spoof");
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
