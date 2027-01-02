using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using NexLink.Core;
using NexLink.Net;

namespace NexLink.Tests
{
    public static class Program
    {
        private static int _passed;
        private static int _failed;

        private static void Check(bool cond, string name, string detail = "")
        {
            if (cond)
            {
                _passed++;
                Console.WriteLine("[PASS] " + name);
            }
            else
            {
                _failed++;
                Console.WriteLine("[FAIL] " + name + (string.IsNullOrEmpty(detail) ? "" : " -> " + detail));
            }
        }

        private static HttpRequestData MkReq(string method, string path, string ip, string host, string pin = null, string cookie = null, bool isHttps = false, string sfs = null)
        {
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (host != null)
            {
                headers["host"] = host;
                headers["origin"] = (isHttps ? "https://" : "http://") + host;
            }
            if (cookie != null) headers["cookie"] = cookie;
            if (sfs != null) headers["sec-fetch-site"] = sfs;
            var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (pin != null) query["pin"] = pin;
            return new HttpRequestData
            {
                Method = method,
                Path = path,
                RawUrl = path + (pin != null ? "?pin=" + pin : ""),
                RemoteIp = ip,
                IsLocal = (ip == "127.0.0.1" || ip == "::1"),
                IsHttps = isHttps,
                Headers = headers,
                Query = query,
                Body = new byte[0]
            };
        }

        private static void TestSameOrigin()
        {
            Check(HttpWebSocketServer.IsSameOriginRequest(MkReq("GET", "/", "127.0.0.1", "127.0.0.1:9876", null, null, false, "same-origin")), "origin-http-same");
            var diffPort = MkReq("GET", "/", "127.0.0.1", "127.0.0.1:9876", null, null, false, "same-site");
            diffPort.Headers["origin"] = "http://127.0.0.1:3000";
            Check(!HttpWebSocketServer.IsSameOriginRequest(diffPort), "origin-localhost-diff-port-blocked");
            Check(HttpWebSocketServer.IsSameOriginRequest(MkReq("GET", "/", "192.168.1.5", "192.168.1.1:9877", null, null, true, "same-origin")), "origin-https-same");
            var schemeMismatch = MkReq("GET", "/", "192.168.1.5", "192.168.1.1:9877", null, null, true, "same-site");
            schemeMismatch.Headers["origin"] = "http://192.168.1.1:9877";
            Check(!HttpWebSocketServer.IsSameOriginRequest(schemeMismatch), "origin-scheme-mismatch-blocked");
            var tunnelReq = MkReq("GET", "/", "127.0.0.1", "abc.trycloudflare.com", null, null, false, "same-origin");
            tunnelReq.Headers["origin"] = "https://abc.trycloudflare.com";
            Check(HttpWebSocketServer.IsSameOriginRequest(tunnelReq), "origin-tunnel-default-port");
            Check(HttpWebSocketServer.IsSameOriginRequest(MkReq("GET", "/", "::1", "[::1]:9876", null, null, false, "same-origin")), "origin-ipv6-same");
            var ipv6Diff = MkReq("GET", "/", "::1", "[::1]:9876", null, null, false, "same-site");
            ipv6Diff.Headers["origin"] = "http://[::1]:8888";
            Check(!HttpWebSocketServer.IsSameOriginRequest(ipv6Diff), "origin-ipv6-diff-port-blocked");
        }

        private static void TestHttpServer()
        {
            var srv = new HttpWebSocketServer(29880);
            srv.OnHttpRequest = delegate(HttpRequestData req)
            {
                string bad = req.Query.ContainsKey("bad") ? req.Query["bad"] : "";
                return HttpResponseData.Text(200, "path=" + req.Path + "|bad=" + bad + "|body=" + req.Body.Length, "text/plain");
            };
            srv.Start();
            try
            {
                using (var wc = new WebClient())
                {
                    string q = wc.DownloadString("http://127.0.0.1:29880/test?bad=%ZZ");
                    Check(q == "path=/test|bad=%ZZ|body=0", "http-malformed-query-safe", q);
                    string p = wc.UploadString("http://127.0.0.1:29880/post", "POST", "hello-world");
                    Check(p == "path=/post|bad=|body=11", "http-buffered-post", p);
                }
                using (var tcp = new TcpClient("127.0.0.1", 29880))
                using (var ns = tcp.GetStream())
                {
                    byte[] raw = Encoding.ASCII.GetBytes("POST /pipe HTTP/1.1\r\nHost: 127.0.0.1:29880\r\nContent-Length: 11\r\n\r\n0123456789X");
                    ns.Write(raw, 0, raw.Length);
                    ns.Flush();
                    using (var sr = new StreamReader(ns, Encoding.UTF8))
                    {
                        string resp = sr.ReadToEnd();
                        Check(resp.Contains("path=/pipe") && resp.Contains("body=11"), "http-pipelined-header-body");
                    }
                }
            }
            finally { srv.Stop(); }
        }

