using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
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
                    pin = a.Substring(6);
                }
            }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string webDir = ResolveWebDir(baseDir);
            string dataDir = Path.Combine(baseDir, "data");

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
            host.Start();

            string dashboardUrl = string.Format("http://127.0.0.1:{0}/desktop", host.HttpPort);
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

            if (!noBrowser)
            {
                TrayApp.OpenDashboard(dashboardUrl);
            }

            if (noTray)
            {
                ManualResetEvent quit = new ManualResetEvent(false);
                Console.CancelKeyPress += delegate(object s, ConsoleCancelEventArgs e)
                {
                    e.Cancel = true;
                    quit.Set();
                };
                quit.WaitOne();
                host.Stop();
                return;
            }

            Application.Run(new TrayApp(host, dashboardUrl));
        }

        private static bool IsExistingNexLinkAlive(int port)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(string.Format("http://127.0.0.1:{0}/api/info", port));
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
