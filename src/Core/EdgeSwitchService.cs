using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NexLink.Core
{
    public delegate void EdgeStateCallback(bool active, bool phoneControlled, double vx, double vy, string edge);

    public class EdgeSwitchService : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int X, int Y);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        private readonly ScreenStreamer _streamer;
        private readonly AdbBridge _adb;
        private readonly EdgeStateCallback _onState;

        private volatile bool _enabled = false;
        private volatile string _edge = "right"; // "right" or "left"
        private volatile string _serial = "";
        private readonly object _captureLock = new object();
        private int _captureGeneration;
        private Task _pendingInput = Task.FromResult(0);
        private volatile bool _inPhone = false;
        private volatile bool _running = false;
        private Thread _pollThread;

        private double _vx = 0.5;
        private double _vy = 0.5;
        private bool _scrcpyMode = false;
        private EdgeCaptureForm _captureForm;

        public EdgeSwitchService(ScreenStreamer streamer, AdbBridge adb, EdgeStateCallback onState)
        {
            _streamer = streamer;
            _adb = adb;
            _onState = onState;
            DefaultEdge = _edge;
        }

        public bool Enabled { get { return _enabled; } }
        public string Edge { get { return _edge; } }
        internal string DefaultEdge { get; private set; }
        public bool InPhone { get { return _inPhone; } }

        public void Configure(bool enabled, string edge, string serial)
        {
            lock (_captureLock)
            {
                if (_inPhone && (!enabled || (serial != null && serial != _serial))) ExitPhoneMode();
                if (serial != null) _serial = serial;
                DefaultEdge = _edge = string.Equals(edge, "left", StringComparison.OrdinalIgnoreCase) ? "left" : "right";
                _enabled = enabled;
                if (enabled && !_running)
                {
                    _running = true;
                    _pollThread = new Thread(PollLoop);
                    _pollThread.IsBackground = true;
                    _pollThread.Start();
                }
            }
            NotifyState();
        }

        internal void ApplyProfileSide(string edge)
        {
            _edge = edge == "left" ? "left" : "right";
            NotifyState();
        }

        public void Dispose()
        {
            _enabled = false;
            _running = false;
            ExitPhoneMode();
        }

        private void PollLoop()
        {
            int edgeDwellMs = 0;
            while (_running)
            {
                Thread.Sleep(40);
                if (!_enabled)
                {
                    edgeDwellMs = 0;
                    continue;
                }

                Rectangle bounds = _streamer.GetActiveMonitorBounds();
                POINT pt;
                if (!GetCursorPos(out pt)) continue;

                if (!_inPhone)
                {
                    bool atTriggerEdge = (_edge == "right")
                        ? (pt.X >= bounds.Right - 2)
                        : (pt.X <= bounds.Left + 1);

                    if (atTriggerEdge)
                    {
                        edgeDwellMs += 40;
                        if (edgeDwellMs >= 160)
                        {
                            edgeDwellMs = 0;
                            EnterPhoneMode(bounds, pt);
                        }
                    }
                    else
                    {
                        edgeDwellMs = 0;
                    }
                }
                else if (_scrcpyMode)
                {
                    IntPtr scrcpyHwnd;
                    if (!_adb.TryGetScrcpyWindow(_serial, out scrcpyHwnd) || GetForegroundWindow() != scrcpyHwnd)
                    {
                        _inPhone = false;
                        _scrcpyMode = false;
                        NotifyState();
                        continue;
                    }
                    RECT r;
                    if (GetWindowRect(scrcpyHwnd, out r))
                    {
                        bool returned = (_edge == "right") ? (pt.X <= r.Left + 2) : (pt.X >= r.Right - 2);
                        if (returned)
                        {
                            ExitPhoneMode();
                        }
                    }
                }
            }
        }

        private void EnterPhoneMode(Rectangle bounds, POINT triggerPt)
        {
            AdbStatusSnapshot st = _adb.GetStatus();
            if (st.Devices == null || st.Devices.Count == 0) return;
            lock (_captureLock)
            {
                if (!_enabled || _inPhone) return;
                var target = st.Devices.Find(d => d.State == "device" && (string.IsNullOrEmpty(_serial) || d.Serial == _serial));
                if (target == null) return;
                _serial = target.Serial;
                StartCapture(bounds, triggerPt);
            }
        }

        private void StartCapture(Rectangle bounds, POINT triggerPt)
        {
            IntPtr scrcpyHwnd;
            if (_adb.TryGetScrcpyWindow(_serial, out scrcpyHwnd))
            {
                _inPhone = true;
                _scrcpyMode = true;
                SetForegroundWindow(scrcpyHwnd);
                RECT r;
                if (GetWindowRect(scrcpyHwnd, out r))
                {
                    int entryX = (_edge == "right") ? (r.Left + 40) : (r.Right - 40);
                    int entryY = Math.Max(r.Top + 40, Math.Min(r.Bottom - 40, triggerPt.Y));
                    SetCursorPos(entryX, entryY);
                }
                NotifyState();
                return;
            }

            _inPhone = true;
            _scrcpyMode = false;
            _vx = (_edge == "right") ? 0.08 : 0.92;
            _vy = Math.Max(0.05, Math.Min(0.95, (double)(triggerPt.Y - bounds.Top) / Math.Max(1, bounds.Height)));
            int generation = ++_captureGeneration;
            NotifyState();

            Thread uiThread = new Thread(delegate()
            {
                using (var form = new EdgeCaptureForm(this, bounds))
                {
                    // Publish only after BeginInvoke can use the handle, unless exit won the race.
                    IntPtr handle = form.Handle;
                    lock (_captureLock)
                    {
                        if (generation != _captureGeneration) return;
                        _captureForm = form;
                    }
                    Application.Run(form);
                }
            });
            uiThread.SetApartmentState(ApartmentState.STA);
            uiThread.IsBackground = true;
            uiThread.Start();
        }

        internal void ExitPhoneMode()
        {
            bool wasInPhone;
            EdgeCaptureForm form;
            lock (_captureLock)
            {
                wasInPhone = _inPhone;
                _inPhone = false;
                _scrcpyMode = false;
                ++_captureGeneration;
                form = _captureForm;
                _captureForm = null;
            }

            if (form != null && !form.IsDisposed)
            {
                try { form.BeginInvoke(new Action(form.Close)); }
                catch (InvalidOperationException) { }
            }

            if (wasInPhone)
            {
                Rectangle bounds = _streamer.GetActiveMonitorBounds();
                int safeX = (_edge == "right") ? (bounds.Right - 60) : (bounds.Left + 60);
                int safeY = bounds.Top + (int)Math.Round(_vy * bounds.Height);
                SetCursorPos(safeX, safeY);
            }
            NotifyState();
        }

        internal void OnVirtualDelta(int dx, int dy)
        {
            _vx += dx / 520.0;
            _vy += dy / 900.0;
            _vy = Math.Max(0.0, Math.Min(1.0, _vy));

            if ((_edge == "right" && _vx <= 0.005) || (_edge == "left" && _vx >= 0.995))
            {
                ExitPhoneMode();
                return;
            }

            _vx = Math.Max(0.0, Math.Min(1.0, _vx));
            NotifyState();
        }

        private void QueueInput(Action<string> send)
        {
            // ADB waits for command completion. Keep input ordered without blocking the capture form.
            lock (_captureLock)
            {
                if (!_inPhone || _scrcpyMode) return;
                int generation = _captureGeneration;
                string serial = _serial;
                _pendingInput = _pendingInput.ContinueWith(previous =>
                {
                    if (generation == Volatile.Read(ref _captureGeneration)) send(serial);
                }, TaskScheduler.Default);
            }
        }

        internal void OnVirtualClick(double startX, double startY, bool wasDrag)
        {
            double x = _vx, y = _vy;
            if (wasDrag)
                QueueInput(serial => _adb.SendSwipe(serial, startX, startY, x, y, 240));
            else
                QueueInput(serial => _adb.SendTap(serial, x, y));
        }

        internal void OnVirtualWheel(int delta)
        {
            double x = _vx;
            if (delta > 0) QueueInput(serial => _adb.SendSwipe(serial, x, 0.35, x, 0.72, 220));
            else if (delta < 0) QueueInput(serial => _adb.SendSwipe(serial, x, 0.72, x, 0.35, 220));
        }

        internal void OnVirtualText(string text)
        {
            QueueInput(serial => _adb.SendText(serial, text));
        }

        internal void OnVirtualKey(int keyCode)
        {
            QueueInput(serial => _adb.SendKeyEvent(serial, keyCode));
        }

        internal double CurrentVx { get { return _vx; } }
        internal double CurrentVy { get { return _vy; } }

        private void NotifyState()
        {
            if (_onState != null)
            {
                _onState(_enabled, _inPhone, _vx, _vy, _edge);
            }
        }

        private class EdgeCaptureForm : Form
        {
            private readonly EdgeSwitchService _svc;
            private readonly Point _center;
            private bool _suppressMove = false;
            private bool _mouseDown = false;
            private double _downVx = 0.5;
            private double _downVy = 0.5;
            private int _dragAccum = 0;

            public EdgeCaptureForm(EdgeSwitchService svc, Rectangle bounds)
            {
                _svc = svc;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                TopMost = true;
                StartPosition = FormStartPosition.Manual;
                Bounds = bounds;
                BackColor = Color.Black;
                Opacity = 0.02;
                Cursor = Cursors.Cross;
                _center = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);

                Shown += delegate { Recenter(); Activate(); };
                MouseMove += HandleMouseMove;
                MouseDown += HandleMouseDown;
                MouseUp += HandleMouseUp;
                MouseWheel += HandleMouseWheel;
                KeyDown += HandleKeyDown;
                KeyPress += HandleKeyPress;
            }

            private void Recenter()
            {
                _suppressMove = true;
                SetCursorPos(_center.X, _center.Y);
                _suppressMove = false;
            }

            private void HandleMouseMove(object s, MouseEventArgs e)
            {
                if (_suppressMove) return;
                POINT cur;
                if (!GetCursorPos(out cur)) return;
                int dx = cur.X - _center.X;
                int dy = cur.Y - _center.Y;
                if (dx == 0 && dy == 0) return;
                if (_mouseDown) _dragAccum += Math.Abs(dx) + Math.Abs(dy);
                Recenter();
                _svc.OnVirtualDelta(dx, dy);
            }

            private void HandleMouseDown(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Right)
                {
                    _svc.OnVirtualKey(4); // Android Back
                    return;
                }
                if (e.Button == MouseButtons.Left)
                {
                    _mouseDown = true;
                    _downVx = _svc.CurrentVx;
                    _downVy = _svc.CurrentVy;
                    _dragAccum = 0;
                }
            }

            private void HandleMouseUp(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && _mouseDown)
                {
                    _mouseDown = false;
                    _svc.OnVirtualClick(_downVx, _downVy, _dragAccum > 18);
                }
            }

            private void HandleMouseWheel(object s, MouseEventArgs e)
            {
                _svc.OnVirtualWheel(e.Delta);
            }

            private void HandleKeyDown(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape)
                {
                    _svc.ExitPhoneMode();
                    return;
                }
                if (e.KeyCode == Keys.Back) { _svc.OnVirtualKey(67); e.Handled = true; }
                else if (e.KeyCode == Keys.Enter) { _svc.OnVirtualKey(66); e.Handled = true; }
                else if (e.KeyCode == Keys.Home) { _svc.OnVirtualKey(3); e.Handled = true; }
            }

            private void HandleKeyPress(object s, KeyPressEventArgs e)
            {
                if (!char.IsControl(e.KeyChar))
                {
                    _svc.OnVirtualText(e.KeyChar.ToString());
                }
            }
        }
    }
}