        private static void TestAuthAndRoutes()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "nexlink_tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                var host = new NexLinkHost(39880, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "web"), tmp, null);
                var preCheck = typeof(NexLinkHost).GetMethod("PreCheckHttp", BindingFlags.NonPublic | BindingFlags.Instance);
                var handleHttp = typeof(NexLinkHost).GetMethod("HandleHttp", BindingFlags.NonPublic | BindingFlags.Instance);
                var quickVoice = typeof(NexLinkHost).GetMethod("TryQuickVoiceActions", BindingFlags.NonPublic | BindingFlags.Instance);
                var procVoice = typeof(NexLinkHost).GetMethod("ProcessVoiceIntent", BindingFlags.NonPublic | BindingFlags.Instance);

                Check(host.Pin.Length == 6, "pin-6-digits");
                Check(!NexLinkHost.IsTrueLocal(MkReq("GET", "/api/app-settings", "127.0.0.1", "evil.example:39880")), "dns-rebinding-blocked");
                Check(!host.IsAuthorized(MkReq("GET", "/api/app-settings", "127.0.0.1", "127.0.0.1:39880")), "usb-loopback-without-admin-cookie-blocked");

                var boot = MkReq("GET", "/desktop", "127.0.0.1", "127.0.0.1:39880");
                boot.Query["admin"] = host.AdminToken;
                var bootResp = (HttpResponseData)handleHttp.Invoke(host, new object[] { boot });
                Check(bootResp.StatusCode == 302 && bootResp.ExtraHeaders["Set-Cookie"].Contains("nexlink_admin="), "admin-bootstrap-302-cookie");
                Check(host.IsAuthorized(MkReq("GET", "/api/app-settings", "127.0.0.1", "127.0.0.1:39880", null, "nexlink_admin=" + host.AdminToken)), "admin-cookie-authorized");

                // Default-deny admin route enforcement
                var remoteDel = MkReq("DELETE", "/api/files", "192.168.1.50", "192.168.1.1:39880", host.Pin);
                var delResp = (HttpResponseData)handleHttp.Invoke(host, new object[] { remoteDel });
                Check(delResp.StatusCode == 403, "remote-delete-denied-403", "status=" + delResp.StatusCode);

                var remoteUnknownAdmin = MkReq("POST", "/api/some/future-admin-route", "192.168.1.50", "192.168.1.1:39880", host.Pin);
                var unkResp = (HttpResponseData)handleHttp.Invoke(host, new object[] { remoteUnknownAdmin });
                Check(unkResp.StatusCode == 403, "default-deny-future-route-403", "status=" + unkResp.StatusCode);

                // MJPEG brute-force rate limit
                for (int i = 0; i < 5; i++)
                {
                    object[] p = new object[] { MkReq("GET", "/stream/phone.mjpeg", "192.168.1.99", "192.168.1.1:39880", "000000"), 0, null };
                    Check(!(bool)preCheck.Invoke(host, p) && ((HttpResponseData)p[2]).StatusCode == 401, "mjpeg-bad-" + (i + 1));
                }
                object[] p6 = new object[] { MkReq("GET", "/stream/phone.mjpeg", "192.168.1.99", "192.168.1.1:39880", "000000"), 0, null };
                Check(!(bool)preCheck.Invoke(host, p6) && ((HttpResponseData)p6[2]).StatusCode == 429, "mjpeg-6th-429");

                // HTTPS Secure cookie + empty-PIN cookie reload
                var authReq = MkReq("POST", "/api/auth", "192.168.1.50", "192.168.1.1:39881", null, null, true);
                authReq.Body = Encoding.UTF8.GetBytes("{\"pin\":\"" + host.Pin + "\"}");
                var authResp = (HttpResponseData)handleHttp.Invoke(host, new object[] { authReq });
                string setCookie = authResp.ExtraHeaders["Set-Cookie"];
                Check(authResp.StatusCode == 200 && setCookie.Contains("Secure") && setCookie.Contains("HttpOnly") && setCookie.Contains("SameSite=Strict"), "https-secure-cookie");

