using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace NexLink.Core
{
    public delegate void PowerTimerCallback(string action, int remainingSeconds);

    /// <summary>
    /// Bedtime power controls: turn off monitor only, sleep, shutdown, and cancellable countdown timer.
    /// </summary>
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
        private volatile bool _running = true;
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

        public void Schedule(string action, int minutes)
        {
            string act = NormalizeAction(action);
            if (string.IsNullOrEmpty(act)) return;
            if (minutes <= 0)
            {
                Cancel();
                ExecutePowerAction(act);
                return;
            }
            lock (_lock)
            {
                _scheduledAction = act;
                _remainingSec = Math.Min(720, minutes) * 60;
            }
            if (_onTick != null) _onTick(act, _remainingSec);
        }

        public void Cancel()
        {
            bool hadTimer;
            lock (_lock)
            {
                hadTimer = _remainingSec > 0 || !string.IsNullOrEmpty(_scheduledAction);
                _scheduledAction = "";
                _remainingSec = 0;
            }
            if (hadTimer && _onTick != null) _onTick("", 0);
        }

        public static string NormalizeAction(string raw)
        {
            string s = (raw ?? "").Trim().ToLowerInvariant();
            if (s == "monitor_off" || s == "sleep" || s == "shutdown" || s == "lock") return s;
            return "";
        }

        public static void ExecutePowerAction(string action)
        {
            switch (NormalizeAction(action))
            {
                case "monitor_off":
                    try { SendMessage(new IntPtr(HWND_BROADCAST), WM_SYSCOMMAND, new IntPtr(SC_MONITORPOWER), new IntPtr(2)); } catch { }
                    break;
                case "lock":
                    try { Process.Start("rundll32.exe", "user32.dll,LockWorkStation"); } catch { }
                    break;
                case "sleep":
                    try { SetSuspendState(false, false, false); } catch { }
                    break;
                case "shutdown":
                    try { Process.Start("shutdown.exe", "/s /t 5"); } catch { }
                    break;
            }
        }

        private void TimerLoop()
        {
            while (_running)
            {
                Thread.Sleep(1000);
                string toFire = "";
                string curAct = "";
                int curRem = 0;
                bool notify = false;

                lock (_lock)
                {
                    if (_remainingSec > 0 && !string.IsNullOrEmpty(_scheduledAction))
                    {
                        _remainingSec--;
                        curAct = _scheduledAction;
                        curRem = _remainingSec;
                        notify = true;
                        if (_remainingSec <= 0)
                        {
                            toFire = _scheduledAction;
                            _scheduledAction = "";
                        }
                    }
                }

                if (notify && _onTick != null)
                {
                    _onTick(curAct, curRem);
                }
                if (!string.IsNullOrEmpty(toFire))
                {
                    ExecutePowerAction(toFire);
                }
            }
        }

        public void Dispose()
        {
            _running = false;
        }
    }
}
