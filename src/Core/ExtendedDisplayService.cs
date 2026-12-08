using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace NexLink.Core
{
    public class TableDisplayProfile
    {
        public string DeviceKey { get; set; }
        public string DisplayMode { get; set; }     // "mirror" | "extend"
        public string Orientation { get; set; }     // "portrait" | "landscape"
        public string DeskSide { get; set; }        // "left" | "right"
        public string ReadingPreset { get; set; }   // "fit" | "large_text" | "custom"
        public double ZoomScale { get; set; }
        public long LastUpdatedUtcMs { get; set; }
    }

    public class OpenWindowItem
    {
        public long Hwnd { get; set; }
        public string Title { get; set; }
        public string ProcessName { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool OnSecondary { get; set; }
    }

    public class SavedWindowRect
    {
        public int Left;
        public int Top;
        public int Width;
        public int Height;
        public bool WasZoomed;
    }

    public delegate void ExtendedDisplayEventCallback(string kind, string message, int count);

    /// <summary>
    /// Pha 1 Hybrid Extended Display Engine:
    /// - Keeps Mirror and Extend (Secondary Monitor or Pin-Window) cleanly separated
    /// - OS global hotkeys Ctrl+Alt+M (Shuttle/Pin) & Ctrl+Alt+R (Rescue all windows)
    /// - Remembers per-device TableDisplayProfile (portrait/landscape, left/right side, large text zoom)
    /// - Distinguishes Transient Wi-Fi Disconnect (preserves layout) vs Explicit User Stop (rescues windows)
    /// </summary>
    public class ExtendedDisplayService : IDisposable
    {
        private const int MOD_ALT = 0x0001;
        private const int MOD_CONTROL = 0x0002;
        private const int WM_HOTKEY = 0x0312;
        private const int HOTKEY_SHUTTLE_ID = 9001;
        private const int HOTKEY_RESCUE_ID = 9002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const int SW_RESTORE = 9;
        private const int GWL_EXSTYLE = -20;
        private const long WS_EX_TOOLWINDOW = 0x00000080L;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

        [DllImport("user32.dll")]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll")]
        private static extern long GetWindowLongPtr(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, int fsModifiers, int vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private readonly ScreenStreamer _streamer;
        private readonly EdgeSwitchService _edgeSwitch;
        private readonly string _profilesPath;
        private readonly ExtendedDisplayEventCallback _onEvent;
        private readonly object _lock = new object();

        private string _displayMode = "mirror";          // "mirror" | "extend"
        private string _extendState = "idle";            // "idle" | "active" | "transient_disconnect" | "stopped"
        private IntPtr _pinnedHwnd = IntPtr.Zero;
        private string _pinnedTitle = "";
        private string _activeDeviceKey = "default";
        private bool _pausedByTransient = false;
        private DateTime _transientSinceUtc = DateTime.MinValue;

        private readonly Dictionary<long, SavedWindowRect> _savedRects = new Dictionary<long, SavedWindowRect>();
        private readonly Dictionary<string, TableDisplayProfile> _profiles = new Dictionary<string, TableDisplayProfile>(StringComparer.OrdinalIgnoreCase);

        private Thread _hotkeyThread;
        private HotkeyWindow _hotkeyWindow;
        private volatile bool _disposed = false;

        private class HotkeyWindow : Form
        {
            private readonly ExtendedDisplayService _owner;
            public HotkeyWindow(ExtendedDisplayService owner)
            {
                _owner = owner;
                ShowInTaskbar = false;
                WindowState = FormWindowState.Minimized;
                FormBorderStyle = FormBorderStyle.None;
                Opacity = 0;
                Size = new Size(1, 1);
            }

            protected override void SetVisibleCore(bool value)
            {
                base.SetVisibleCore(false);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_HOTKEY)
                {
                    int id = m.WParam.ToInt32();
                    if (id == HOTKEY_SHUTTLE_ID)
                    {
                        ThreadPool.QueueUserWorkItem(delegate { _owner.HandleShuttleHotkey(); });
                    }
                    else if (id == HOTKEY_RESCUE_ID)
                    {
                        ThreadPool.QueueUserWorkItem(delegate { _owner.HandleRescueHotkey(); });
                    }
                }
                base.WndProc(ref m);
            }
        }

        public ExtendedDisplayService(ScreenStreamer streamer, EdgeSwitchService edgeSwitch, string dataDir, ExtendedDisplayEventCallback onEvent)
        {
            _streamer = streamer;
            _edgeSwitch = edgeSwitch;
            _onEvent = onEvent;
            Directory.CreateDirectory(dataDir);
            _profilesPath = Path.Combine(dataDir, "DisplayProfiles.json");
            LoadProfiles();
        }

        public string DisplayMode { get { lock (_lock) { return _displayMode; } } }
        public string ExtendState { get { lock (_lock) { return _extendState; } } }
        public long PinnedHwndLong { get { lock (_lock) { return _pinnedHwnd.ToInt64(); } } }
        public string PinnedTitle { get { lock (_lock) { return _pinnedTitle; } } }
        public bool HasSecondaryMonitor { get { return Screen.AllScreens.Length > 1; } }

        public void StartHotkeys()
        {
            if (_disposed || _hotkeyThread != null) return;
            _hotkeyThread = new Thread(HotkeyLoop);
            _hotkeyThread.IsBackground = true;
            _hotkeyThread.SetApartmentState(ApartmentState.STA);
            _hotkeyThread.Start();
        }

        private void HotkeyLoop()
        {
            try
            {
                _hotkeyWindow = new HotkeyWindow(this);
                IntPtr handle = _hotkeyWindow.Handle;
                RegisterHotKey(handle, HOTKEY_SHUTTLE_ID, MOD_CONTROL | MOD_ALT, (int)Keys.M);
                RegisterHotKey(handle, HOTKEY_RESCUE_ID, MOD_CONTROL | MOD_ALT, (int)Keys.R);
                Application.Run(_hotkeyWindow);
            }
            catch { }
        }

        private void HandleShuttleHotkey()
        {
            string summary;
            ShuttleActiveWindow(out summary);
            if (_onEvent != null) _onEvent("shuttle", summary, 1);
        }

        private void HandleRescueHotkey()
        {
            int rescued = RescueAllWindows();
            string msg = rescued > 0
                ? ("Da cuu ho " + rescued + " cua so ve Laptop!")
                : "Tat ca cua so deu dang nam an toan tren Laptop.";
            if (_onEvent != null) _onEvent("rescue", msg, rescued);
        }

        public TableDisplayProfile GetOrCreateProfile(string deviceKey)
        {
            string key = NormalizeDeviceKey(deviceKey);
            lock (_lock)
            {
                TableDisplayProfile p;
                if (!_profiles.TryGetValue(key, out p))
                {
                    p = new TableDisplayProfile
                    {
                        DeviceKey = key,
                        DisplayMode = _displayMode,
                        Orientation = "portrait",
                        DeskSide = _edgeSwitch != null ? _edgeSwitch.Edge : "right",
                        ReadingPreset = "fit",
                        ZoomScale = 1.0,
                        LastUpdatedUtcMs = 0
                    };
                    _profiles[key] = p;
                }
                return CloneProfile(p);
            }
        }

        public TableDisplayProfile SaveDeviceProfile(string deviceKey, string displayMode, string orientation, string deskSide, string readingPreset, double zoomScale)
        {
            string key = NormalizeDeviceKey(deviceKey);
            TableDisplayProfile saved;
            lock (_lock)
            {
                TableDisplayProfile p;
                if (!_profiles.TryGetValue(key, out p))
                {
                    p = new TableDisplayProfile { DeviceKey = key };
                }
                if (!string.IsNullOrEmpty(displayMode))
                {
                    p.DisplayMode = string.Equals(displayMode, "extend", StringComparison.OrdinalIgnoreCase) ? "extend" : "mirror";
                }
                else if (string.IsNullOrEmpty(p.DisplayMode))
                {
                    p.DisplayMode = _displayMode;
                }
                p.Orientation = string.Equals(orientation, "landscape", StringComparison.OrdinalIgnoreCase) ? "landscape" : "portrait";
                p.DeskSide = string.Equals(deskSide, "left", StringComparison.OrdinalIgnoreCase) ? "left" : "right";
                p.ReadingPreset = string.IsNullOrEmpty(readingPreset) ? "fit" : readingPreset;
                if (p.ReadingPreset == "large_text" && zoomScale <= 1.05) zoomScale = 1.45;
                p.ZoomScale = Math.Max(0.8, Math.Min(3.5, zoomScale <= 0 ? 1.0 : zoomScale));
                p.LastUpdatedUtcMs = DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond;
                _profiles[key] = p;
                _activeDeviceKey = key;
                saved = CloneProfile(p);
                SaveProfilesToDisk();
            }

            if (_edgeSwitch != null)
            {
                _edgeSwitch.Configure(_edgeSwitch.Enabled, saved.DeskSide, "");
            }
            return saved;
        }

        public TableDisplayProfile ApplyProfileOnConnect(string deviceKey)
        {
            string key = NormalizeDeviceKey(deviceKey);
            TableDisplayProfile prof;
            lock (_lock)
            {
                _activeDeviceKey = key;
                prof = GetOrCreateProfile(key);
            }

            if (_edgeSwitch != null && !string.IsNullOrEmpty(prof.DeskSide))
            {
                _edgeSwitch.Configure(_edgeSwitch.Enabled, prof.DeskSide, "");
            }

            bool restoredFromTransient = false;
            lock (_lock)
            {
                if (_extendState == "transient_disconnect")
                {
                    _extendState = "active";
                    if (_pausedByTransient)
                    {
                        _pausedByTransient = false;
                        _streamer.Paused = false;
                    }
                    _streamer.InvalidateLastFrame();
                    restoredFromTransient = true;
                }
            }

            if (!restoredFromTransient && prof.DisplayMode == "extend")
            {
                string _;
                SetDisplayMode("extend", false, out _);
            }
            return prof;
        }

        public void SetDisplayMode(string mode, bool explicitUserStop, out string summary)
        {
            bool wantExtend = string.Equals(mode, "extend", StringComparison.OrdinalIgnoreCase) && !explicitUserStop;
            summary = "";

            if (!wantExtend)
            {
                int rescued = 0;
                if (explicitUserStop || _displayMode == "extend")
                {
                    rescued = RescueWindows(false);
                }

                lock (_lock)
                {
                    _displayMode = "mirror";
                    _extendState = explicitUserStop ? "stopped" : "idle";
                    _pinnedHwnd = IntPtr.Zero;
                    _pinnedTitle = "";
                    _pausedByTransient = false;
                    _streamer.PinWindowEnabled = false;
                    _streamer.PinnedWindowHwnd = IntPtr.Zero;
                    _streamer.MonitorIndex = 0;
                    _streamer.Paused = false;
                    _streamer.InvalidateLastFrame();

                    TableDisplayProfile p;
                    if (_profiles.TryGetValue(_activeDeviceKey, out p) && explicitUserStop)
                    {
                        p.DisplayMode = "mirror";
                        SaveProfilesToDisk();
                    }
                }
                summary = explicitUserStop
                    ? ("Da ngung man hinh phu" + (rescued > 0 ? (" va dua " + rescued + " cua so ve Laptop.") : "."))
                    : "Da chuyen ve che do Chieu ban sao (Mirror).";
                return;
            }

            Screen[] screens = Screen.AllScreens;
            if (screens.Length > 1)
            {
                int secIdx = 1;
                for (int i = 0; i < screens.Length; i++)
                {
                    if (!screens[i].Primary) { secIdx = i; break; }
                }
                lock (_lock)
                {
                    _displayMode = "extend";
                    _extendState = "active";
                    _pinnedHwnd = IntPtr.Zero;
                    _pinnedTitle = "";
                    _pausedByTransient = false;
                    _streamer.PinWindowEnabled = false;
                    _streamer.PinnedWindowHwnd = IntPtr.Zero;
                    _streamer.MonitorIndex = secIdx;
                    _streamer.Paused = false;
                    _streamer.InvalidateLastFrame();
                    UpdateActiveModeInProfile("extend");
                }
                summary = "Da bat che do Mo rong man hinh (" + screens[secIdx].DeviceName + ").";
            }
            else
            {
                IntPtr target = IntPtr.Zero;
                string targetTitle = "";
                lock (_lock)
                {
                    if (_pinnedHwnd != IntPtr.Zero && IsWindow(_pinnedHwnd) && IsWindowVisible(_pinnedHwnd))
                    {
                        target = _pinnedHwnd;
                        targetTitle = _pinnedTitle;
                    }
                }
                if (target == IntPtr.Zero)
                {
                    OpenWindowItem best = PickBestWindowForPin();
                    if (best != null)
                    {
                        target = new IntPtr(best.Hwnd);
                        targetTitle = best.Title;
                    }
                }
                lock (_lock)
                {
                    _displayMode = "extend";
                    _extendState = "active";
                    _pausedByTransient = false;
                    _pinnedHwnd = target;
                    _pinnedTitle = targetTitle;
                    _streamer.PinnedWindowHwnd = target;
                    _streamer.PinWindowEnabled = (target != IntPtr.Zero);
                    _streamer.Paused = false;
                    _streamer.InvalidateLastFrame();
                    UpdateActiveModeInProfile("extend");
                }
                summary = target != IntPtr.Zero
                    ? ("Da bat Man hinh phu (Ghim doc lap: " + targetTitle + ").")
                    : "Da bat Man hinh phu — hay chon 1 cua so tai lieu de ghim doc lap!";
            }
        }

        public bool PinWindowByHwnd(long hwndLong, out string titleOrErr)
        {
            if (hwndLong <= 0)
            {
                OpenWindowItem best = PickBestWindowForPin();
                if (best == null)
                {
                    titleOrErr = "Khong tim thay cua so ung dung nao dang mo de ghim.";
                    return false;
                }
                hwndLong = best.Hwnd;
            }

            IntPtr h = new IntPtr(hwndLong);
            if (!IsWindow(h) || !IsWindowVisible(h))
            {
                titleOrErr = "Cua so da dong hoac khong hop le.";
                return false;
            }

            string title = ReadWindowTitle(h);
            lock (_lock)
            {
                _displayMode = "extend";
                _extendState = "active";
                _pinnedHwnd = h;
                _pinnedTitle = title;
                _pausedByTransient = false;
                _streamer.PinnedWindowHwnd = h;
                _streamer.PinWindowEnabled = true;
                _streamer.Paused = false;
                _streamer.InvalidateLastFrame();
                UpdateActiveModeInProfile("extend");
            }
            titleOrErr = title;
            return true;
        }

        public void OnAllMobilesDisconnectedTransient()
        {
            lock (_lock)
            {
                if (_displayMode == "extend" && _extendState == "active")
                {
                    // Keep layout, pinned HWND, and secondary window positions intact so reconnect resumes cleanly!
                    _extendState = "transient_disconnect";
                    _transientSinceUtc = DateTime.UtcNow;
                    if (!_streamer.Paused)
                    {
                        _pausedByTransient = true;
                        _streamer.Paused = true;
                    }
                }
            }
        }

        public bool ShuttleActiveWindow(out string summary)
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || !IsWindow(fg))
            {
                summary = "Khong co cua so nao dang chon de chuyen.";
                return false;
            }

            string title = ReadWindowTitle(fg);
            Screen[] screens = Screen.AllScreens;
            if (screens.Length > 1)
            {
                Screen cur = Screen.FromHandle(fg);
                Screen sec = null;
                for (int i = 0; i < screens.Length; i++)
                {
                    if (!screens[i].Primary) { sec = screens[i]; break; }
                }
                if (sec == null) sec = screens[1];

                long key = fg.ToInt64();
                RECT r;
                if (!GetWindowRect(fg, out r))
                {
                    summary = "Khong doc duoc kich thuoc cua so.";
                    return false;
                }

                if (!cur.Primary)
                {
                    // Return to Laptop primary screen
                    MoveWindowToPrimary(fg, key);
                    summary = "Da goi cua so ve Laptop: " + title;
                    return true;
                }
                else
                {
                    // Save original coordinates and send to Secondary screen
                    lock (_lock)
                    {
                        _savedRects[key] = new SavedWindowRect
                        {
                            Left = r.Left,
                            Top = r.Top,
                            Width = Math.Max(200, r.Right - r.Left),
                            Height = Math.Max(150, r.Bottom - r.Top),
                            WasZoomed = IsZoomed(fg)
                        };
                    }
                    if (IsZoomed(fg) || IsIconic(fg)) ShowWindow(fg, SW_RESTORE);
                    Rectangle wa = sec.WorkingArea;
                    int nw = Math.Min(Math.Max(320, r.Right - r.Left), wa.Width);
                    int nh = Math.Min(Math.Max(240, r.Bottom - r.Top), wa.Height);
                    int nx = wa.Left + Math.Max(0, (wa.Width - nw) / 2);
                    int ny = wa.Top + Math.Max(0, (wa.Height - nh) / 2);
                    SetWindowPos(fg, IntPtr.Zero, nx, ny, nw, nh, SWP_NOZORDER | SWP_SHOWWINDOW);
                    summary = "Da dua cua so sang Man hinh phu: " + title;
                    return true;
                }
            }
            else
            {
                // Single physical monitor: toggle Pin-Window directly for current active window
                lock (_lock)
                {
                    if (_displayMode == "extend" && _streamer.PinWindowEnabled && _pinnedHwnd == fg)
                    {
                        _displayMode = "mirror";
                        _extendState = "stopped";
                        _pinnedHwnd = IntPtr.Zero;
                        _pinnedTitle = "";
                        _streamer.PinWindowEnabled = false;
                        _streamer.PinnedWindowHwnd = IntPtr.Zero;
                        _streamer.InvalidateLastFrame();
                        summary = "Da go ghim & goi cua so ve che do thuong: " + title;
                        return true;
                    }
                }
                string resTitle;
                if (PinWindowByHwnd(fg.ToInt64(), out resTitle))
                {
                    summary = "Da ghim doc lap len Dien thoai: " + resTitle;
                    return true;
                }
                summary = resTitle;
                return false;
            }
        }

        public int RescueAllWindows()
        {
            return RescueWindows(true);
        }

        public int RescueWindows(bool includeUntrackedOnSecondary)
        {
            int count = 0;
            Screen pri = Screen.PrimaryScreen;
            Rectangle priBounds = pri != null ? pri.Bounds : new Rectangle(0, 0, 1280, 720);

            List<IntPtr> toRescue = new List<IntPtr>();
            lock (_lock)
            {
                foreach (long k in _savedRects.Keys)
                {
                    IntPtr h = new IntPtr(k);
                    if (IsWindow(h) && IsWindowVisible(h)) toRescue.Add(h);
                }
            }

            if (includeUntrackedOnSecondary && Screen.AllScreens.Length > 1)
            {
                EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
                {
                    if (!IsWindowVisible(hWnd) || IsIconic(hWnd)) return true;
                    if (!IsRealAppWindow(hWnd)) return true;
                    RECT wr;
                    if (GetWindowRect(hWnd, out wr))
                    {
                        Rectangle r = new Rectangle(wr.Left, wr.Top, wr.Right - wr.Left, wr.Bottom - wr.Top);
                        Rectangle overlap = Rectangle.Intersect(priBounds, r);
                        if (r.Width >= 100 && r.Height >= 80 && (overlap.Width < 40 || overlap.Height < 40))
                        {
                            if (!toRescue.Contains(hWnd)) toRescue.Add(hWnd);
                        }
                    }
                    return true;
                }, IntPtr.Zero);
            }

            for (int i = 0; i < toRescue.Count; i++)
            {
                if (MoveWindowToPrimary(toRescue[i], toRescue[i].ToInt64()))
                {
                    count++;
                }
            }
            lock (_lock)
            {
                _savedRects.Clear();
            }
            return count;
        }

        private bool MoveWindowToPrimary(IntPtr hwnd, long key)
        {
            if (!IsWindow(hwnd)) return false;
            Screen pri = Screen.PrimaryScreen;
            Rectangle wa = pri != null ? pri.WorkingArea : new Rectangle(0, 0, 1280, 720);

            SavedWindowRect orig = null;
            lock (_lock)
            {
                if (_savedRects.TryGetValue(key, out orig))
                {
                    _savedRects.Remove(key);
                }
            }

            if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
            if (orig != null)
            {
                int w = Math.Min(wa.Width, Math.Max(260, orig.Width));
                int h = Math.Min(wa.Height, Math.Max(180, orig.Height));
                int x = Math.Max(wa.Left, Math.Min(wa.Right - w, orig.Left));
                int y = Math.Max(wa.Top, Math.Min(wa.Bottom - h, orig.Top));
                return SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, SWP_NOZORDER | SWP_NOACTIVATE | SWP_SHOWWINDOW);
            }

            RECT cur;
            int cw = Math.Min(wa.Width - 80, 960);
            int ch = Math.Min(wa.Height - 80, 640);
            if (GetWindowRect(hwnd, out cur) && (cur.Right - cur.Left) >= 200)
            {
                cw = Math.Min(wa.Width, cur.Right - cur.Left);
                ch = Math.Min(wa.Height, cur.Bottom - cur.Top);
            }
            int cx = wa.Left + Math.Max(0, (wa.Width - cw) / 2);
            int cy = wa.Top + Math.Max(0, (wa.Height - ch) / 2);
            return SetWindowPos(hwnd, IntPtr.Zero, cx, cy, cw, ch, SWP_NOZORDER | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }

        public List<OpenWindowItem> ListOpenWindows()
        {
            List<OpenWindowItem> list = new List<OpenWindowItem>();
            Screen pri = Screen.PrimaryScreen;
            Rectangle priBounds = pri != null ? pri.Bounds : new Rectangle(0, 0, 1280, 720);

            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hWnd) || IsIconic(hWnd)) return true;
                if (!IsRealAppWindow(hWnd)) return true;

                string title = ReadWindowTitle(hWnd);
                if (string.IsNullOrEmpty(title)) return true;
                if (title.IndexOf("NexLink Studio", StringComparison.OrdinalIgnoreCase) >= 0) return true;

                RECT r;
                if (!GetWindowRect(hWnd, out r)) return true;
                int w = r.Right - r.Left;
                int h = r.Bottom - r.Top;
                if (w < 200 || h < 120) return true;

                string procName = "";
                try
                {
                    uint pid = 0;
                    GetWindowThreadProcessId(hWnd, out pid);
                    if (pid > 0)
                    {
                        using (Process p = Process.GetProcessById((int)pid))
                        {
                            procName = p.ProcessName ?? "";
                        }
                    }
                }
                catch { }
                if (string.Equals(procName, "TextInputHost", StringComparison.OrdinalIgnoreCase)) return true;
                if (string.Equals(procName, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) && title == "Settings") return true;

                Rectangle wr = new Rectangle(r.Left, r.Top, w, h);
                bool onSec = Screen.AllScreens.Length > 1 && Rectangle.Intersect(priBounds, wr).Width < (w / 2);

                list.Add(new OpenWindowItem
                {
                    Hwnd = hWnd.ToInt64(),
                    Title = title.Length > 60 ? title.Substring(0, 57) + "..." : title,
                    ProcessName = procName,
                    Width = w,
                    Height = h,
                    OnSecondary = onSec
                });
                return list.Count < 25;
            }, IntPtr.Zero);

            return list;
        }

        private OpenWindowItem PickBestWindowForPin()
        {
            IntPtr fg = GetForegroundWindow();
            List<OpenWindowItem> all = ListOpenWindows();
            if (fg != IntPtr.Zero)
            {
                long fgLong = fg.ToInt64();
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i].Hwnd == fgLong) return all[i];
                }
            }
            return all.Count > 0 ? all[0] : null;
        }

        private static bool IsRealAppWindow(IntPtr hWnd)
        {
            if (GetWindowTextLength(hWnd) <= 0) return false;
            long exStyle = IntPtr.Size == 8 ? GetWindowLongPtr(hWnd, GWL_EXSTYLE) : GetWindowLong(hWnd, GWL_EXSTYLE);
            if ((exStyle & WS_EX_TOOLWINDOW) != 0) return false;
            return true;
        }

        private static string ReadWindowTitle(IntPtr hWnd)
        {
            StringBuilder sb = new StringBuilder(256);
            GetWindowText(hWnd, sb, sb.Capacity);
            return sb.ToString().Trim();
        }

        public Dictionary<string, object> BuildSnapshot()
        {
            lock (_lock)
            {
                int secCount = 0;
                if (Screen.AllScreens.Length > 1)
                {
                    List<OpenWindowItem> wins = ListOpenWindows();
                    for (int i = 0; i < wins.Count; i++)
                    {
                        if (wins[i].OnSecondary) secCount++;
                    }
                }
                else
                {
                    secCount = _savedRects.Count;
                }

                TableDisplayProfile activeProf = GetOrCreateProfile(_activeDeviceKey);
                Dictionary<string, object> profMap = new Dictionary<string, object>();
                foreach (KeyValuePair<string, TableDisplayProfile> kv in _profiles)
                {
                    profMap[kv.Key] = kv.Value;
                }

                return new Dictionary<string, object>
                {
                    { "mode", _displayMode },
                    { "state", _extendState },
                    { "pinnedHwnd", _pinnedHwnd.ToInt64() },
                    { "pinnedTitle", _pinnedTitle },
                    { "pinWindowActive", _streamer != null && _streamer.PinWindowEnabled },
                    { "hasSecondaryMonitor", HasSecondaryMonitor },
                    { "secondaryWindowCount", secCount },
                    { "activeDeviceKey", _activeDeviceKey },
                    { "profile", activeProf },
                    { "profiles", profMap }
                };
            }
        }

        private void UpdateActiveModeInProfile(string mode)
        {
            TableDisplayProfile p;
            if (_profiles.TryGetValue(_activeDeviceKey, out p))
            {
                p.DisplayMode = mode;
                SaveProfilesToDisk();
            }
        }

        private static string NormalizeDeviceKey(string deviceKey)
        {
            string s = (deviceKey ?? "default").Trim();
            return string.IsNullOrEmpty(s) ? "default" : s;
        }

        private static TableDisplayProfile CloneProfile(TableDisplayProfile p)
        {
            return new TableDisplayProfile
            {
                DeviceKey = p.DeviceKey,
                DisplayMode = p.DisplayMode,
                Orientation = p.Orientation,
                DeskSide = p.DeskSide,
                ReadingPreset = p.ReadingPreset,
                ZoomScale = p.ZoomScale,
                LastUpdatedUtcMs = p.LastUpdatedUtcMs
            };
        }

        private void LoadProfiles()
        {
            try
            {
                if (!File.Exists(_profilesPath)) return;
                string json = File.ReadAllText(_profilesPath, Encoding.UTF8);
                JavaScriptSerializer js = new JavaScriptSerializer();
                List<TableDisplayProfile> items = js.Deserialize<List<TableDisplayProfile>>(json);
                if (items == null) return;
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i] != null && !string.IsNullOrEmpty(items[i].DeviceKey))
                    {
                        _profiles[items[i].DeviceKey] = items[i];
                    }
                }
            }
            catch { }
        }

        private void SaveProfilesToDisk()
        {
            try
            {
                List<TableDisplayProfile> items = new List<TableDisplayProfile>();
                foreach (KeyValuePair<string, TableDisplayProfile> kv in _profiles)
                {
                    items.Add(kv.Value);
                }
                JavaScriptSerializer js = new JavaScriptSerializer();
                File.WriteAllText(_profilesPath, js.Serialize(items), Encoding.UTF8);
            }
            catch { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_displayMode == "extend")
                {
                    RescueWindows(false);
                }
            }
            catch { }
            try
            {
                if (_hotkeyWindow != null && !_hotkeyWindow.IsDisposed)
                {
                    _hotkeyWindow.BeginInvoke(new MethodInvoker(delegate
                    {
                        try
                        {
                            UnregisterHotKey(_hotkeyWindow.Handle, HOTKEY_SHUTTLE_ID);
                            UnregisterHotKey(_hotkeyWindow.Handle, HOTKEY_RESCUE_ID);
                            _hotkeyWindow.Close();
                        }
                        catch { }
                    }));
                }
            }
            catch { }
        }
    }
}
