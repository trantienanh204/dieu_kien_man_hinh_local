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
                Check(!(bool)((Dictionary<string, object>)procVoice.Invoke(host, new object[] { "đừng tắt máy", true, null }))["ok"], "voice-blocks-leading-negation");
                Check(!(bool)((Dictionary<string, object>)procVoice.Invoke(host, new object[] { "tôi không muốn tắt máy", true, null }))["ok"], "voice-blocks-negated-power");

                // Cert snapshot key present
                Check(host.BuildStatusSnapshot(true).ContainsKey("httpsCertFingerprint"), "snapshot-cert-fingerprint-present");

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
            }
            finally { try { Directory.Delete(ftTmp, true); } catch { } }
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
