using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NexLink.Core
{
    /// <summary>
    /// Win32 SendInput wrapper for remote mouse, trackpad, keyboard, and media/system macros.
    /// </summary>
    public static class InputInjector
    {
        private const int INPUT_MOUSE = 0;
        private const int INPUT_KEYBOARD = 1;

        private const uint MOUSEEVENTF_MOVE = 0x0001;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
        private const uint MOUSEEVENTF_WHEEL = 0x0800;
        private const uint MOUSEEVENTF_HWHEEL = 0x1000;
        private const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
        private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_UNICODE = 0x0004;

        private const int SM_XVIRTUALSCREEN = 76;
        private const int SM_YVIRTUALSCREEN = 77;
        private const int SM_CXVIRTUALSCREEN = 78;
        private const int SM_CYVIRTUALSCREEN = 79;

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public int type;
            public INPUTUNION U;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct INPUTUNION
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public int mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        private static readonly Dictionary<string, ushort> KeyMap = BuildKeyMap();

        private static Dictionary<string, ushort> BuildKeyMap()
        {
            Dictionary<string, ushort> m = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
            m["BACKSPACE"] = 0x08;
            m["TAB"] = 0x09;
            m["ENTER"] = 0x0D;
            m["RETURN"] = 0x0D;
            m["SHIFT"] = 0x10;
            m["CTRL"] = 0x11;
            m["CONTROL"] = 0x11;
            m["ALT"] = 0x12;
            m["PAUSE"] = 0x13;
            m["CAPSLOCK"] = 0x14;
            m["ESC"] = 0x1B;
            m["ESCAPE"] = 0x1B;
            m["SPACE"] = 0x20;
            m["PAGEUP"] = 0x21;
            m["PAGEDOWN"] = 0x22;
            m["END"] = 0x23;
            m["HOME"] = 0x24;
            m["LEFT"] = 0x25;
            m["UP"] = 0x26;
            m["RIGHT"] = 0x27;
            m["DOWN"] = 0x28;
            m["PRINTSCREEN"] = 0x2C;
            m["INSERT"] = 0x2D;
            m["DELETE"] = 0x2E;
            m["DEL"] = 0x2E;
            m["WIN"] = 0x5B;
            m["LWIN"] = 0x5B;
            m["APPS"] = 0x5D;
            m["VOLUME_MUTE"] = 0xAD;
            m["VOLUME_DOWN"] = 0xAE;
            m["VOLUME_UP"] = 0xAF;
            m["MEDIA_NEXT"] = 0xB0;
            m["MEDIA_PREV"] = 0xB1;
            m["MEDIA_STOP"] = 0xB2;
            m["MEDIA_PLAY_PAUSE"] = 0xB3;
            for (int i = 1; i <= 12; i++)
            {
                m["F" + i] = (ushort)(0x6F + i);
            }
            for (char c = 'A'; c <= 'Z'; c++)
            {
                m[c.ToString()] = (ushort)c;
            }
            for (char c = '0'; c <= '9'; c++)
            {
                m[c.ToString()] = (ushort)c;
            }
            return m;
        }

        public static bool TryResolveKey(string name, out ushort vk)
        {
            vk = 0;
            if (string.IsNullOrEmpty(name)) return false;
            return KeyMap.TryGetValue(name.Trim(), out vk);
        }

        public static Point MapNormalizedToAbsoluteVirtual(double normX, double normY, Rectangle monitorBounds)
        {
            double nx = Math.Max(0.0, Math.Min(1.0, normX));
            double ny = Math.Max(0.0, Math.Min(1.0, normY));

            int px = monitorBounds.Left + (int)Math.Round(nx * Math.Max(1, monitorBounds.Width - 1));
            int py = monitorBounds.Top + (int)Math.Round(ny * Math.Max(1, monitorBounds.Height - 1));

            int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
            int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
            int vw = Math.Max(1, GetSystemMetrics(SM_CXVIRTUALSCREEN));
            int vh = Math.Max(1, GetSystemMetrics(SM_CYVIRTUALSCREEN));

            int absX = (int)Math.Round(((double)(px - vx) * 65535.0) / Math.Max(1, vw - 1));
            int absY = (int)Math.Round(((double)(py - vy) * 65535.0) / Math.Max(1, vh - 1));
            absX = Math.Max(0, Math.Min(65535, absX));
            absY = Math.Max(0, Math.Min(65535, absY));
            return new Point(absX, absY);
        }

        public static void MoveMouseNormalized(double normX, double normY, Rectangle monitorBounds)
        {
            Point abs = MapNormalizedToAbsoluteVirtual(normX, normY, monitorBounds);
            INPUT[] inputs = new INPUT[1];
            inputs[0].type = INPUT_MOUSE;
            inputs[0].U.mi.dx = abs.X;
            inputs[0].U.mi.dy = abs.Y;
            inputs[0].U.mi.dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK;
            SendInput(1, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void MoveMouseRelative(int dx, int dy)
        {
            if (dx == 0 && dy == 0) return;
            INPUT[] inputs = new INPUT[1];
            inputs[0].type = INPUT_MOUSE;
            inputs[0].U.mi.dx = dx;
            inputs[0].U.mi.dy = dy;
            inputs[0].U.mi.dwFlags = MOUSEEVENTF_MOVE;
            SendInput(1, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        public static string NormalizeMouseButton(string button)
        {
            if (string.Equals(button, "right", StringComparison.OrdinalIgnoreCase)) return "right";
            if (string.Equals(button, "middle", StringComparison.OrdinalIgnoreCase)) return "middle";
            return "left";
        }

        public static void TrackMouseButtonState(HashSet<string> heldButtons, string button, string action)
        {
            if (heldButtons == null) return;
            string norm = NormalizeMouseButton(button);
            lock (heldButtons)
            {
                if (string.Equals(action, "down", StringComparison.OrdinalIgnoreCase))
                {
                    heldButtons.Add(norm);
                }
                else
                {
                    heldButtons.Remove(norm);
                }
            }
        }

        public static void MouseButtonTracked(HashSet<string> heldButtons, string button, string action)
        {
            string norm = NormalizeMouseButton(button);
            TrackMouseButtonState(heldButtons, norm, action);
            MouseButton(norm, action);
        }

        public static int ReleaseAllMouseButtons(HashSet<string> heldButtons)
        {
            if (heldButtons == null) return 0;
            List<string> toRelease;
            lock (heldButtons)
            {
                if (heldButtons.Count == 0) return 0;
                toRelease = new List<string>(heldButtons);
                heldButtons.Clear();
            }
            for (int i = 0; i < toRelease.Count; i++)
            {
                MouseButton(toRelease[i], "up");
            }
            return toRelease.Count;
        }

        public static void MouseButton(string button, string action)
        {
            uint downFlag = MOUSEEVENTF_LEFTDOWN;
            uint upFlag = MOUSEEVENTF_LEFTUP;

            if (string.Equals(button, "right", StringComparison.OrdinalIgnoreCase))
            {
                downFlag = MOUSEEVENTF_RIGHTDOWN;
                upFlag = MOUSEEVENTF_RIGHTUP;
            }
            else if (string.Equals(button, "middle", StringComparison.OrdinalIgnoreCase))
            {
                downFlag = MOUSEEVENTF_MIDDLEDOWN;
                upFlag = MOUSEEVENTF_MIDDLEUP;
            }

            if (string.Equals(action, "down", StringComparison.OrdinalIgnoreCase))
            {
                SendMouseFlag(downFlag);
            }
            else if (string.Equals(action, "up", StringComparison.OrdinalIgnoreCase))
            {
                SendMouseFlag(upFlag);
            }
            else if (string.Equals(action, "double", StringComparison.OrdinalIgnoreCase))
            {
                SendMouseFlag(downFlag);
                SendMouseFlag(upFlag);
                SendMouseFlag(downFlag);
                SendMouseFlag(upFlag);
            }
            else
            {
                SendMouseFlag(downFlag);
                SendMouseFlag(upFlag);
            }
        }

        public static void MouseWheel(int deltaY, int deltaX)
        {
            List<INPUT> list = new List<INPUT>();
            if (deltaY != 0)
            {
                INPUT inp = new INPUT();
                inp.type = INPUT_MOUSE;
                inp.U.mi.mouseData = deltaY;
                inp.U.mi.dwFlags = MOUSEEVENTF_WHEEL;
                list.Add(inp);
            }
            if (deltaX != 0)
            {
                INPUT inp = new INPUT();
                inp.type = INPUT_MOUSE;
                inp.U.mi.mouseData = deltaX;
                inp.U.mi.dwFlags = MOUSEEVENTF_HWHEEL;
                list.Add(inp);
            }
            if (list.Count > 0)
            {
                SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf(typeof(INPUT)));
            }
        }

        public static void TypeUnicodeText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            List<INPUT> inputs = new List<INPUT>(text.Length * 2);
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == '\r') continue;
                if (ch == '\n')
                {
                    inputs.Add(CreateVkInput(0x0D, false));
                    inputs.Add(CreateVkInput(0x0D, true));
                    continue;
                }
                INPUT down = new INPUT();
                down.type = INPUT_KEYBOARD;
                down.U.ki.wScan = (ushort)ch;
                down.U.ki.dwFlags = KEYEVENTF_UNICODE;
                inputs.Add(down);

                INPUT up = new INPUT();
                up.type = INPUT_KEYBOARD;
                up.U.ki.wScan = (ushort)ch;
                up.U.ki.dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP;
                inputs.Add(up);
            }
            if (inputs.Count > 0)
            {
                SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(INPUT)));
            }
        }

        public static bool SendKeyCombo(string combo)
        {
            if (string.IsNullOrEmpty(combo)) return false;
            string[] parts = combo.Split(new char[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            List<ushort> vks = new List<ushort>();
            for (int i = 0; i < parts.Length; i++)
            {
                ushort vk;
                if (!TryResolveKey(parts[i], out vk))
                {
                    return false;
                }
                vks.Add(vk);
            }
            if (vks.Count == 0) return false;

            List<INPUT> inputs = new List<INPUT>();
            for (int i = 0; i < vks.Count; i++)
            {
                inputs.Add(CreateVkInput(vks[i], false));
            }
            for (int i = vks.Count - 1; i >= 0; i--)
            {
                inputs.Add(CreateVkInput(vks[i], true));
            }
            SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(INPUT)));
            return true;
        }

        public static void SetKeyHold(string keyName, bool down)
        {
            ushort vk;
            if (!TryResolveKey(keyName, out vk)) return;
            INPUT[] inputs = new INPUT[] { CreateVkInput(vk, !down) };
            SendInput(1, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void SyncHeldKeys(HashSet<ushort> heldKeys, IList<string> desiredNames)
        {
            if (heldKeys == null) return;
            HashSet<ushort> desired = new HashSet<ushort>();
            if (desiredNames != null)
            {
                for (int i = 0; i < desiredNames.Count; i++)
                {
                    ushort vk;
                    if (TryResolveKey(desiredNames[i], out vk))
                    {
                        desired.Add(vk);
                    }
                }
            }

            List<INPUT> inputs = new List<INPUT>();
            List<ushort> toRelease = new List<ushort>();
            foreach (ushort k in heldKeys)
            {
                if (!desired.Contains(k))
                {
                    inputs.Add(CreateVkInput(k, true));
                    toRelease.Add(k);
                }
            }
            for (int i = 0; i < toRelease.Count; i++) heldKeys.Remove(toRelease[i]);

            foreach (ushort k in desired)
            {
                if (!heldKeys.Contains(k))
                {
                    inputs.Add(CreateVkInput(k, false));
                    heldKeys.Add(k);
                }
            }

            if (inputs.Count > 0)
            {
                SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(INPUT)));
            }
        }

        public static void ReleaseAllKeys(HashSet<ushort> heldKeys)
        {
            if (heldKeys == null || heldKeys.Count == 0) return;
            List<INPUT> inputs = new List<INPUT>();
            foreach (ushort k in heldKeys)
            {
                inputs.Add(CreateVkInput(k, true));
            }
            heldKeys.Clear();
            SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf(typeof(INPUT)));
        }

        private static void SendMouseFlag(uint flag)
        {
            INPUT[] inputs = new INPUT[1];
            inputs[0].type = INPUT_MOUSE;
            inputs[0].U.mi.dwFlags = flag;
            SendInput(1, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        private static INPUT CreateVkInput(ushort vk, bool keyUp)
        {
            INPUT inp = new INPUT();
            inp.type = INPUT_KEYBOARD;
            inp.U.ki.wVk = vk;
            uint flags = keyUp ? KEYEVENTF_KEYUP : 0;
            if (vk == 0x5B || vk == 0x25 || vk == 0x26 || vk == 0x27 || vk == 0x28 ||
                vk == 0x2D || vk == 0x2E || vk == 0x21 || vk == 0x22 || vk == 0x23 || vk == 0x24)
            {
                flags |= KEYEVENTF_EXTENDEDKEY;
            }
            inp.U.ki.dwFlags = flags;
            return inp;
        }
    }
}
