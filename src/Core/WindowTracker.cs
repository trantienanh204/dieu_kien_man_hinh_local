using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace NexLink.Core
{
    public class ActiveWindowSnapshot
    {
        public string ProcessName { get; set; }
        public string WindowTitle { get; set; }
        public string Profile { get; set; }
    }

    /// <summary>
    /// Detects the active foreground Windows app and maps it to a smart Stream Deck profile.
    /// </summary>
    public static class WindowTracker
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

        public static ActiveWindowSnapshot GetActiveWindow()
        {
            ActiveWindowSnapshot snap = new ActiveWindowSnapshot
            {
                ProcessName = "",
                WindowTitle = "",
                Profile = "Default"
            };
            try
            {
                IntPtr hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return snap;

                StringBuilder sb = new StringBuilder(256);
                GetWindowText(hwnd, sb, sb.Capacity);
                snap.WindowTitle = sb.ToString();

                uint pid = 0;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid > 0)
                {
                    using (Process p = Process.GetProcessById((int)pid))
                    {
                        snap.ProcessName = p.ProcessName ?? "";
                    }
                }
                snap.Profile = MapProcessToProfile(snap.ProcessName, snap.WindowTitle);
            }
            catch { }
            return snap;
        }

        public static string MapProcessToProfile(string processName, string title)
        {
            string p = (processName ?? "").ToLowerInvariant();
            string t = (title ?? "").ToLowerInvariant();

            if (p == "code" || p == "devenv" || p == "cursor" || p.Contains("idea") || p.Contains("pycharm") || p == "windowsterminal" || p == "cmd" || p == "powershell")
            {
                return "Dev";
            }
            if (p == "spotify" || p == "vlc" || p.Contains("potplayer") || t.Contains("youtube") || t.Contains("netflix"))
            {
                return "Media";
            }
            if (p == "chrome" || p == "msedge" || p == "firefox" || p == "browser" || p == "opera" || p == "brave")
            {
                return "Browser";
            }
            if (p == "winword" || p == "excel" || p == "powerpnt" || p == "onenote" || p == "photoshop" || p == "figma")
            {
                return "Office";
            }
            return "Default";
        }
    }
}
