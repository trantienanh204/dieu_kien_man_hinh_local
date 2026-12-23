using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

namespace NexLink.Ui
{
    public class LaserOverlayForm : Form
    {
        private const int WS_EX_TRANSPARENT = 0x20;
        private const int WS_EX_LAYERED = 0x80000;
        private const int WS_EX_TOOLWINDOW = 0x80;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOPMOST = 0x8;
        private const int GWL_EXSTYLE = -20;

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);

        private struct TrailPoint
        {
            public Point Pt;
            public int Tick;
        }

        private readonly List<TrailPoint> _trail = new List<TrailPoint>();
        private readonly object _lock = new object();
        private readonly System.Windows.Forms.Timer _fadeTimer;
        private Color _laserColor = Color.FromArgb(255, 45, 85);

        public LaserOverlayForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Magenta;
            TransparencyKey = Color.Magenta;
            DoubleBuffered = true;

            _fadeTimer = new System.Windows.Forms.Timer();
            _fadeTimer.Interval = 40;
            _fadeTimer.Tick += delegate
            {
                // Windows can lower a non-activating overlay just after its first Show.
                if (Visible && (GetWindowLong(Handle, GWL_EXSTYLE) & WS_EX_TOPMOST) == 0) TopMost = true;
                bool changed = false;
                int now = Environment.TickCount;
                lock (_lock)
                {
                    for (int i = _trail.Count - 1; i >= 0; i--)
                    {
                        int lifetime = i == _trail.Count - 1 ? 1500 : 650;
                        if (unchecked((uint)(now - _trail[i].Tick)) > lifetime)
                        {
                            _trail.RemoveAt(i);
                            changed = true;
                        }
                    }
                    if (_trail.Count == 0)
                    {
                        _fadeTimer.Stop();
                        Hide();
                    }
                }
                if (changed && Visible) Invalidate();
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _fadeTimer != null) _fadeTimer.Dispose();
            base.Dispose(disposing);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        public void PushPoint(double normX, double normY, Rectangle monitorBounds, string colorName)
        {
            int px = (int)Math.Round(Math.Max(0, Math.Min(1, normX)) * Math.Max(1, monitorBounds.Width - 1));
            int py = (int)Math.Round(Math.Max(0, Math.Min(1, normY)) * Math.Max(1, monitorBounds.Height - 1));

            if (Bounds != monitorBounds)
            {
                _trail.Clear();
                Bounds = monitorBounds;
            }

            if (string.Equals(colorName, "cyan", StringComparison.OrdinalIgnoreCase))
                _laserColor = Color.FromArgb(0, 229, 255);
            else if (string.Equals(colorName, "green", StringComparison.OrdinalIgnoreCase))
                _laserColor = Color.FromArgb(16, 185, 129);
            else
                _laserColor = Color.FromArgb(255, 45, 85);

            lock (_lock)
            {
                var point = new TrailPoint { Pt = new Point(px, py), Tick = Environment.TickCount };
                int last = _trail.Count - 1;
                if (last >= 0 && _trail[last].Pt == point.Pt)
                {
                    _trail[last] = point;
                    return;
                }
                _trail.Add(point);
                if (_trail.Count > 24) _trail.RemoveAt(0);
            }

            if (!Visible)
            {
                Show();
                TopMost = true;
            }
            _fadeTimer.Start();
            Invalidate();
        }

        public void ClearLaser()
        {
            _fadeTimer.Stop();
            lock (_lock) { _trail.Clear(); }
            if (Visible) Hide();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            List<TrailPoint> copy;
            lock (_lock) { copy = new List<TrailPoint>(_trail); }
            if (copy.Count == 0) return;

            for (int i = 1; i < copy.Count; i++)
            {
                int width = Math.Max(2, (i * 8) / copy.Count);
                using (Pen p = new Pen(_laserColor, width))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    e.Graphics.DrawLine(p, copy[i - 1].Pt, copy[i].Pt);
                }
            }

            Point head = copy[copy.Count - 1].Pt;
            using (Brush glow = new SolidBrush(_laserColor))
            {
                e.Graphics.FillEllipse(glow, head.X - 14, head.Y - 14, 28, 28);
            }
            using (Brush core = new SolidBrush(Color.White))
            {
                e.Graphics.FillEllipse(core, head.X - 5, head.Y - 5, 10, 10);
            }
        }
    }

    public class LaserController : IDisposable
    {
        private readonly object _gate = new object();
        private Thread _uiThread;
        private LaserOverlayForm _form;
        private string _owner;
        private bool _disposed;

        private void EnsureStarted()
        {
            if (_uiThread != null) return;
            _uiThread = new Thread(delegate()
            {
                using (var form = new LaserOverlayForm())
                {
                    IntPtr handle = form.Handle;
                    lock (_gate)
                    {
                        if (_disposed) return;
                        _form = form;
                        Monitor.PulseAll(_gate);
                    }
                    Application.Run();
                }
            });
            _uiThread.SetApartmentState(ApartmentState.STA);
            _uiThread.IsBackground = true;
            _uiThread.Start();
        }

        public void ShowLaser(string owner, double x, double y, Rectangle bounds, string color, bool hold)
        {
            lock (_gate)
            {
                if (_disposed || (hold && _owner != owner)) return;
                EnsureStarted();
                if (_form == null) Monitor.Wait(_gate, 2000);
                if (_disposed || _form == null) return;
                bool changed = _owner != owner;
                _owner = owner;
                _form.BeginInvoke(new Action(delegate
                {
                    if (changed) _form.ClearLaser();
                    _form.PushPoint(x, y, bounds, color);
                }));
            }
        }

        public void HideLaser(string owner)
        {
            lock (_gate)
            {
                if (_disposed || _owner != owner || _form == null) return;
                _owner = null;
                _form.BeginInvoke(new Action(_form.ClearLaser));
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                Monitor.PulseAll(_gate);
                if (_form != null) _form.BeginInvoke(new Action(Application.ExitThread));
            }
        }
    }
}