                var reloadReq = MkReq("POST", "/api/auth", "192.168.1.50", "192.168.1.1:39881", null, setCookie.Split(';')[0], true);
                reloadReq.Body = Encoding.UTF8.GetBytes("{\"pin\":\"\"}");
                var reloadResp = (HttpResponseData)handleHttp.Invoke(host, new object[] { reloadReq });
                Check(reloadResp.StatusCode == 200 && Encoding.UTF8.GetString(reloadResp.Body).Contains("\"ok\":true"), "cookie-only-reload-auth");

                // Voice strict matching & negation
                Check((string)quickVoice.Invoke(host, new object[] { "tìm tài liệu về Google Sheets" }) == "", "voice-ignores-google-substring");
                Check(!(bool)((Dictionary<string, object>)procVoice.Invoke(host, new object[] { "đừng tắt máy", true, "", "ws_a", null }))["ok"], "voice-blocks-leading-negation");
                Check(!(bool)((Dictionary<string, object>)procVoice.Invoke(host, new object[] { "tôi không muốn tắt máy", true, "", "ws_a", null }))["ok"], "voice-blocks-negated-power");

                // Cert snapshot key present
                Check(host.BuildStatusSnapshot(true).ContainsKey("httpsCertFingerprint"), "snapshot-cert-fingerprint-present");

                // Every key in AllowedAiKeyCombos resolves in InputInjector (catches WIN+PRINT typos)
                FieldInfo allowedField = typeof(NexLinkHost).GetField("AllowedAiKeyCombos", BindingFlags.NonPublic | BindingFlags.Static);
                var allowedCombos = (HashSet<string>)allowedField.GetValue(null);
                bool allKeysValid = allowedCombos != null && allowedCombos.Count > 0;
                foreach (string combo in allowedCombos)
                {
                    foreach (string part in combo.Split('+'))
                    {
                        ushort vk;
                        if (!InputInjector.TryResolveKey(part.Trim(), out vk))
                        {
                            allKeysValid = false;
                            Console.WriteLine("  Unresolved key token: " + part + " in " + combo);
                        }
                    }
                }
                Check(allKeysValid, "all-ai-key-combos-resolvable");

                // pendingId: single-use, owner-bound, rejects expired, never re-calls AI on invalid/missing pendingId
                MethodInfo storePending = typeof(NexLinkHost).GetMethod("StorePendingAi", BindingFlags.NonPublic | BindingFlags.Instance);
                MethodInfo takePending = typeof(NexLinkHost).GetMethod("TakePendingAi", BindingFlags.NonPublic | BindingFlags.Instance);
                var sampleAct = new Dictionary<string, object> { { "summary", "test" }, { "keyCombo", "MEDIA_PLAY_PAUSE" } };
                string pid1 = (string)storePending.Invoke(host, new object[] { "ws_a", sampleAct });
                Check(takePending.Invoke(host, new object[] { pid1, "ws_b" }) == null, "pending-ai-wrong-owner-rejected");
                Check(takePending.Invoke(host, new object[] { pid1, "ws_a" }) == null, "pending-ai-consumed-on-invalid-owner");

                string pid2 = (string)storePending.Invoke(host, new object[] { "ws_a", sampleAct });
                Check(takePending.Invoke(host, new object[] { pid2, "ws_a" }) != null, "pending-ai-valid-owner-taken");
                Check(takePending.Invoke(host, new object[] { pid2, "ws_a" }) == null, "pending-ai-single-use-enforced");

                string pidExp = (string)storePending.Invoke(host, new object[] { "ws_a", sampleAct });
                FieldInfo pendingField = typeof(NexLinkHost).GetField("_pendingAi", BindingFlags.NonPublic | BindingFlags.Instance);
                var pendingDict = (System.Collections.IDictionary)pendingField.GetValue(host);
                object entryObj = pendingDict[pidExp];
                entryObj.GetType().GetField("ExpiresUtc").SetValue(entryObj, DateTime.UtcNow.AddSeconds(-1));
                Check(takePending.Invoke(host, new object[] { pidExp, "ws_a" }) == null, "pending-ai-expired-rejected");

