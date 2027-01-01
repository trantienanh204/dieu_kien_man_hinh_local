using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using NexLink.Core;
using NexLink.Net;
using NexLink.Ui;

namespace NexLink
{
    public static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        public static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            int port = 9876;
            bool noBrowser = false;
            bool noTray = false;
            string pin = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i] ?? "";
                if (a.StartsWith("--port=", StringComparison.OrdinalIgnoreCase))
                {
                    int p;
                    if (int.TryParse(a.Substring(7), out p) && p > 0 && p < 65535) port = p;
                }
                else if (string.Equals(a, "--no-browser", StringComparison.OrdinalIgnoreCase))
                {
                    noBrowser = true;
                }
                else if (string.Equals(a, "--no-tray", StringComparison.OrdinalIgnoreCase))
                {
                    noTray = true;
                }
                else if (a.StartsWith("--pin=", StringComparison.OrdinalIgnoreCase))
                {
                    string candidate = a.Substring(6).Trim();
                    if (Regex.IsMatch(candidate, "^[0-9]{4,8}$")) pin = candidate;
                    else Console.WriteLine("Ignoring invalid --pin value (must be 4-8 digits).");
                }
            }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string webDir = ResolveWebDir(baseDir);
            string dataDir = Path.Combine(baseDir, "data");

            Directory.CreateDirectory(dataDir);
            string lockPath = Path.Combine(dataDir, "instance.lock");
            FileStream lease;
            try
            {
                lease = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
            }
            catch (IOException ex)
            {
                if ((ex.HResult & 0xffff) != 32) throw;
                if (!noBrowser) OpenRunningDashboard(lockPath);
                return;
            }
            using (lease)
            {
                lease.SetLength(0);
                Run(args, port, pin, noBrowser, noTray, webDir, dataDir, lease);
            }
        }

        private static void OpenRunningDashboard(string path)
        {
            for (int attempt = 0; attempt < 30; attempt++)
            {
                try
                {
                    int port;
                    string token = "";
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var reader = new BinaryReader(fs, Encoding.UTF8))
                    {
                        port = reader.ReadInt32();
                        if (fs.Length > 4)
                        {
                            byte[] rest = new byte[Math.Min(128, (int)(fs.Length - 4))];
                            int n = fs.Read(rest, 0, rest.Length);
                            if (n > 0) token = Encoding.UTF8.GetString(rest, 0, n).Trim();
                        }
                    }
                    if (port > 0 && port < 65535 && IsExistingNexLinkAlive(port))
                    {
                        string url = string.IsNullOrEmpty(token)
                            ? ("http://127.0.0.1:" + port + "/desktop")
                            : ("http://127.0.0.1:" + port + "/desktop?admin=" + Uri.EscapeDataString(token));
                        TrayApp.OpenDashboard(url);
                        return;
                    }
                }
                catch (IOException) { }
                Thread.Sleep(150);
            }
            MessageBox.Show("NexLink đang khởi động hoặc chưa phản hồi. Hãy thử lại sau.", "NexLink Studio");
        }

        private static void Run(string[] args, int port, string pin, bool noBrowser, bool noTray, string webDir, string dataDir, FileStream lease)
        {
            AppSettingsManager preSettings = new AppSettingsManager(dataDir);
            AppSettingsData preCfg = preSettings.GetSnapshot();
            bool explicitPortArg = false;
            for (int i = 0; i < args.Length; i++)
            {
                if ((args[i] ?? "").StartsWith("--port=", StringComparison.OrdinalIgnoreCase)) explicitPortArg = true;
            }
            if (!explicitPortArg && preCfg.HttpPort > 1023 && preCfg.HttpPort <= 65530)
            {
                port = preCfg.HttpPort;
            }
            if (preCfg.SilentTrayStartup)
            {
                noBrowser = true;
            }
            if (string.IsNullOrEmpty(pin) && preCfg.KeepFixedPin && !string.IsNullOrEmpty(preCfg.FixedPin))
            {
                pin = preCfg.FixedPin;
            }

            if (!HttpWebSocketServer.IsPortAvailable(port))
            {
                if (IsExistingNexLinkAlive(port))
                {
                    string existingUrl = string.Format("http://127.0.0.1:{0}/desktop", port);
                    Console.WriteLine("NexLink Studio is already running at " + existingUrl);
                    if (!noBrowser)
                    {
                        TrayApp.OpenDashboard(existingUrl);
                    }
                    return;
                }
                int fallbackPort = HttpWebSocketServer.FindAvailablePortPair(port);
                Console.WriteLine(string.Format("Port {0} is busy; switching to free port {1}.", port, fallbackPort));
                port = fallbackPort;
            }

            NexLinkHost host = new NexLinkHost(port, webDir, dataDir, pin);

            string dashboardUrl = host.DashboardUrl;
            lease.Write(BitConverter.GetBytes(host.HttpPort), 0, 4);
            byte[] tokBytes = Encoding.UTF8.GetBytes(host.AdminToken);
            lease.Write(tokBytes, 0, tokBytes.Length);
            lease.Flush();
            List<NetAddressOption> addrs = NetworkHelper.GetLanAddresses();
            string lanIp = addrs.Count > 0 ? addrs[0].Ip : "127.0.0.1";

            Console.WriteLine("==========================================");
            Console.WriteLine("  NexLink Studio - Phone <-> Laptop Hub");
            Console.WriteLine("==========================================");
            Console.WriteLine("  Dashboard : " + dashboardUrl);
            Console.WriteLine("  Mobile    : http://" + lanIp + ":" + host.HttpPort + "/mobile?pin=" + host.Pin);
            Console.WriteLine("  PIN       : " + host.Pin);
            Console.WriteLine("  WebDir    : " + webDir);
            Console.WriteLine("==========================================");

            try
            {
                if (noTray)
                {
                    using (var quit = new ManualResetEvent(false))
                    {
                        host.ExitRequested = () => quit.Set();
                        Console.CancelKeyPress += delegate(object s, ConsoleCancelEventArgs e)
                        {
                            e.Cancel = true;
                            quit.Set();
                        };
                        host.Start();
                        if (!noBrowser) TrayApp.OpenDashboard(dashboardUrl);
                        quit.WaitOne();
                    }
                }
                else
                {
                    using (var tray = new TrayApp(host, dashboardUrl))
                    {
                        host.Start();
                        if (!noBrowser) TrayApp.OpenDashboard(dashboardUrl);
                        Application.Run(tray);
                    }
                }
            }
            finally
            {
                host.ExitRequested = null;
                host.Stop();
            }
        }

        private static bool IsExistingNexLinkAlive(int port)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(string.Format("http://127.0.0.1:{0}/api/health", port));
                req.Proxy = null;
                req.AllowAutoRedirect = false;
                req.Timeout = 800;
                req.ReadWriteTimeout = 800;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream()))
                {
                    string body = sr.ReadToEnd();
                    return body != null && body.IndexOf("machineName", StringComparison.Ordinal) >= 0;
                }
            }
            catch
            {
                return false;
            }
        }

        private static string ResolveWebDir(string baseDir)
        {
            string direct = Path.Combine(baseDir, "web");
            if (Directory.Exists(direct)) return direct;

            string parent = Path.GetFullPath(Path.Combine(baseDir, "..", "web"));
            if (Directory.Exists(parent)) return parent;

            return direct;
        }
    }
}
