using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace NexLink.Core
{
    public delegate void PowerTimerCallback(string action, int remainingSeconds);

    public class PowerTimerService : IDisposable
    {
        private const int HWND_BROADCAST = 0xFFFF;
        private const int WM_SYSCOMMAND = 0x0112;
        private const int SC_MONITORPOWER = 0xF170;

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("powrprof.dll", SetLastError = true)]
        private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

        private readonly object _lock = new object();
        private string _scheduledAction = "";
        private int _remainingSec = 0;
        private bool _running = true;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _deadline;
        private readonly PowerTimerCallback _onTick;
        private readonly Thread _thread;

        public PowerTimerService(PowerTimerCallback onTick)
        {
            _onTick = onTick;
            _thread = new Thread(TimerLoop);
            _thread.IsBackground = true;
            _thread.Start();
        }

        public string ScheduledAction { get { lock (_lock) { return _scheduledAction; } } }
        public int RemainingSeconds { get { lock (_lock) { return _remainingSec; } } }

        public bool Schedule(string action, int minutes)
        {
            string act = NormalizeAction(action);
            if (act.Length == 0 || minutes < 0 || minutes > 720) return false;
            lock (_lock)
            {
                if (!_running) return false;
                if (minutes == 0)
                {
                    Cancel();
                    return ExecutePowerAction(act);
                }
                _scheduledAction = act;
                _remainingSec = minutes * 60;
                _deadline = _clock.ElapsedMilliseconds + _remainingSec * 1000L;
                Monitor.PulseAll(_lock);
                if (_onTick != null) _onTick(act, _remainingSec);
                return true;
            }
        }

        public void Cancel()
        {
            lock (_lock)
            {
                if (_scheduledAction.Length == 0) return;
                _scheduledAction = "";
                _remainingSec = 0;
                Monitor.PulseAll(_lock);
                if (_onTick != null) _onTick("", 0);
            }
        }

        public static string NormalizeAction(string raw)
        {
            string s = (raw ?? "").Trim().ToLowerInvariant();
            if (s == "monitor_off" || s == "sleep" || s == "shutdown" || s == "lock") return s;
            return "";
        }

        public static bool ExecutePowerAction(string action)
        {
            try
            {
                switch (NormalizeAction(action))
                {
                    case "monitor_off":
                        SendMessage(new IntPtr(HWND_BROADCAST), WM_SYSCOMMAND, new IntPtr(SC_MONITORPOWER), new IntPtr(2));
                        return true;
                    case "lock":
                        return Process.Start("rundll32.exe", "user32.dll,LockWorkStation") != null;
                    case "sleep":
                        return SetSuspendState(false, false, false);
                    case "shutdown":
                        return Process.Start("shutdown.exe", "/s /t 5") != null;
                }
            }
            catch (System.ComponentModel.Win32Exception) { }
            return false;
        }

        private void TimerLoop()
        {
            lock (_lock)
            {
                while (_running)
                {
                    if (_scheduledAction.Length == 0)
                    {
                        Monitor.Wait(_lock);
                        continue;
                    }
                    long left = _deadline - _clock.ElapsedMilliseconds;
                    int seconds = (int)(Math.Max(0L, left) + 999) / 1000;
                    if (seconds == _remainingSec)
                    {
                        Monitor.Wait(_lock, (int)(left - (seconds - 1) * 1000L));
                        continue;
                    }
                    string action = _scheduledAction;
                    _remainingSec = seconds;
                    if (seconds == 0)
                    {
                        _scheduledAction = "";
                        ExecutePowerAction(action);
                    }
                    if (_onTick != null) _onTick(action, seconds);
                }
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                _running = false;
                _scheduledAction = "";
                _remainingSec = 0;
                Monitor.PulseAll(_lock);
            }
            if (_thread != Thread.CurrentThread) _thread.Join();
        }
    }
}
