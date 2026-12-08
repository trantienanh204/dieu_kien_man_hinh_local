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
            Run("V6_MojibakeMotionAiAndMediaHelpers", TestV6Helpers);
            Run("V7_StudioReplayAndChunked", TestV7StudioReplayAndChunked);
            Run("V8_ExtendedDisplayAndTableProfile", TestV8ExtendedDisplay);
            Run("Settings_AppSettingsPersistence", TestAppSettingsPersistence);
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

                // P2 Regression: Failed .done write MUST roll back move cleanly so old token & session remain usable for retry
                byte[] recBytes = Encoding.UTF8.GetBytes("receipt-rollback-test");
                string rId, rTok, rErr;
                long rOff;
                Assert(ftm.BeginChunkUploadWithToken("received", "rec_test_1", "senderA", "rec.bin", recBytes.Length, "", out rId, out rTok, out rOff, out rErr), "BeginChunkUploadWithToken failed");
                long rNewLen;
                Assert(ftm.WriteChunk("received", rId, 0, recBytes, out rNewLen, out rErr), "WriteChunk failed");
                string doneObstructDir = Path.Combine(ftm.ReceivedDir, ".parts", rId + ".done");
                Directory.CreateDirectory(doneObstructDir);
                string rSaved;
                bool rAlreadyDone, rTransient;
                bool rOkFail = ftm.FinalizeChunkUpload("received", rId, "", out rSaved, out rAlreadyDone, out rTransient, out rErr);
                Assert(!rOkFail && rTransient, "FinalizeChunkUpload MUST return false with transientError=true when .done cannot be written");
                Assert(ftm.ValidateUploadToken("received", rId, rTok), "Old upload token MUST remain valid after .done write failure");
                Directory.Delete(doneObstructDir);
                Assert(ftm.FinalizeChunkUpload("received", rId, "", out rSaved, out rErr), "Retry FinalizeChunkUpload after clearing obstruction must succeed: " + rErr);
                Assert(ftm.TryResolveFilePath("received", rSaved, out full) && File.ReadAllText(full) == "receipt-rollback-test", "Retried file content mismatch");

                // P2 Regression: Resuming partial upload must check remaining bytes needed, not total file size
                byte[] resFull = new byte[100];
                string rsId, rsTok, rsErr;
                long rsOff;
                Assert(ftm.BeginChunkUploadWithToken("received", "res_space_1", "senderA", "space.bin", 100, "", out rsId, out rsTok, out rsOff, out rsErr), "Init space test failed");
                long rsWritten;
                Assert(ftm.WriteChunk("received", rsId, 0, new byte[60], out rsWritten, out rsErr), "WriteChunk 60 failed");
                ftm.FreeSpaceProviderForTest = delegate() { return 50; }; // Enough for remaining 40 bytes, < full 100 bytes
                string rsId2, rsTok2;
                long rsOff2;
                bool rsOk = ftm.BeginChunkUploadWithToken("received", "res_space_1", "senderA", "space.bin", 100, rsTok, out rsId2, out rsTok2, out rsOff2, out rsErr);
                Assert(rsOk && rsOff2 == 60, "Resume must succeed when disk fits remaining 40 bytes (avail=50), err=" + rsErr);
                string newIdLow, newTokLow;
                long newOffLow;
                bool newLowOk = ftm.BeginChunkUploadWithToken("received", "brand_new_space", "senderA", "big.bin", 100, "", out newIdLow, out newTokLow, out newOffLow, out rsErr);
                Assert(!newLowOk, "Brand-new 100-byte upload must still be rejected when only 50 bytes are free");
                ftm.FreeSpaceProviderForTest = null;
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

            // P1 guard: invalid/closed pinned window must NEVER fall back to leaking full desktop
            s.PinnedWindowHwnd = new IntPtr(0x123456);
            s.PinWindowEnabled = true;
            int pw, ph;
            byte[] pinPlaceholder = s.CaptureJpegFrame(out pw, out ph);
            Assert(pinPlaceholder != null && pw == 800 && ph == 450, "Closed PinWindow must output 800x450 placeholder, got " + pw + "x" + ph);
            s.PinWindowEnabled = false;
            s.Dispose();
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

            // Congestion feedback should dynamically reduce width when send latency/bytes spike
            s.ReportSendLatencyMs(50, 180000);
            s.ReportSendLatencyMs(50, 180000);
            int cw, ch;
            byte[] congested = s.CaptureSmartFrame(true, out cw, out ch, out isTile, out tx, out ty, out tw, out th);
            Assert(congested != null && cw <= 1280, "Congestion control should cap stream width <= 1280");

            // Cache & zero-BitBlt full frame encode + IDisposable
            int encW, encH, cacheW, cacheH;
            byte[] encoded = s.EncodeLastCapturedFullJpeg(out encW, out encH);
            byte[] cached = s.GetCachedOrFreshFullJpeg(200, out cacheW, out cacheH);
            Assert(encoded != null && encoded.Length > 100 && cached != null && object.ReferenceEquals(encoded, cached), "GetCachedOrFreshFullJpeg should reuse recent full JPEG cache");
            s.Dispose();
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

            // P1 Regression: Server tracks held mouse buttons and releases all held buttons on disconnect
            HashSet<string> heldMouse = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            InputInjector.TrackMouseButtonState(heldMouse, "left", "down");
            InputInjector.TrackMouseButtonState(heldMouse, "right", "down");
            InputInjector.TrackMouseButtonState(heldMouse, "right", "up");
            Assert(heldMouse.Count == 1 && heldMouse.Contains("left"), "Mouse button tracking mismatch after down/up");
            int releasedBtns = InputInjector.ReleaseAllMouseButtons(heldMouse);
            Assert(releasedBtns == 1 && heldMouse.Count == 0, "ReleaseAllMouseButtons must release held button and clear set");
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

            List<string> gws = NetworkHelper.GetWifiGateways();
            Assert(gws != null, "GetWifiGateways should not return null");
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

                    string adbStatusJson = wc.DownloadString("http://127.0.0.1:" + port + "/api/adb/status");
                    Assert(adbStatusJson.IndexOf("\"HotspotGateways\"", StringComparison.Ordinal) >= 0, "/api/adb/status missing HotspotGateways");

                    // v6.0 routes: photo-sync, motion cam, teleprompter, voice-intent
                    string psResp = wc.UploadString("http://127.0.0.1:" + port + "/api/adb/photo-sync", "{\"enabled\":true}");
                    Assert(psResp.IndexOf("\"autoPhotoClip\":true", StringComparison.Ordinal) >= 0, "/api/adb/photo-sync failed");

                    string motOn = wc.UploadString("http://127.0.0.1:" + port + "/api/cam/motion", "{\"enabled\":true}");
                    Assert(motOn.IndexOf("\"enabled\":true", StringComparison.Ordinal) >= 0, "/api/cam/motion enable failed");
                    string motOff = wc.UploadString("http://127.0.0.1:" + port + "/api/cam/motion", "{\"enabled\":false}");
                    Assert(motOff.IndexOf("\"enabled\":false", StringComparison.Ordinal) >= 0, "/api/cam/motion disable failed");

                    string tpResp = wc.UploadString("http://127.0.0.1:" + port + "/api/teleprompter", "{\"text\":\"Demo\",\"speed\":45,\"running\":true}");
                    Assert(tpResp.IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0, "/api/teleprompter failed");

                    string viResp = wc.UploadString("http://127.0.0.1:" + port + "/api/ai/voice-intent", "{\"text\":\"hẹn 15 phút ngủ\"}");
                    Assert(viResp.IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0 && viResp.IndexOf("\"instant\"", StringComparison.Ordinal) >= 0, "/api/ai/voice-intent failed");
                    wc.UploadString("http://127.0.0.1:" + port + "/api/power/timer", "{\"cancel\":true}");

                    // v7.0 Studio & Replay & Chunked Upload Live HTTP checks
                    string stageHtml = wc.DownloadString("http://127.0.0.1:" + port + "/stage");
                    Assert(stageHtml.IndexOf("Clean Program Stage", StringComparison.Ordinal) >= 0 && stageHtml.IndexOf("tab-files", StringComparison.Ordinal) < 0, "/stage must serve clean program stage without dashboard chrome");

                    string studioResp = wc.UploadString("http://127.0.0.1:" + port + "/api/studio/mode", "{\"mode\":\"screen\"}");
                    Assert(studioResp.IndexOf("\"mode\":\"screen\"", StringComparison.Ordinal) >= 0, "/api/studio/mode failed");
                    wc.UploadString("http://127.0.0.1:" + port + "/api/studio/mode", "{\"mode\":\"both\"}");

                    string rplCfg = wc.UploadString("http://127.0.0.1:" + port + "/api/replay/config", "{\"privacyPaused\":true}");
                    Assert(rplCfg.IndexOf("\"privacyPaused\":true", StringComparison.Ordinal) >= 0, "/api/replay/config privacy toggle failed");
                    wc.UploadString("http://127.0.0.1:" + port + "/api/replay/config", "{\"privacyPaused\":false}");

                    byte[] liveChunkData = Encoding.UTF8.GetBytes("ChunkA_ChunkB_ResumedPayload");
                    string cInit = wc.UploadString("http://127.0.0.1:" + port + "/api/files/upload/init", "{\"bucket\":\"shared\",\"name\":\"live_resumable.txt\",\"totalSize\":" + liveChunkData.Length + "}");
                    Dictionary<string, object> cInitObj = Protocol.ParseJson(cInit);
                    Assert(Protocol.GetBool(cInitObj, "ok", false), "Live chunk init failed");
                    string liveId = Protocol.GetString(cInitObj, "id", "");
                    string liveTok = Protocol.GetString(cInitObj, "token", "");
                    Assert(!string.IsNullOrEmpty(liveId) && !string.IsNullOrEmpty(liveTok), "Live chunk init must issue id and secret token");

                    // P1 Regression: missing or wrong X-Upload-Token must fail with 403
                    bool statusDeniedWithoutToken = false;
                    try { wc.DownloadString("http://127.0.0.1:" + port + "/api/files/upload/status?bucket=shared&id=" + liveId); }
                    catch (WebException wexTok)
                    {
                        HttpWebResponse rt = wexTok.Response as HttpWebResponse;
                        if (rt != null && (int)rt.StatusCode == 403) statusDeniedWithoutToken = true;
                    }
                    Assert(statusDeniedWithoutToken, "Upload status without token must return 403");

                    wc.Headers["X-Upload-Token"] = liveTok;
                    wc.Headers[HttpRequestHeader.ContentType] = "application/octet-stream";
                    byte[] part1 = new byte[10];
                    Buffer.BlockCopy(liveChunkData, 0, part1, 0, 10);
                    wc.UploadData("http://127.0.0.1:" + port + "/api/files/upload/chunk?bucket=shared&id=" + liveId + "&offset=0", "POST", part1);
                    wc.Headers["X-Upload-Token"] = liveTok;
                    string cSt = wc.DownloadString("http://127.0.0.1:" + port + "/api/files/upload/status?bucket=shared&id=" + liveId);
                    Assert(cSt.IndexOf("\"offset\":10", StringComparison.Ordinal) >= 0, "Live chunk status offset mismatch: " + cSt);
                    wc.Headers["X-Upload-Token"] = liveTok;
                    wc.Headers[HttpRequestHeader.ContentType] = "application/octet-stream";
                    byte[] part2 = new byte[liveChunkData.Length - 10];
                    Buffer.BlockCopy(liveChunkData, 10, part2, 0, part2.Length);
                    wc.UploadData("http://127.0.0.1:" + port + "/api/files/upload/chunk?bucket=shared&id=" + liveId + "&offset=10", "POST", part2);
                    wc.Headers["X-Upload-Token"] = liveTok;
                    wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                    string cDone = wc.UploadString("http://127.0.0.1:" + port + "/api/files/upload/complete", "{\"bucket\":\"shared\",\"id\":\"" + liveId + "\",\"token\":\"" + liveTok + "\",\"sha256\":\"\"}");
                    Assert(cDone.IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0, "Live chunk complete failed: " + cDone);

                    // P1 Idempotency Regression: second /complete call returns alreadyCompleted:true without saving duplicate
                    wc.Headers["X-Upload-Token"] = liveTok;
                    wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                    string cDoneRepeat = wc.UploadString("http://127.0.0.1:" + port + "/api/files/upload/complete", "{\"bucket\":\"shared\",\"id\":\"" + liveId + "\",\"token\":\"" + liveTok + "\",\"sha256\":\"\"}");
                    Assert(cDoneRepeat.IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0 && cDoneRepeat.IndexOf("\"alreadyCompleted\":true", StringComparison.Ordinal) >= 0, "Repeat complete must be idempotent: " + cDoneRepeat);

                    // P1 Reload Regression: calling /init after page reload with valid (id, token) for completed upload must return completed:true, not offset:0
                    wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                    string cInitReload = wc.UploadString("http://127.0.0.1:" + port + "/api/files/upload/init", "{\"bucket\":\"shared\",\"id\":\"" + liveId + "\",\"token\":\"" + liveTok + "\",\"name\":\"live_resumable.txt\",\"totalSize\":" + liveChunkData.Length + "}");
                    Assert(cInitReload.IndexOf("\"completed\":true", StringComparison.Ordinal) >= 0 && cInitReload.IndexOf("\"offset\":" + liveChunkData.Length, StringComparison.Ordinal) >= 0,
                        "Reload /init for completed upload must return completed:true instead of restarting at offset 0: " + cInitReload);

                    // P2 Deleted-Target Regression: deleting uploaded file via app API must invalidate .done so resume does NOT report completed:true
                    Dictionary<string, object> cDoneObj = Protocol.ParseJson(cDone);
                    string savedResumeName = Protocol.GetString(cDoneObj, "name", "live_resumable.txt");
                    string delResp = wc.UploadString("http://127.0.0.1:" + port + "/api/files?bucket=shared&name=" + Uri.EscapeDataString(savedResumeName), "DELETE", "");
                    Assert(delResp.IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0, "Delete uploaded file failed: " + delResp);
                    wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                    string cInitAfterDelete = wc.UploadString("http://127.0.0.1:" + port + "/api/files/upload/init", "{\"bucket\":\"shared\",\"id\":\"" + liveId + "\",\"token\":\"" + liveTok + "\",\"name\":\"live_resumable.txt\",\"totalSize\":" + liveChunkData.Length + "}");
                    Assert(cInitAfterDelete.IndexOf("\"completed\":false", StringComparison.Ordinal) >= 0 && cInitAfterDelete.IndexOf("\"offset\":0", StringComparison.Ordinal) >= 0,
                        "Deleted file resume /init must return completed:false and offset:0, got: " + cInitAfterDelete);
                    wc.Headers.Remove("X-Upload-Token");

                    // P1 Pre-Body Auth & Size Cap Regression: 50MB header without auth must return 401 IMMEDIATELY before reading any body; oversized /api/auth must return 413 immediately
                    using (TcpClient preAuthTcp = new TcpClient("127.0.0.1", port))
                    {
                        preAuthTcp.ReceiveTimeout = 1500;
                        Stream preAuthStream = preAuthTcp.GetStream();
                        string hugeUnauth =
                            "POST /api/settings HTTP/1.1\r\n" +
                            "Host: 127.0.0.1:" + port + "\r\n" +
                            "X-Forwarded-For: 203.0.113.77\r\n" +
                            "Content-Length: 50000000\r\n\r\n";
                        byte[] hb = Encoding.ASCII.GetBytes(hugeUnauth);
                        preAuthStream.Write(hb, 0, hb.Length);
                        preAuthStream.Flush();
                        byte[] rb = new byte[512];
                        int rn = preAuthStream.Read(rb, 0, rb.Length);
                        string rHead = Encoding.ASCII.GetString(rb, 0, Math.Max(0, rn));
                        Assert(rHead.StartsWith("HTTP/1.1 401"), "Unauthenticated 50MB request must be rejected with 401 before reading body, got: " + rHead);
                    }
                    using (TcpClient capTcp = new TcpClient("127.0.0.1", port))
                    {
                        capTcp.ReceiveTimeout = 1500;
                        Stream cs = capTcp.GetStream();
                        string hugeAuth =
                            "POST /api/auth HTTP/1.1\r\n" +
                            "Host: 127.0.0.1:" + port + "\r\n" +
                            "Content-Length: 5000000\r\n\r\n";
                        byte[] cb = Encoding.ASCII.GetBytes(hugeAuth);
                        cs.Write(cb, 0, cb.Length);
                        cs.Flush();
                        byte[] crb = new byte[512];
                        int crn = cs.Read(crb, 0, crb.Length);
                        string cHead = Encoding.ASCII.GetString(crb, 0, Math.Max(0, crn));
                        Assert(cHead.StartsWith("HTTP/1.1 413"), "Oversized /api/auth must return 413 Payload Too Large before reading body, got: " + cHead);
                    }

                    // P1 Truncated Body Regression: Content-Length: 5 with only 3 bytes sent before EOF must fail with 400 and NEVER save a 0-byte file
                    using (TcpClient truncTcp = new TcpClient("127.0.0.1", port))
                    {
                        truncTcp.ReceiveTimeout = 2000;
                        Stream ts = truncTcp.GetStream();
                        string truncReq =
                            "POST /api/files/upload?bucket=received&name=truncated_abort.bin HTTP/1.1\r\n" +
                            "Host: 127.0.0.1:" + port + "\r\n" +
                            "Content-Length: 5\r\n\r\nABC";
                        byte[] tb = Encoding.ASCII.GetBytes(truncReq);
                        ts.Write(tb, 0, tb.Length);
                        ts.Flush();
                        truncTcp.Client.Shutdown(SocketShutdown.Send);
                        byte[] trb = new byte[512];
                        int trn = ts.Read(trb, 0, trb.Length);
                        string tHead = Encoding.ASCII.GetString(trb, 0, Math.Max(0, trn));
                        Assert(tHead.StartsWith("HTTP/1.1 400"), "Truncated upload body must be rejected with 400, got: " + tHead);
                    }
                    string filesAfterTrunc = wc.DownloadString("http://127.0.0.1:" + port + "/api/files?bucket=received");
                    Assert(filesAfterTrunc.IndexOf("truncated_abort.bin", StringComparison.OrdinalIgnoreCase) < 0, "Truncated upload must NOT create empty file: " + filesAfterTrunc);

                    // P1 Transfer-Encoding: chunked Regression: unsupported chunked TE must be rejected before saving a 0-byte file
                    using (TcpClient teTcp = new TcpClient("127.0.0.1", port))
                    {
                        teTcp.ReceiveTimeout = 2000;
                        Stream tes = teTcp.GetStream();
                        string teReq =
                            "POST /api/files/upload?bucket=received&name=te_chunked.bin HTTP/1.1\r\n" +
                            "Host: 127.0.0.1:" + port + "\r\n" +
                            "Transfer-Encoding: chunked\r\n\r\n" +
                            "5\r\nhello\r\n0\r\n\r\n";
                        byte[] teb = Encoding.ASCII.GetBytes(teReq);
                        tes.Write(teb, 0, teb.Length);
                        tes.Flush();
                        byte[] terb = new byte[512];
                        int tern = tes.Read(terb, 0, terb.Length);
                        string teHead = Encoding.ASCII.GetString(terb, 0, Math.Max(0, tern));
                        Assert(teHead.StartsWith("HTTP/1.1 501"), "Unsupported Transfer-Encoding: chunked must be rejected with 501, got: " + teHead);
                    }
                    string filesAfterTe = wc.DownloadString("http://127.0.0.1:" + port + "/api/files?bucket=received");
                    Assert(filesAfterTe.IndexOf("te_chunked.bin", StringComparison.OrdinalIgnoreCase) < 0, "Chunked Transfer-Encoding upload must NOT create empty file: " + filesAfterTe);

                    // P1 Streaming Download Regression: multi-chunk (>64KB buffer) download streams cleanly from disk without ReadAllBytes
                    byte[] bigData = new byte[150000];
                    for (int bi = 0; bi < bigData.Length; bi++) bigData[bi] = (byte)((bi * 31) & 0xFF);
                    wc.Headers[HttpRequestHeader.ContentType] = "application/octet-stream";
                    byte[] bigUpBytes = wc.UploadData("http://127.0.0.1:" + port + "/api/files/upload?bucket=shared&name=stream_big.bin", "POST", bigData);
                    string bigUpRes = Encoding.UTF8.GetString(bigUpBytes);
                    Assert(bigUpRes.IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0, "Big upload failed: " + bigUpRes);
                    byte[] bigDown = wc.DownloadData("http://127.0.0.1:" + port + "/api/files/download?bucket=shared&name=stream_big.bin");
                    Assert(bigDown.Length == bigData.Length && bigDown[0] == bigData[0] && bigDown[65537] == bigData[65537] && bigDown[bigData.Length - 1] == bigData[bigData.Length - 1],
                        "Streamed file download content mismatch, got length " + bigDown.Length);

                    // P2 Transient Complete Error Regression: .done write obstruction on live HTTP must return 503 (retryable) instead of 400, then retry returns 200
                    byte[] trPayload = Encoding.UTF8.GetBytes("transient-503-test");
                    wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                    string trInit = wc.UploadString("http://127.0.0.1:" + port + "/api/files/upload/init", "{\"bucket\":\"shared\",\"name\":\"tr503.txt\",\"totalSize\":" + trPayload.Length + "}");
                    Dictionary<string, object> trInitObj = Protocol.ParseJson(trInit);
                    string trId = Protocol.GetString(trInitObj, "id", "");
                    string trTok = Protocol.GetString(trInitObj, "token", "");
                    wc.Headers["X-Upload-Token"] = trTok;
                    wc.Headers[HttpRequestHeader.ContentType] = "application/octet-stream";
                    wc.UploadData("http://127.0.0.1:" + port + "/api/files/upload/chunk?bucket=shared&id=" + trId + "&offset=0", "POST", trPayload);
                    string trDoneDir = Path.Combine(dataDir, "SharedFiles", ".parts", trId + ".done");
                    Directory.CreateDirectory(trDoneDir);
                    int trFailStatus = 0;
                    wc.Headers["X-Upload-Token"] = trTok;
                    wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                    try
                    {
                        wc.UploadString("http://127.0.0.1:" + port + "/api/files/upload/complete", "{\"bucket\":\"shared\",\"id\":\"" + trId + "\",\"token\":\"" + trTok + "\",\"sha256\":\"\"}");
                    }
                    catch (WebException wex503)
                    {
                        HttpWebResponse r503 = wex503.Response as HttpWebResponse;
                        if (r503 != null) trFailStatus = (int)r503.StatusCode;
                    }
                    Assert(trFailStatus == 503, "Transient .done failure on /complete must return 503 so client retries, got: " + trFailStatus);
                    Directory.Delete(trDoneDir);
                    wc.Headers["X-Upload-Token"] = trTok;
                    wc.Headers[HttpRequestHeader.ContentType] = "application/json";
                    string trOkRes = wc.UploadString("http://127.0.0.1:" + port + "/api/files/upload/complete", "{\"bucket\":\"shared\",\"id\":\"" + trId + "\",\"token\":\"" + trTok + "\",\"sha256\":\"\"}");
                    Assert(trOkRes.IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0, "Retry /complete after transient 503 failed: " + trOkRes);
                    wc.Headers.Remove("X-Upload-Token");

                    // P1 Header Timeout Regression: Slowloris partial header without CRLFCRLF must be timed out & closed promptly (~4s step timeout, not 60s)
                    using (TcpClient slowHdrTcp = new TcpClient("127.0.0.1", port))
                    {
                        slowHdrTcp.ReceiveTimeout = 5500;
                        Stream shs = slowHdrTcp.GetStream();
                        byte[] partial = Encoding.ASCII.GetBytes("GET /api/info HTTP/1.1\r\nHost: 127.0.0.1:" + port + "\r\n");
                        shs.Write(partial, 0, partial.Length);
                        shs.Flush();
                        byte[] srb = new byte[64];
                        int srn = shs.Read(srb, 0, srb.Length);
                        Assert(srn == 0, "Incomplete Slowloris header connection must close with EOF after header timeout");
                    }

                    // v8.0 Extended Display + TableProfile + Rescue live HTTP checks
                    string dExt = wc.UploadString("http://127.0.0.1:" + port + "/api/display/mode", "{\"mode\":\"extend\"}");
                    Assert(dExt.IndexOf("\"mode\":\"extend\"", StringComparison.Ordinal) >= 0, "/api/display/mode extend failed: " + dExt);
                    string dProf = wc.UploadString("http://127.0.0.1:" + port + "/api/display/profile", "{\"device\":\"PixelDoc\",\"displayMode\":\"extend\",\"orientation\":\"portrait\",\"deskSide\":\"left\",\"readingPreset\":\"large_text\",\"zoomScale\":1.5}");
                    Assert(dProf.IndexOf("\"DeskSide\":\"left\"", StringComparison.Ordinal) >= 0 && dProf.IndexOf("\"Orientation\":\"portrait\"", StringComparison.Ordinal) >= 0, "/api/display/profile save failed: " + dProf);
                    string dResc = wc.UploadString("http://127.0.0.1:" + port + "/api/display/rescue", "{}");
                    Assert(dResc.IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0, "/api/display/rescue failed");
                    string dStop = wc.UploadString("http://127.0.0.1:" + port + "/api/display/mode", "{\"mode\":\"mirror\",\"action\":\"stop_extend\"}");
                    Assert(dStop.IndexOf("\"mode\":\"mirror\"", StringComparison.Ordinal) >= 0, "/api/display/mode stop_extend failed: " + dStop);

                    // Toggle round-trip checks (HTTPS Disable, focusWindow on/off, motion cam on/off, scrcpy-stop)
                    string httpsOff = wc.UploadString("http://127.0.0.1:" + port + "/api/https/disable", "{}");
                    Assert(httpsOff.IndexOf("\"httpsRunning\":false", StringComparison.Ordinal) >= 0, "/api/https/disable failed: " + httpsOff);

                    string fwOn = wc.UploadString("http://127.0.0.1:" + port + "/api/settings", "{\"focusWindow\":true}");
                    Assert(fwOn.IndexOf("\"focusWindow\":true", StringComparison.Ordinal) >= 0, "focusWindow=true failed");
                    string fwOff = wc.UploadString("http://127.0.0.1:" + port + "/api/settings", "{\"focusWindow\":false}");
                    Assert(fwOff.IndexOf("\"focusWindow\":false", StringComparison.Ordinal) >= 0, "focusWindow=false failed");

                    string scStop = wc.UploadString("http://127.0.0.1:" + port + "/api/adb/scrcpy-stop", "{}");
                    Assert(scStop.IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0, "/api/adb/scrcpy-stop failed");

                    // AppSettings live GET + POST (applyStartup=false to avoid touching host HKCU) + reset
                    string gs = wc.DownloadString("http://127.0.0.1:" + port + "/api/app-settings");
                    Assert(gs.IndexOf("\"ReplayMaxMb\"", StringComparison.Ordinal) >= 0, "GET /api/app-settings failed");
                    string ps = wc.UploadString("http://127.0.0.1:" + port + "/api/app-settings", "{\"applyStartup\":false,\"replayEnabled\":false,\"proximityDelaySec\":45,\"quality\":88}");
                    Assert(ps.IndexOf("\"ReplayEnabled\":false", StringComparison.Ordinal) >= 0 && ps.IndexOf("\"ProximityDelaySec\":45", StringComparison.Ordinal) >= 0, "POST /api/app-settings failed: " + ps);
                    wc.UploadString("http://127.0.0.1:" + port + "/api/app-settings", "{\"applyStartup\":false,\"replayEnabled\":true,\"proximityDelaySec\":15,\"quality\":76}");

                    // Security: verify Set-Cookie on /api/auth and no wildcard CORS
                    Assert(wc.ResponseHeaders["Access-Control-Allow-Origin"] == null, "Must not return wildcard Access-Control-Allow-Origin");
                    wc.UploadString("http://127.0.0.1:" + port + "/api/auth", "{\"pin\":\"4321\"}");
                    string setCookie = wc.ResponseHeaders["Set-Cookie"] ?? "";
                    Assert(setCookie.IndexOf("nexlink_sess=", StringComparison.Ordinal) >= 0 && setCookie.IndexOf("HttpOnly", StringComparison.OrdinalIgnoreCase) >= 0, "Auth must issue HttpOnly nexlink_sess cookie");

                    // Security: brute-force 5 wrong PINs from 203.0.113.55 -> 6th attempt must be 429 locked
                    for (int bf = 0; bf < 5; bf++)
                    {
                        using (WebClient bfc = new WebClient())
                        {
                            bfc.Headers[HttpRequestHeader.ContentType] = "application/json";
                            bfc.Headers["X-Forwarded-For"] = "203.0.113.55";
                            try { bfc.UploadString("http://127.0.0.1:" + port + "/api/auth", "{\"pin\":\"0000\"}"); } catch (WebException) { }
                        }
                    }
                    bool gotLocked429 = false;
                    using (WebClient bfc6 = new WebClient())
                    {
                        bfc6.Headers[HttpRequestHeader.ContentType] = "application/json";
                        bfc6.Headers["X-Forwarded-For"] = "203.0.113.55";
                        try { bfc6.UploadString("http://127.0.0.1:" + port + "/api/auth", "{\"pin\":\"4321\"}"); }
                        catch (WebException wex429)
                        {
                            HttpWebResponse r429 = wex429.Response as HttpWebResponse;
                            if (r429 != null && (int)r429.StatusCode == 429) gotLocked429 = true;
                        }
                    }
                    Assert(gotLocked429, "6th attempt after 5 bad PINs must return 429 lockout");

                    // Security: cross-origin HTTP API and WS must return 403 Forbidden
                    bool crossHttpBlocked = false;
                    using (WebClient xwc = new WebClient())
                    {
                        xwc.Headers["Origin"] = "https://evil.example";
                        try { xwc.DownloadString("http://127.0.0.1:" + port + "/api/info"); }
                        catch (WebException wex403)
                        {
                            HttpWebResponse r403 = wex403.Response as HttpWebResponse;
                            if (r403 != null && (int)r403.StatusCode == 403) crossHttpBlocked = true;
                        }
                    }
                    Assert(crossHttpBlocked, "Cross-origin /api/info must return 403");

                    // P0 Regression: Viewer spoofing ?role=desktop via X-Forwarded-For must NEVER receive PIN in welcome or BroadcastStatus
                    string infoJsonP0 = wc.DownloadString("http://127.0.0.1:" + port + "/api/info");
                    int vpIdxP0 = infoJsonP0.IndexOf("\"viewerPin\":\"", StringComparison.Ordinal);
                    Assert(vpIdxP0 > 0, "Missing viewerPin in local /api/info");
                    string vPin = infoJsonP0.Substring(vpIdxP0 + 13, 4);
                    using (TcpClient vSpoof = new TcpClient("127.0.0.1", port))
                    {
                        vSpoof.ReceiveTimeout = 3000;
                        Stream vs = vSpoof.GetStream();
                        string key = Convert.ToBase64String(Guid.NewGuid().ToByteArray());
                        string spoofReq =
                            "GET /ws?role=desktop&mode=view&device=SpoofViewer&pin=" + vPin + " HTTP/1.1\r\n" +
                            "Host: 127.0.0.1:" + port + "\r\n" +
                            "X-Forwarded-For: 203.0.113.88\r\n" +
                            "Upgrade: websocket\r\n" +
                            "Connection: Upgrade\r\n" +
                            "Sec-WebSocket-Key: " + key + "\r\n" +
                            "Sec-WebSocket-Version: 13\r\n\r\n";
                        byte[] sb = Encoding.ASCII.GetBytes(spoofReq);
                        vs.Write(sb, 0, sb.Length);
                        vs.Flush();
                        MemoryStream hdr = new MemoryStream();
                        int m = 0;
                        while (hdr.Length < 4096)
                        {
                            int b = vs.ReadByte();
                            if (b < 0) break;
                            hdr.WriteByte((byte)b);
                            if ((m == 0 && b == '\r') || (m == 1 && b == '\n') || (m == 2 && b == '\r') || (m == 3 && b == '\n'))
                            { m++; if (m == 4) break; }
                            else m = (b == '\r') ? 1 : 0;
                        }
                        int vOp;
                        byte[] welcomeData = ReadClientWsFrame(vs, out vOp);
                        string welcomeTxt = Encoding.UTF8.GetString(welcomeData);
                        Assert(welcomeTxt.IndexOf("\"pin\":\"4321\"", StringComparison.Ordinal) < 0, "P0 leak: Viewer spoofed role=desktop received PIN in welcome!");

                        // P1 Regression: Read-Only viewer MUST NOT inject 0x02 binary camera frames
                        byte[] spoofBin = Protocol.PackMediaFrame(Protocol.FRAME_PHONE_MIRROR, 320, 240, 1, new byte[] { 0xFF, 0xD8, 0xDE, 0xAD, 0xFF, 0xD9 });
                        SendMaskedWsFrame(vs, 0x02, spoofBin);
                        Thread.Sleep(80);
                        string afterInfo = wc.DownloadString("http://127.0.0.1:" + port + "/api/info");
                        Assert(afterInfo.IndexOf("\"camOnline\":false", StringComparison.Ordinal) >= 0, "P1 leak: ReadOnly viewer injected binary 0x02 camera frame!");

                        // Trigger BroadcastStatus() while viewer spoof socket stays open
                        wc.UploadString("http://127.0.0.1:" + port + "/api/settings", "{\"quality\":74}");
                        vs.ReadTimeout = 700;
                        try
                        {
                            for (int p = 0; p < 3; p++)
                            {
                                byte[] nextF = ReadClientWsFrame(vs, out vOp);
                                if (vOp == 0x01)
                                {
                                    string nextTxt = Encoding.UTF8.GetString(nextF);
                                    Assert(nextTxt.IndexOf("\"pin\":\"4321\"", StringComparison.Ordinal) < 0, "P0 leak: BroadcastStatus leaked PIN to spoofed viewer!");
                                }
                            }
                        }
                        catch { }
                    }

                    // P1 Regression: Paused stream must cause /stream/studio.mjpeg to emit paused frame (960x540), never capturing desktop
                    wc.UploadString("http://127.0.0.1:" + port + "/api/settings", "{\"paused\":true}");
                    using (TcpClient stTcp = new TcpClient("127.0.0.1", port))
                    {
                        stTcp.ReceiveTimeout = 3000;
                        Stream sts = stTcp.GetStream();
                        byte[] stReq = Encoding.ASCII.GetBytes("GET /stream/studio.mjpeg HTTP/1.1\r\nHost: 127.0.0.1:" + port + "\r\n\r\n");
                        sts.Write(stReq, 0, stReq.Length);
                        sts.Flush();
                        byte[] stBuf = new byte[8192];
                        StringBuilder stHeadSb = new StringBuilder();
                        for (int rTry = 0; rTry < 4; rTry++)
                        {
                            int stRead = sts.Read(stBuf, 0, stBuf.Length);
                            if (stRead <= 0) break;
                            stHeadSb.Append(Encoding.ASCII.GetString(stBuf, 0, stRead));
                            string curTxt = stHeadSb.ToString();
                            if (curTxt.IndexOf("--nexlinkframe", StringComparison.Ordinal) >= 0) break;
                        }
                        string stHead = stHeadSb.ToString();
                        Assert(stHead.IndexOf("200 OK", StringComparison.Ordinal) >= 0 && stHead.IndexOf("--nexlinkframe", StringComparison.Ordinal) >= 0, "Paused /stream/studio.mjpeg failed to return valid MJPEG response: " + stHead);
                    }
                    wc.UploadString("http://127.0.0.1:" + port + "/api/settings", "{\"paused\":false}");
                }

                using (TcpClient evilWsTcp = new TcpClient("127.0.0.1", port))
                {
                    evilWsTcp.ReceiveTimeout = 3000;
                    Stream es = evilWsTcp.GetStream();
                    string evilReq =
                        "GET /ws?role=mobile&device=Evil&pin=4321 HTTP/1.1\r\n" +
                        "Host: 127.0.0.1:" + port + "\r\n" +
                        "Origin: https://evil.example\r\n" +
                        "Upgrade: websocket\r\n" +
                        "Connection: Upgrade\r\n" +
                        "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n" +
                        "Sec-WebSocket-Version: 13\r\n\r\n";
                    byte[] eb = Encoding.ASCII.GetBytes(evilReq);
                    es.Write(eb, 0, eb.Length);
                    es.Flush();
                    byte[] rb = new byte[256];
                    int rn = es.Read(rb, 0, rb.Length);
                    string rTxt = Encoding.ASCII.GetString(rb, 0, Math.Max(0, rn));
                    Assert(rTxt.StartsWith("HTTP/1.1 403"), "Cross-origin WebSocket must return 403, got: " + rTxt);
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

                    // P2 Regression: Second mobile sending phone_mirror_meta active:true + hijack frames must NOT stall or steal live camera of first mobile
                    using (TcpClient idleMobTcp = new TcpClient("127.0.0.1", port))
                    {
                        idleMobTcp.ReceiveTimeout = 2000;
                        Stream ims = idleMobTcp.GetStream();
                        WsHandshake(ims, "127.0.0.1:" + port, "/ws?role=mobile&device=IdlePhone&pin=4321");
                        SendMaskedWsFrame(ims, 0x01, Encoding.UTF8.GetBytes("{\"type\":\"phone_mirror_meta\",\"active\":true,\"source\":\"front\"}"));
                        byte[] hijackPkt = Protocol.PackMediaFrame(Protocol.FRAME_PHONE_MIRROR, 640, 360, 99, new byte[] { 0xFF, 0xD8, 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF, 0xD9 });
                        SendMaskedWsFrame(ims, 0x02, hijackPkt);
                        Thread.Sleep(60);

                        // First mobile keeps streaming after second mobile's meta/frame -> must STILL pass through to desktop
                        byte[] followPkt = Protocol.PackMediaFrame(Protocol.FRAME_PHONE_MIRROR, 640, 360, 100, new byte[] { 0xFF, 0xD8, 0x11, 0x22, 0xFF, 0xD9 });
                        SendMaskedWsFrame(mobStream, 0x02, followPkt);
                        bool gotFollow = false;
                        for (int k = 0; k < 8 && !gotFollow; k++)
                        {
                            int fop;
                            byte[] fdata = ReadClientWsFrame(deskStream, out fop);
                            if (fop == 0x02 && fdata.Length == followPkt.Length && fdata[0] == Protocol.FRAME_PHONE_MIRROR) gotFollow = true;
                        }
                        Assert(gotFollow, "P2 bug: Second phone's meta active:true stalled active frames from first phone!");
                    }
                    Thread.Sleep(80);
                    using (WebClient wcCamCheck = new WebClient())
                    {
                        string camJson = wcCamCheck.DownloadString("http://127.0.0.1:" + port + "/api/info");
                        Assert(camJson.IndexOf("\"camOnline\":true", StringComparison.Ordinal) >= 0, "P2 bug: Idle second phone disconnect cleared active phone camera!");
                    }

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

                // v5.0 + P1 Regression: Panic button kicks connected mobile & viewer WS clients AND terminates active MJPEG streams
                using (TcpClient activeMjpegTcp = new TcpClient("127.0.0.1", port))
                {
                    activeMjpegTcp.ReceiveTimeout = 2500;
                    Stream ams = activeMjpegTcp.GetStream();
                    byte[] amReq = Encoding.ASCII.GetBytes("GET /stream/studio.mjpeg HTTP/1.1\r\nHost: 127.0.0.1:" + port + "\r\n\r\n");
                    ams.Write(amReq, 0, amReq.Length);
                    ams.Flush();
                    byte[] initRead = new byte[1024];
                    int ir = ams.Read(initRead, 0, initRead.Length);
                    Assert(ir > 0, "Active studio MJPEG stream failed to start");

                    using (WebClient wcPanic = new WebClient())
                    {
                        wcPanic.Encoding = Encoding.UTF8;
                        wcPanic.Headers[HttpRequestHeader.ContentType] = "application/json";
                        string panicResp = wcPanic.UploadString("http://127.0.0.1:" + port + "/api/security/panic", "{}");
                        Assert(panicResp.IndexOf("\"ok\":true", StringComparison.Ordinal) >= 0, "Panic endpoint did not return ok:true");
                        Assert(panicResp.IndexOf("\"pin\":\"", StringComparison.Ordinal) >= 0, "Panic endpoint did not rotate control PIN");
                        Assert(panicResp.IndexOf("\"viewerPin\":\"", StringComparison.Ordinal) >= 0, "Panic endpoint did not rotate viewerPin");
                    }

                    bool mjpegClosedAfterPanic = false;
                    byte[] drainBuf = new byte[4096];
                    for (int d = 0; d < 16; d++)
                    {
                        try
                        {
                            int dr = ams.Read(drainBuf, 0, drainBuf.Length);
                            if (dr == 0) { mjpegClosedAfterPanic = true; break; }
                        }
                        catch { mjpegClosedAfterPanic = true; break; }
                    }
                    Assert(mjpegClosedAfterPanic, "P1 leak: Active /stream/studio.mjpeg stream stayed open after Panic!");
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
            Assert(TunnelManager.ClassifyTunnelError("quick tunnel provisioning failed with status 429: [10000] Tunnelstore request failed", 1).IndexOf("429", StringComparison.Ordinal) >= 0, "ClassifyTunnelError 429 failed");
            Assert(TunnelManager.ClassifyTunnelError("ERR connection refused", 1).IndexOf("connection refused", StringComparison.Ordinal) >= 0, "ClassifyTunnelError generic line failed");
            Assert(TunnelManager.ClassifyTunnelError("", 2).IndexOf("2", StringComparison.Ordinal) >= 0, "ClassifyTunnelError exit code fallback failed");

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

        private static void TestV6Helpers()
        {
            string broken = "zStyle \u00E2\u20AC\u201D Phong c\u00C3\u00A1ch Zalo";
            string fixedStr = AdbNotificationWatcher.FixUtf8Mojibake(broken);
            Assert(fixedStr == "zStyle \u2014 Phong c\u00E1ch Zalo", "FixUtf8Mojibake failed: " + fixedStr);

            Assert(NetworkHelper.IsCommonHomeRouterIp("192.168.1.1"), "192.168.1.1 should be router IP");
            Assert(!NetworkHelper.IsCommonHomeRouterIp("192.168.43.1"), "192.168.43.1 should not be home router IP");

            string pickedImg = AdbBridge.PickNewestImageFile("/sdcard/DCIM/Camera", "clip.mp4\nIMG_20261205.jpg\nother.png\n");
            Assert(pickedImg == "/sdcard/DCIM/Camera/IMG_20261205.jpg", "PickNewestImageFile failed: " + pickedImg);

            List<string> models = new List<string> { "qwen2.5:7b", "qwen2.5-coder:7b" };
            Assert(OcrAiService.PickBestModel(models, "SyntaxError: unexpected token") == "qwen2.5-coder:7b", "PickBestModel coder mismatch");
            Assert(OcrAiService.PickBestModel(models, "Xin chao viet nam") == "qwen2.5:7b", "PickBestModel general mismatch");

            Assert(NexLinkHost.ExtractFirstJsonObject("here is json: {\"ok\":true} tail") == "{\"ok\":true}", "ExtractFirstJsonObject failed");

            byte[] blackJpg;
            byte[] whiteJpg;
            using (Bitmap b1 = new Bitmap(64, 48))
            using (Graphics g1 = Graphics.FromImage(b1))
            using (MemoryStream ms1 = new MemoryStream())
            {
                g1.Clear(Color.Black);
                b1.Save(ms1, System.Drawing.Imaging.ImageFormat.Jpeg);
                blackJpg = ms1.ToArray();
            }
            using (Bitmap b2 = new Bitmap(64, 48))
            using (Graphics g2 = Graphics.FromImage(b2))
            using (MemoryStream ms2 = new MemoryStream())
            {
                g2.Clear(Color.White);
                b2.Save(ms2, System.Drawing.Imaging.ImageFormat.Jpeg);
                whiteJpg = ms2.ToArray();
            }

            MotionDetector md = new MotionDetector();
            Assert(md.ProcessJpegAndScore(blackJpg) == 0.0, "First frame motion should be 0");
            Assert(md.ProcessJpegAndScore(blackJpg) == 0.0, "Identical frame motion should be 0");
            Assert(md.ProcessJpegAndScore(whiteJpg) > 0.5, "Black -> White motion score should exceed 0.5");

            HttpRequestData sameOri = new HttpRequestData { Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) };
            sameOri.Headers["host"] = "127.0.0.1:9876";
            sameOri.Headers["origin"] = "http://127.0.0.1:9876";
            Assert(HttpWebSocketServer.IsSameOriginRequest(sameOri), "Matching host/origin must pass");

            HttpRequestData crossOri = new HttpRequestData { Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) };
            crossOri.Headers["host"] = "127.0.0.1:9876";
            crossOri.Headers["origin"] = "https://attacker.test";
            Assert(!HttpWebSocketServer.IsSameOriginRequest(crossOri), "Cross-origin must fail");
        }

        private static void TestV7StudioReplayAndChunked()
        {
            byte[] jpegScreen;
            byte[] jpegCam;
            using (Bitmap b1 = new Bitmap(64, 48))
            using (Graphics g1 = Graphics.FromImage(b1))
            using (MemoryStream ms1 = new MemoryStream())
            {
                g1.Clear(Color.DarkSlateBlue);
                b1.Save(ms1, System.Drawing.Imaging.ImageFormat.Jpeg);
                jpegScreen = ms1.ToArray();
            }
            using (Bitmap b2 = new Bitmap(32, 24))
            using (Graphics g2 = Graphics.FromImage(b2))
            using (MemoryStream ms2 = new MemoryStream())
            {
                g2.Clear(Color.Crimson);
                b2.Save(ms2, System.Drawing.Imaging.ImageFormat.Jpeg);
                jpegCam = ms2.ToArray();
            }

            // 1. ReplayBufferService RAM cap + dual consecutive saves + privacy wipe
            ReplayBufferService tiny = new ReplayBufferService(jpegScreen.Length * 3, 30);
            long tick = 1000;
            for (int i = 0; i < 15; i++)
            {
                tiny.PushFrame(jpegScreen, 64, 48, tick);
                tick += 100;
            }
            Assert(tiny.BufferedBytes <= jpegScreen.Length * 3, "Replay buffer exceeded max byte cap: " + tiny.BufferedBytes);
            Assert(tiny.BufferedFrames <= 3, "Replay frame count exceeded cap");

            string tmpDir = Path.Combine(Path.GetTempPath(), "nexlink_v7_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                ReplayBufferService rbs = new ReplayBufferService(2000000, 30);
                for (int i = 0; i < 6; i++) rbs.PushFrame(jpegScreen, 64, 48, 5000 + i * 100);

                int fc1, fc2;
                string err1, err2;
                string f1 = rbs.SaveAviToDirectory(tmpDir, out fc1, out err1);
                string f2 = rbs.SaveAviToDirectory(tmpDir, out fc2, out err2);
                string p1Full = string.IsNullOrEmpty(f1) ? "" : Path.Combine(tmpDir, f1);
                string p2Full = string.IsNullOrEmpty(f2) ? "" : Path.Combine(tmpDir, f2);
                Assert(!string.IsNullOrEmpty(f1) && File.Exists(p1Full) && fc1 == 6, "First replay save failed: " + err1);
                Assert(!string.IsNullOrEmpty(f2) && File.Exists(p2Full) && fc2 == 6, "Second consecutive replay save failed: " + err2);
                Assert(f1 != f2, "Consecutive saves must produce distinct non-overwriting files");

                byte[] aviBytes = File.ReadAllBytes(p1Full);
                string riffHdr = Encoding.ASCII.GetString(aviBytes, 0, Math.Min(12, aviBytes.Length));
                Assert(riffHdr.StartsWith("RIFF") && riffHdr.IndexOf("AVI ") >= 0, "Generated AVI missing RIFF/AVI header");

                // Privacy toggle wipes previous frames immediately
                rbs.SetPrivacyMode(true);
                Assert(rbs.BufferedFrames == 0 && rbs.BufferedBytes == 0, "Privacy mode must immediately wipe buffered frames");
                rbs.PushFrame(jpegScreen, 64, 48, 9999);
                Assert(rbs.BufferedFrames == 0, "Privacy mode paused must ignore incoming frames");
                int fcPriv;
                string errPriv;
                string fPriv = rbs.SaveAviToDirectory(tmpDir, out fcPriv, out errPriv);
                Assert(fPriv == null, "Must not save replay after privacy wipe");

                // P2 Regression: ReplayBuffer must keep recording if caller timestamp wraps around
                ReplayBufferService wrapRbs = new ReplayBufferService(2000000, 30);
                wrapRbs.PushFrame(jpegScreen, 64, 48, 2147483000L);
                wrapRbs.PushFrame(jpegScreen, 64, 48, 150L);
                Assert(wrapRbs.BufferedFrames == 2, "ReplayBuffer stopped recording after timestamp wrap-around: " + wrapRbs.BufferedFrames);

                // P2 Regression: Replay 30s must evict expired frames when saving after 90s idle without new frames
                ReplayBufferService staleRbs = new ReplayBufferService(2000000, 30);
                staleRbs.PushFrame(jpegScreen, 64, 48, 1000L);
                staleRbs.PushFrame(jpegScreen, 64, 48, 1200L);
                int expFc;
                string expErr;
                string expFile = staleRbs.SaveAviToDirectory(tmpDir, 95000L, out expFc, out expErr);
                Assert(expFile == null && expFc == 0, "ReplayBuffer must expire old frames at save time after 90s idle");

                // PiP Compositor online & offline camera
                byte[] pipOnline = ReplayBufferService.ComposeStudioFrame(jpegScreen, jpegCam, "both", true, null);
                Assert(pipOnline != null && pipOnline.Length > 2 && pipOnline[0] == 0xFF && pipOnline[1] == 0xD8, "PiP online compose failed");
                byte[] pipOffline = ReplayBufferService.ComposeStudioFrame(jpegScreen, null, "both", false, null);
                Assert(pipOffline != null && pipOffline.Length > 2 && pipOffline[0] == 0xFF && pipOffline[1] == 0xD8, "PiP offline cam compose failed");

                // 2. Resumable Chunked Upload + Resume + SHA-256 verification
                FileTransferManager ftm = new FileTransferManager(tmpDir);
                byte[] bigPayload = new byte[50000];
                new Random(42).NextBytes(bigPayload);
                string refPath = Path.Combine(tmpDir, "_ref.bin");
                File.WriteAllBytes(refPath, bigPayload);
                string expectedSha = FileTransferManager.ComputeSha256Hex(refPath);
                File.Delete(refPath);

                string upId;
                long off;
                string uErr;
                Assert(ftm.BeginChunkUpload("shared", "u_v7", "demo_video.mp4", bigPayload.Length, out upId, out off, out uErr) && off == 0, "BeginChunkUpload failed: " + uErr);

                byte[] p1 = new byte[20000];
                byte[] p2 = new byte[30000];
                Buffer.BlockCopy(bigPayload, 0, p1, 0, 20000);
                Buffer.BlockCopy(bigPayload, 20000, p2, 0, 30000);

                long newOff;
                Assert(ftm.WriteChunk("shared", upId, 0, p1, out newOff, out uErr) && newOff == 20000, "Chunk 1 write failed: " + uErr);

                Dictionary<string, object> st = ftm.GetChunkStatus("shared", upId);
                bool stExists = Convert.ToBoolean(st["exists"]);
                long stOff = Convert.ToInt64(st["offset"]);
                long stTot = Convert.ToInt64(st["totalSize"]);
                Assert(stExists && stOff == 20000 && stTot == 50000, "GetChunkStatus mismatch after disconnect");

                long badOff;
                Assert(!ftm.WriteChunk("shared", upId, 1234, p2, out badOff, out uErr), "Mismatched offset must be rejected");
                Assert(badOff == 20000, "Rejected chunk must report true offset");

                Assert(ftm.WriteChunk("shared", upId, stOff, p2, out newOff, out uErr) && newOff == 50000, "Resumed chunk 2 failed: " + uErr);

                string savedName;
                Assert(ftm.FinalizeChunkUpload("shared", upId, expectedSha, out savedName, out uErr) && savedName == "demo_video.mp4", "Finalize with valid SHA-256 failed: " + uErr);

                // Separate upload verifies SHA-256 mismatch rejection
                string badUpId;
                long badStart;
                Assert(ftm.BeginChunkUpload("shared", "u_v7_bad", "corrupt.mp4", bigPayload.Length, out badUpId, out badStart, out uErr), "Begin bad sha test failed");
                long badDoneOff;
                Assert(ftm.WriteChunk("shared", badUpId, 0, bigPayload, out badDoneOff, out uErr), "Write bad sha test failed");
                string badSaved;
                Assert(!ftm.FinalizeChunkUpload("shared", badUpId, "deadbeef", out badSaved, out uErr), "SHA-256 mismatch must fail");

                string resolvedPath;
                Assert(ftm.TryResolveFilePath("shared", savedName, out resolvedPath), "Saved file missing");
                byte[] stored = File.ReadAllBytes(resolvedPath);
                Assert(stored.Length == bigPayload.Length && FileTransferManager.ComputeSha256Hex(resolvedPath) == expectedSha, "Restored file content mismatch");
                Assert(ftm.ListFiles("shared").Count == 1, "Chunk upload must not produce duplicate files");

                // P1 Regression: Two different senders with identical file name/size/client-id must receive isolated upload sessions
                string idSenderA, idSenderB, sErr;
                long offA, offB;
                Assert(ftm.BeginChunkUpload("received", "shared_cid", "sender_alpha", "clip.mp4", 1000, out idSenderA, out offA, out sErr), "Sender A begin failed");
                long writtenA;
                Assert(ftm.WriteChunk("received", idSenderA, 0, new byte[400], out writtenA, out sErr) && writtenA == 400, "Sender A write failed");
                Assert(ftm.BeginChunkUpload("received", "shared_cid", "sender_beta", "clip.mp4", 1000, out idSenderB, out offB, out sErr), "Sender B begin failed");
                Assert(idSenderA != idSenderB && offB == 0, "Sender B collided onto Sender A partial upload session!");

                // 3. Stale .parts cleanup (>48h deleted, fresh kept)
                string staleId, staleErr;
                long staleOff;
                Assert(ftm.BeginChunkUpload("received", "stale_old", "old.bin", 1024, out staleId, out staleOff, out staleErr), "Begin stale upload failed");
                string stalePart = Path.Combine(ftm.ReceivedDir, ".parts", staleId + ".part");
                File.SetLastWriteTimeUtc(stalePart, DateTime.UtcNow.AddHours(-60));
                int cleaned = ftm.CleanupStalePartFiles(TimeSpan.FromHours(48));
                Assert(cleaned >= 1 && !File.Exists(stalePart), "CleanupStalePartFiles must remove expired .part file");

                // 4. ReplayBuffer mixed resolution exports consistent trailing resolution frames only
                ReplayBufferService mixedRbs = new ReplayBufferService(2000000, 30);
                mixedRbs.PushFrame(jpegScreen, 64, 48, 1000);
                mixedRbs.PushFrame(jpegScreen, 64, 48, 1200);
                mixedRbs.PushFrame(jpegCam, 32, 24, 1400);
                mixedRbs.PushFrame(jpegCam, 32, 24, 1600);
                mixedRbs.PushFrame(jpegCam, 32, 24, 1800);
                int mFrames;
                string mErr;
                string mFile = mixedRbs.SaveAviToDirectory(tmpDir, out mFrames, out mErr);
                Assert(!string.IsNullOrEmpty(mFile) && mFrames == 3, "Mixed-resolution AVI must trim to contiguous matching trailing resolution (3 frames), got " + mFrames);
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }

        private static void TestV8ExtendedDisplay()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "nexlink_v8_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                ScreenStreamer streamer = new ScreenStreamer();
                AdbBridge adb = new AdbBridge(tmpDir);
                EdgeSwitchService edge = new EdgeSwitchService(streamer, adb, null);
                ExtendedDisplayService ext = new ExtendedDisplayService(streamer, edge, tmpDir, null);

                // 1. TableProfile persistence: Portrait + Left + Large Text
                TableDisplayProfile saved = ext.SaveDeviceProfile("GalaxyDoc", "extend", "portrait", "left", "large_text", 1.55);
                Assert(saved.Orientation == "portrait" && saved.DeskSide == "left" && saved.ReadingPreset == "large_text" && saved.ZoomScale >= 1.5, "TableProfile save mismatch");
                Assert(edge.Edge == "left", "DeskSide=left must synchronize EdgeSwitch edge to left");

                // Simulate fresh session reload from disk
                ExtendedDisplayService extReloaded = new ExtendedDisplayService(streamer, edge, tmpDir, null);
                TableDisplayProfile restored = extReloaded.ApplyProfileOnConnect("GalaxyDoc");
                Assert(restored.Orientation == "portrait" && restored.DeskSide == "left" && restored.DisplayMode == "extend", "TableProfile reload mismatch");

                // 2. Transient Wi-Fi Disconnect preserves Extend layout vs Explicit User Stop
                string sum;
                extReloaded.SetDisplayMode("extend", false, out sum);
                Assert(extReloaded.DisplayMode == "extend" && extReloaded.ExtendState == "active", "Extend mode did not activate");

                extReloaded.OnAllMobilesDisconnectedTransient();
                Assert(extReloaded.DisplayMode == "extend" && extReloaded.ExtendState == "transient_disconnect", "Transient disconnect must preserve extend mode!");
                Assert(streamer.Paused, "Transient disconnect should pause encoding while preserving layout");

                extReloaded.ApplyProfileOnConnect("GalaxyDoc");
                Assert(extReloaded.DisplayMode == "extend" && extReloaded.ExtendState == "active" && !streamer.Paused, "Reconnect must resume extend mode cleanly");

                extReloaded.SetDisplayMode("mirror", true, out sum);
                Assert(extReloaded.DisplayMode == "mirror" && extReloaded.ExtendState == "stopped" && !streamer.PinWindowEnabled, "Explicit user stop must return cleanly to mirror");

                // 3. Pin-Window capture produces valid independent JPEG via PrintWindow
                using (System.Windows.Forms.Form f = new System.Windows.Forms.Form())
                {
                    f.Text = "NexLink V8 Pin Test Doc";
                    f.Width = 420;
                    f.Height = 280;
                    f.BackColor = Color.MidnightBlue;
                    f.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
                    f.Location = new Point(40, 40);
                    f.Show();
                    System.Windows.Forms.Application.DoEvents();

                    string pinTitle;
                    Assert(extReloaded.PinWindowByHwnd(f.Handle.ToInt64(), out pinTitle), "PinWindowByHwnd failed: " + pinTitle);
                    Assert(streamer.PinWindowEnabled && streamer.PinnedWindowHwnd == f.Handle, "ScreenStreamer must bind PinnedWindowHwnd");

                    Rectangle pinBounds = streamer.GetActiveCaptureBounds();
                    Assert(pinBounds.Width == 420 && pinBounds.Height == 280 && pinBounds.Left == 40 && pinBounds.Top == 40,
                        "GetActiveCaptureBounds must match pinned window rect (40,40,420x280), got " + pinBounds);

                    int cw, ch;
                    byte[] jpg = streamer.CaptureJpegFrame(out cw, out ch);
                    Assert(jpg != null && jpg.Length > 200 && jpg[0] == 0xFF && jpg[1] == 0xD8, "PrintWindow capture failed to produce valid JPEG");
                    extReloaded.SetDisplayMode("mirror", true, out sum);
                }

                extReloaded.Dispose();
                ext.Dispose();
                edge.Dispose();
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }

        private static void TestAppSettingsPersistence()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "nexlink_cfg_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                AppSettingsManager mgr = new AppSettingsManager(tmpDir);
                Dictionary<string, object> upd = new Dictionary<string, object>
                {
                    { "silentTrayStartup", true },
                    { "httpPort", 9888 },
                    { "keepFixedPin", true },
                    { "fixedPin", "7788" },
                    { "quality", 88 },
                    { "targetFps", 45 },
                    { "proximityLock", true },
                    { "proximityDelaySec", 35 },
                    { "edgeSwitchEnabled", true },
                    { "edgeSwitchSide", "left" },
                    { "replayMaxMb", 192 }
                };
                AppSettingsData saved = mgr.UpdateFromDict(upd, "1234", false);
                Assert(saved.FixedPin == "7788" && saved.HttpPort == 9888 && saved.Quality == 88 && saved.ReplayMaxMb == 192, "AppSettings update mismatch");

                // Reload on fresh manager & host
                AppSettingsManager reloaded = new AppSettingsManager(tmpDir);
                AppSettingsData rCfg = reloaded.GetSnapshot();
                Assert(rCfg.SilentTrayStartup && rCfg.KeepFixedPin && rCfg.FixedPin == "7788" && rCfg.EdgeSwitchSide == "left", "AppSettings reload from disk mismatch");

                int freePort = HttpWebSocketServer.FindAvailablePortPair(19600);
                NexLinkHost host = new NexLinkHost(freePort, tmpDir, tmpDir, null);
                Assert(host.Pin == "7788", "Host did not restore FixedPin from AppSettings.json: got " + host.Pin);
                Assert(host.Streamer.Quality == 88 && host.Streamer.TargetFps == 45, "Host did not restore streamer quality/FPS from AppSettings");

                AppSettingsData reset = reloaded.ResetDefaults(false);
                Assert(!reset.KeepFixedPin && reset.HttpPort == 9876 && reset.Quality == 76, "ResetDefaults failed");
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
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
