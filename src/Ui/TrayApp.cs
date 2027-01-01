using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using NexLink.Core;

namespace NexLink.Ui
{
    public class TrayApp : ApplicationContext
    {
        private readonly NexLinkHost _host;
        private NotifyIcon _trayIcon;
        private readonly string _dashboardUrl;

        public TrayApp(NexLinkHost host, string dashboardUrl)
        {
            _host = host;
            _dashboardUrl = dashboardUrl;

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Mở NexLink Studio", null, delegate { OpenDashboard(_dashboardUrl); });
            menu.Items.Add("Sao chép liên kết kết nối", null, delegate { CopyLanUrl(); });
            menu.Items.Add("Tạo lối tắt trên màn hình", null, delegate
            {
                string scPath, err;
                if (ShortcutHelper.CreateDesktopShortcut(out scPath, out err))
                {
                    _trayIcon.ShowBalloonTip(2000, "Đã tạo lối tắt", scPath, ToolTipIcon.Info);
                }
            });
            menu.Items.Add("Mở thư mục tệp đã nhận", null, delegate
            {
                try { Process.Start("explorer.exe", _host.Files.ReceivedDir); } catch { }
            });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Thoát hẳn NexLink", null, delegate { ExitThread(); });
            IntPtr handle = menu.Handle;
            _host.ExitRequested = () => menu.BeginInvoke(new Action(ExitThread));

            _trayIcon = new NotifyIcon();
            try { _trayIcon.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            if (_trayIcon.Icon == null) _trayIcon.Icon = CreateBrandIcon();
            _trayIcon.Text = "NexLink Studio";
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { OpenDashboard(_dashboardUrl); };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _trayIcon != null)
            {
                _host.ExitRequested = null;
                _trayIcon.Visible = false;
                _trayIcon.ContextMenuStrip.Dispose();
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            base.Dispose(disposing);
        }

        private void CopyLanUrl()
        {
            List<NetAddressOption> addrs = NetworkHelper.GetLanAddresses();
            string ip = addrs.Count > 0 ? addrs[0].Ip : "127.0.0.1";
            string url = string.Format("http://{0}:{1}/mobile?pin={2}", ip, _host.HttpPort, _host.Pin);
            ClipboardBridge.SetText(url);
            _trayIcon.ShowBalloonTip(2000, "NexLink Studio", "Đã sao chép liên kết kết nối.", ToolTipIcon.Info);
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

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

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
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }
    }
}
