using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using NexLink.Core;

namespace NexLink.Ui
{
    public class TrayApp : ApplicationContext
    {
        private readonly NexLinkHost _host;
        private readonly NotifyIcon _trayIcon;
        private readonly string _dashboardUrl;

        public TrayApp(NexLinkHost host, string dashboardUrl)
        {
            _host = host;
            _dashboardUrl = dashboardUrl;

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Open NexLink Studio", null, delegate { OpenDashboard(_dashboardUrl); });
            menu.Items.Add("Copy Phone Pairing URL", null, delegate { CopyLanUrl(); });
            menu.Items.Add("Pin Shortcut to Desktop", null, delegate
            {
                string scPath, err;
                if (ShortcutHelper.CreateDesktopShortcut(out scPath, out err))
                {
                    _trayIcon.ShowBalloonTip(2000, "Desktop Shortcut Created", scPath, ToolTipIcon.Info);
                }
            });
            menu.Items.Add("Open Received Files", null, delegate
            {
                try { Process.Start("explorer.exe", _host.Files.ReceivedDir); } catch { }
            });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit NexLink", null, delegate
            {
                _trayIcon.Visible = false;
                _host.Stop();
                Application.Exit();
            });

            _trayIcon = new NotifyIcon();
            try { _trayIcon.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            if (_trayIcon.Icon == null) _trayIcon.Icon = CreateBrandIcon();
            _trayIcon.Text = "NexLink Studio - Phone <-> Laptop Hub";
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { OpenDashboard(_dashboardUrl); };
            _trayIcon.ShowBalloonTip(2500, "NexLink Studio Ready", "PIN: " + _host.Pin + " | Dashboard opened.", ToolTipIcon.Info);
        }

        private void CopyLanUrl()
        {
            List<NetAddressOption> addrs = NetworkHelper.GetLanAddresses();
            string ip = addrs.Count > 0 ? addrs[0].Ip : "127.0.0.1";
            string url = string.Format("http://{0}:{1}/mobile?pin={2}", ip, _host.HttpPort, _host.Pin);
            ClipboardBridge.SetText(url);
            _trayIcon.ShowBalloonTip(2000, "Pairing URL Copied", url, ToolTipIcon.Info);
        }

        public static void OpenDashboard(string url)
        {
            string[] edgeCandidates = new string[]
            {
                @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Microsoft\Edge\Application\msedge.exe"
            };
            for (int i = 0; i < edgeCandidates.Length; i++)
            {
                if (File.Exists(edgeCandidates[i]))
                {
                    try
                    {
                        Process.Start(edgeCandidates[i], "--app=\"" + url + "\" --window-size=1280,820");
                        return;
                    }
                    catch { }
                }
            }
            try { Process.Start(url); } catch { }
        }

        private static Icon CreateBrandIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (Brush bg = new LinearGradientBrush(new Rectangle(0, 0, 32, 32), Color.FromArgb(14, 165, 233), Color.FromArgb(139, 92, 246), 45f))
                    {
                        g.FillEllipse(bg, 1, 1, 30, 30);
                    }
                    using (Pen p = new Pen(Color.White, 2.5f))
                    {
                        g.DrawRectangle(p, 8, 8, 10, 14);
                        g.DrawLine(p, 18, 13, 25, 13);
                        g.DrawLine(p, 22, 10, 25, 13);
                        g.DrawLine(p, 22, 16, 25, 13);
                    }
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }
    }
}