                var missingPidRes = (Dictionary<string, object>)procVoice.Invoke(host, new object[] { "mở notepad", true, "bad_id", "ws_a", null });
                Check(!(bool)missingPidRes["ok"], "voice-confirm-bad-pending-id-no-ai-rerun");

                var noPidNonPower = (Dictionary<string, object>)procVoice.Invoke(host, new object[] { "mở notepad", true, "", "ws_a", null });
                Check(!(bool)noPidNonPower["ok"], "voice-confirm-missing-pending-id-no-ai-rerun");

                // Global lockout: valid session stays usable & can reload with pin=""; fake cookie & PIN guess get 429
                string validCookie = setCookie.Split(';')[0];
                MethodInfo recFail = typeof(NexLinkHost).GetMethod("RecordAuthFailure", BindingFlags.NonPublic | BindingFlags.Instance);
                for (int i = 0; i < 30; i++)
                {
                    recFail.Invoke(host, new object[] { "10.0.0." + i });
                }

                object[] glApiValid = new object[] { MkReq("GET", "/api/info", "192.168.1.50", "192.168.1.1:39881", null, validCookie, true), 0, null };
                Check((bool)preCheck.Invoke(host, glApiValid), "global-lockout-valid-session-api-allowed");

                object[] glStreamValid = new object[] { MkReq("GET", "/stream/phone.mjpeg", "192.168.1.50", "192.168.1.1:39881", null, validCookie, true), 0, null };
                Check((bool)preCheck.Invoke(host, glStreamValid), "global-lockout-valid-session-stream-allowed");

                var glReloadPre = MkReq("POST", "/api/auth", "192.168.1.50", "192.168.1.1:39881", null, validCookie, true);
                glReloadPre.Body = Encoding.UTF8.GetBytes("{\"pin\":\"\"}");
                object[] glReloadArgs = new object[] { glReloadPre, 0, null };
                Check((bool)preCheck.Invoke(host, glReloadArgs), "global-lockout-valid-cookie-auth-precheck-allowed");
                var glReloadResp = (HttpResponseData)handleHttp.Invoke(host, new object[] { glReloadPre });
                Check(glReloadResp.StatusCode == 200 && Encoding.UTF8.GetString(glReloadResp.Body).Contains("\"ok\":true"), "global-lockout-valid-cookie-reload-ok");

                var glGuess = MkReq("POST", "/api/auth", "192.168.1.50", "192.168.1.1:39881", null, validCookie, true);
                glGuess.Body = Encoding.UTF8.GetBytes("{\"pin\":\"999999\"}");
                var glGuessResp = (HttpResponseData)handleHttp.Invoke(host, new object[] { glGuess });
                Check(glGuessResp.StatusCode == 429, "global-lockout-pin-guess-with-valid-cookie-429");

                object[] glFakeCookie = new object[] { MkReq("GET", "/api/info", "192.168.1.50", "192.168.1.1:39881", null, "nexlink_sess=deadbeef", true), 0, null };
                Check(!(bool)preCheck.Invoke(host, glFakeCookie) && ((HttpResponseData)glFakeCookie[2]).StatusCode == 429, "global-lockout-fake-cookie-429");

