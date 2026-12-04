using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

namespace NexLink.Ui
{
    /// <summary>
    /// Click-through transparent topmost overlay rendering a glowing presentation laser pointer trail.
    /// </summary>
    public class LaserOverlayForm : Form
    {
        private const int WS_EX_TRANSPARENT = 0x20;
        private const int WS_EX_LAYERED = 0x80000;
        private const int WS_EX_TOOLWINDOW = 0x80;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        private struct TrailPoint
        {
            public Point Pt;
            public long Tick;
        }

        private readonly List<TrailPoint> _trail = new List<TrailPoint>();
        private readonly object _lock = new object();
        private readonly System.Windows.Forms.Timer _fadeTimer;
        private Color _laserColor = Color.FromArgb(255, 45, 85);

        public LaserOverlayForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Magenta;
            TransparencyKey = Color.Magenta;
            DoubleBuffered = true;

            _fadeTimer = new System.Windows.Forms.Timer();
            _fadeTimer.Interval = 40;
            _fadeTimer.Tick += delegate
            {
                bool changed = false;
                long now = Environment.TickCount;
                lock (_lock)
                {
                    for (int i = _trail.Count - 1; i >= 0; i--)
                    {
                        if (unchecked(now - _trail[i].Tick) > 650)
                        {
                            _trail.RemoveAt(i);
                            changed = true;
                        }
                    }
                    if (_trail.Count == 0 && Visible)
                    {
                        Hide();
                    }
                }
                if (changed && Visible) Invalidate();
            };
            _fadeTimer.Start();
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
                _trail.Add(new TrailPoint { Pt = new Point(px, py), Tick = Environment.TickCount });
                if (_trail.Count > 24) _trail.RemoveAt(0);
            }

            if (!Visible) Show();
            Invalidate();
        }

        public void ClearLaser()
        {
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
            using (Brush glow = new SolidBrush(Color.FromArgb(140, _laserColor.R, _laserColor.G, _laserColor.B)))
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
        private Thread _uiThread;
        private LaserOverlayForm _form;
        private readonly ManualResetEvent _ready = new ManualResetEvent(false);
        private volatile bool _disposed = false;

        private void EnsureStarted()
        {
            if (_uiThread != null || _disposed) return;
            _uiThread = new Thread(delegate()
            {
                _form = new LaserOverlayForm();
                IntPtr forceHandle = _form.Handle;
                _ready.Set();
                Application.Run();
            });
            _uiThread.SetApartmentState(ApartmentState.STA);
            _uiThread.IsBackground = true;
            _uiThread.Start();
            _ready.WaitOne(2000);
        }

        public void ShowLaser(double normX, double normY, Rectangle bounds, string color)
        {
            if (_disposed) return;
            EnsureStarted();
            if (_form != null && !_form.IsDisposed)
            {
                try
                {
                    _form.BeginInvoke(new Action(delegate { _form.PushPoint(normX, normY, bounds, color); }));
                }
                catch { }
            }
        }

        public void HideLaser()
        {
            if (_form != null && !_form.IsDisposed)
            {
                try
                {
                    _form.BeginInvoke(new Action(delegate { _form.ClearLaser(); }));
                }
                catch { }
            }
        }

        public void Dispose()
        {
            _disposed = true;
            if (_form != null && !_form.IsDisposed)
            {
                try
                {
                    _form.BeginInvoke(new Action(delegate
                    {
                        _form.Close();
                        Application.ExitThread();
                    }));
                }
                catch { }
            }
        }
    }
}