                // Viewer / cookie-only reload must NOT clear IP lockout (test on a fresh host without global lockout)
                string tmp2 = Path.Combine(Path.GetTempPath(), "nexlink_tests_vlock_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tmp2);
                try
                {
                    var host2 = new NexLinkHost(39882, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "web"), tmp2, null);
                    var pre2 = typeof(NexLinkHost).GetMethod("PreCheckHttp", BindingFlags.NonPublic | BindingFlags.Instance);
                    var handle2 = typeof(NexLinkHost).GetMethod("HandleHttp", BindingFlags.NonPublic | BindingFlags.Instance);
                    string viewerPin = (string)typeof(NexLinkHost).GetField("_viewerPin", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(host2);

                    var vLogin = MkReq("POST", "/api/auth", "192.168.1.77", "192.168.1.1:39883", null, null, true);
                    vLogin.Body = Encoding.UTF8.GetBytes("{\"pin\":\"" + viewerPin + "\",\"mode\":\"view\"}");
                    var vLoginResp = (HttpResponseData)handle2.Invoke(host2, new object[] { vLogin });
                    string vCookie = vLoginResp.ExtraHeaders["Set-Cookie"].Split(';')[0];

                    // 5 wrong Control PIN guesses lock IP 192.168.1.77
                    for (int i = 0; i < 5; i++)
                    {
                        var g = MkReq("POST", "/api/auth", "192.168.1.77", "192.168.1.1:39883", null, vCookie, true);
                        g.Body = Encoding.UTF8.GetBytes("{\"pin\":\"000000\"}");
                        var gr = (HttpResponseData)handle2.Invoke(host2, new object[] { g });
                        Check(gr.StatusCode == 401, "viewer-guess-" + (i + 1) + "-401");
                    }

                    // Viewer reloads with empty PIN + valid cookie -> allowed, must NOT clear IP lockout
                    var vReload = MkReq("POST", "/api/auth", "192.168.1.77", "192.168.1.1:39883", null, vCookie, true);
                    vReload.Body = Encoding.UTF8.GetBytes("{\"pin\":\"\",\"mode\":\"view\"}");
                    var vReloadResp = (HttpResponseData)handle2.Invoke(host2, new object[] { vReload });
                    Check(vReloadResp.StatusCode == 200, "viewer-reload-still-allowed-while-ip-locked");

                    // Re-login with viewer PIN must also NOT clear IP lockout (already 429)
                    var vReGuess = MkReq("POST", "/api/auth", "192.168.1.77", "192.168.1.1:39883", null, vCookie, true);
                    vReGuess.Body = Encoding.UTF8.GetBytes("{\"pin\":\"111111\"}");
                    var vReGuessResp = (HttpResponseData)handle2.Invoke(host2, new object[] { vReGuess });
                    Check(vReGuessResp.StatusCode == 429, "viewer-cookie-reload-did-not-clear-ip-lockout", "status=" + vReGuessResp.StatusCode);

                    host2.Stop();
                }
                finally { try { Directory.Delete(tmp2, true); } catch { } }

                host.Stop();
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        private static void TestCryptoAndIntegrity()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "nexlink_cert_tests_" + Guid.NewGuid().ToString("N"));
            try
            {
                string err;
                var c1 = CertHelper.EnsureSelfSignedCert(tmp, new[] { "192.168.1.10" }, out err);
                bool hasPwd = File.Exists(Path.Combine(tmp, "nexlink-lan.pwd"));
                if (c1 != null) c1.Dispose();
                var c2 = CertHelper.EnsureSelfSignedCert(tmp, new[] { "192.168.1.10" }, out err);
                Check(c1 != null && hasPwd && c2 != null, "cert-dpapi-roundtrip", err ?? "");
                if (c2 != null) c2.Dispose();
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }

            string digest = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
            string json = "{\"assets\":[{\"name\":\"scrcpy-win64-v3.1.zip\",\"digest\":\"sha256:" + digest + "\"}]}";
            Check(AdbBridge.ExtractSha256ForAsset(json, "scrcpy-win64-v3.1.zip") == digest, "scrcpy-digest-parse");
            Check(AdbBridge.ParseSha256FromSums(digest + " *scrcpy-win64-v3.1.zip", "scrcpy-win64-v3.1.zip") == digest, "scrcpy-sums-parse");
            Check(FileTransferManager.FixedTimeEquals("123456", "123456") && !FileTransferManager.FixedTimeEquals("123456", "123457"), "fixed-time-equals");

            MethodInfo verifyCf = typeof(TunnelManager).GetMethod("VerifyCloudflareSignature", BindingFlags.NonPublic | BindingFlags.Static);
            object[] args = new object[] { @"C:\Windows\System32\notepad.exe", "" };
            Check(verifyCf != null && !(bool)verifyCf.Invoke(null, args), "cloudflared-rejects-wrong-signer");

            // File traversal guard
            string ftTmp = Path.Combine(Path.GetTempPath(), "nexlink_ft_" + Guid.NewGuid().ToString("N"));
            try
            {
                var ft = new FileTransferManager(ftTmp);
                string resolved;
                Check(!ft.TryResolveFilePath("received", "..\\..\\Windows\\win.ini", out resolved), "path-traversal-blocked");

                // Received + Shared quota with in-flight reservations & fail-closed
                string errMsg;
                ft.FreeSpaceProviderForTest = delegate { return 10L * 1024 * 1024 * 1024; };
                Check(ft.CheckFreeSpace("received", 3L * 1024 * 1024 * 1024, out errMsg), "default-quota-allows-3gb-video", errMsg);
                ft.MaxReceivedTotalBytes = 100;
                ft.SaveFile("received", "a.bin", new byte[60]);
                Check(!ft.CheckFreeSpace("received", 50, out errMsg), "received-quota-enforced", errMsg);
                Check(!ft.CheckFreeSpace("shared", 50, out errMsg), "shared-quota-enforced", errMsg);
                ft.MaxReceivedTotalBytes = 1000;
                string upId1, upId2, upErr;
                long off1, off2;
                Check(ft.BeginChunkUpload("received", "u1", "s1", "f1.bin", 600, out upId1, out off1, out upErr), "chunk-upload-reserves-quota", upErr);
                Check(!ft.BeginChunkUpload("received", "u2", "s2", "f2.bin", 600, out upId2, out off2, out upErr), "second-concurrent-chunk-blocked-by-reservation", upErr);
                // Resuming with mixed-case bucket name "Received" must not double-count u1
                Check(ft.BeginChunkUpload("Received", "u1", "s1", "f1.bin", 600, out upId1, out off1, out upErr), "resume-mixed-case-bucket-ok", upErr);
                // Stale (>10 min) abandoned partial upload releases its quota reservation
                string stalePart = Path.Combine(ft.ReceivedDir, ".parts", "u1.part");
                File.SetLastWriteTimeUtc(stalePart, DateTime.UtcNow.AddMinutes(-11));
                Check(ft.BeginChunkUpload("received", "u3", "s3", "f3.bin", 600, out upId2, out off2, out upErr), "stale-upload-releases-quota", upErr);
                ft.MaxReceivedTotalBytes = 1024 * 1024;
                ft.FreeSpaceProviderForTest = delegate { throw new InvalidOperationException("boom"); };
                Check(!ft.CheckFreeSpace("received", 10, out errMsg), "check-free-space-fails-closed", errMsg);
            }
            finally { try { Directory.Delete(ftTmp, true); } catch { } }

            // ADB serial validation (USB, Wi-Fi IPv4, IPv6 brackets) & newline stripping
            Check(AdbBridge.IsValidSerial("emulator-5554") && AdbBridge.IsValidSerial("192.168.1.5:5555") && AdbBridge.IsValidSerial("[fe80::1]:5555"), "adb-valid-serials-accepted");
            Check(!AdbBridge.IsValidSerial("abc\" && whoami"), "adb-injection-serial-rejected");
            Check(!AdbBridge.EscapeAdbInputText("hi\r\nthere").Contains("\r") && !AdbBridge.EscapeAdbInputText("hi\r\nthere").Contains("\n"), "adb-escape-strips-crlf");

            // 4-digit fixed PIN auto-upgraded to 6 digits when starting tunnel, and NOT re-rotated on repeated settings saves
            string pinTmp = Path.Combine(Path.GetTempPath(), "nexlink_tpin_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(pinTmp);
            try
            {
                var h = new NexLinkHost(39886, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "web"), pinTmp, "1234");
                Check(h.Pin.Length == 4, "initial-4-digit-pin-loaded");

                // /api/tunnel/start with missing cloudflared must NOT rotate 4-digit PIN
                var emptyTunnel = new TunnelManager(pinTmp);
                var tunnelField = typeof(NexLinkHost).GetField("_tunnel", BindingFlags.NonPublic | BindingFlags.Instance);
                var origTunnel = tunnelField.GetValue(h);
                tunnelField.SetValue(h, emptyTunnel);
                try
                {
                    var handleStart = typeof(NexLinkHost).GetMethod("HandleHttp", BindingFlags.NonPublic | BindingFlags.Instance);
                    var startReq = MkReq("POST", "/api/tunnel/start", "127.0.0.1", "127.0.0.1:39886", null, "nexlink_admin=" + h.AdminToken);
                    var startResp = (HttpResponseData)handleStart.Invoke(h, new object[] { startReq });
                    Check(Encoding.UTF8.GetString(startResp.Body).Contains("\"ok\":false") && h.Pin == "1234", "tunnel-missing-exe-keeps-pin");
                }
                finally
                {
                    tunnelField.SetValue(h, origTunnel);
                }

                MethodInfo ensure6 = typeof(NexLinkHost).GetMethod("EnsureSixDigitPinForTunnel", BindingFlags.NonPublic | BindingFlags.Instance);
                bool rotated = (bool)ensure6.Invoke(h, null);
                string upgradedPin = h.Pin;
                Check(rotated && upgradedPin.Length == 6, "tunnel-upgrades-4-digit-pin-to-6", "len=" + upgradedPin.Length);

                // Simulate Tunnel running with KeepFixedPin=true & FixedPin="1234"; saving settings must NOT rotate PIN again
                var tunnelObj = typeof(NexLinkHost).GetField("_tunnel", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(h);
                var runningField = tunnelObj.GetType().GetField("_running", BindingFlags.NonPublic | BindingFlags.Instance);
                var procField = tunnelObj.GetType().GetField("_proc", BindingFlags.NonPublic | BindingFlags.Instance);
                runningField.SetValue(tunnelObj, true);
                procField.SetValue(tunnelObj, System.Diagnostics.Process.GetCurrentProcess());
                try
                {
                    MethodInfo applySettings = typeof(NexLinkHost).GetMethod("ApplySettingsSnapshot", BindingFlags.NonPublic | BindingFlags.Instance);
                    var cfg = new AppSettingsData { KeepFixedPin = true, FixedPin = "1234", PinRequired = true };
                    applySettings.Invoke(h, new object[] { cfg });
                    applySettings.Invoke(h, new object[] { cfg });
                    applySettings.Invoke(h, new object[] { cfg });
                    Check(h.Pin == upgradedPin, "tunnel-keeps-6-digit-pin-across-saves", "pin=" + h.Pin);
                }
                finally
                {
                    runningField.SetValue(tunnelObj, false);
                    procField.SetValue(tunnelObj, null);
                }

                // AI typeText > 500 chars rejected
                MethodInfo execAi = typeof(NexLinkHost).GetMethod("ExecuteValidatedAiAction", BindingFlags.NonPublic | BindingFlags.Instance);
                var tooLong = new Dictionary<string, object> { { "summary", "long" }, { "typeText", new string('a', 501) } };
                var longRes = (Dictionary<string, object>)execAi.Invoke(h, new object[] { tooLong });
                Check(!(bool)longRes["ok"], "ai-type-text-over-500-rejected");

                h.Stop();
            }
            finally { try { Directory.Delete(pinTmp, true); } catch { } }

            // Viewer WS frame > 64 KB rejected
            var wsClient = new WsClient { IsReadOnly = true, IsAuthenticated = true, NetStream = Stream.Null, WriteLock = new object() };
            MethodInfo readWs = typeof(HttpWebSocketServer).GetMethod("ReadWebSocketLoop", BindingFlags.NonPublic | BindingFlags.Instance);
            var srvField = typeof(HttpWebSocketServer).GetField("_running", BindingFlags.NonPublic | BindingFlags.Instance);
            var dummySrv = new HttpWebSocketServer(39887);
            srvField.SetValue(dummySrv, true);
            byte[] bigHeader = new byte[] { 0x82, 0x7E, 0x01, 0x00 }; // wait: 0x0100 = 256 bytes; use 127 + 65537
            bigHeader = new byte[] { 0x82, 0x7F, 0, 0, 0, 0, 0, 0x01, 0x00, 0x01 };
            using (var ms = new MemoryStream(bigHeader))
            {
                bool callbackFired = false;
                dummySrv.OnWsBinary = delegate { callbackFired = true; };
                readWs.Invoke(dummySrv, new object[] { wsClient, ms });
                Check(!callbackFired, "ws-viewer-frame-over-64kb-rejected");
            }
            byte[] negHeader = new byte[] { 0x82, 0x7F, 0x80, 0, 0, 0, 0, 0, 0, 0x01 };
            using (var msNeg = new MemoryStream(negHeader))
            {
                bool callbackFired = false;
                dummySrv.OnWsBinary = delegate { callbackFired = true; };
                readWs.Invoke(dummySrv, new object[] { wsClient, msNeg });
                Check(!callbackFired, "ws-negative-length-rejected");
            }

            // mobile.js download link no longer appends &pin=
            string mobileJs = File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "web", "mobile.js"));
            Check(!mobileJs.Contains("/api/files/download?bucket=shared&name=\" + encodeURIComponent(f.Name) + \"&pin="), "mobile-download-no-pin-query");
        }

        public static int Main()
        {
            TestSameOrigin();
            TestHttpServer();
            TestAuthAndRoutes();
            TestCryptoAndIntegrity();
            Console.WriteLine(string.Format("SUMMARY: {0} passed, {1} failed", _passed, _failed));
            return _failed == 0 ? 0 : 1;
        }
    }
}
