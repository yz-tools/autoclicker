using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace Autoclicker
{
    /// <summary>Something that can be pressed and let go: a mouse button or keyboard keys.</summary>
    public abstract class Target
    {
        public abstract void Down();
        public abstract void Up();

        /// <summary>Called again and again while holding, so the button or key really stays down.</summary>
        public abstract void KeepDown(double msSinceDown);

        /// <summary>
        /// False while the press would land in the Autoclicker window itself.
        /// Without this, the app would click its own Stop button.
        /// </summary>
        public abstract bool IsReady();
    }

    /// <summary>Tells if a press would land in the Autoclicker window itself.</summary>
    internal static class OwnWindow
    {
        private static readonly uint OwnPid = (uint)Process.GetCurrentProcess().Id;

        public static bool IsAt(int x, int y)
        {
            return IsOurs(Native.WindowFromPoint(new Native.POINT { X = x, Y = y }));
        }

        public static bool IsInFront() { return IsOurs(Native.GetForegroundWindow()); }

        private static bool IsOurs(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            uint pid;
            Native.GetWindowThreadProcessId(hwnd, out pid);
            return pid == OwnPid;
        }
    }

    public enum MouseButton { Left, Right, Middle, Back, Forward }

    /// <summary>Sends mouse and keyboard input to Windows.</summary>
    internal static class Sender
    {
        private const uint Move = 0x0001, Absolute = 0x8000, WholeDesktop = 0x4000;

        /// <summary>
        /// Windows can swap left and right for left-handed people. SendInput works with
        /// the physical buttons, so swap back to get the click the user asked for.
        /// </summary>
        public static MouseButton Physical(MouseButton button)
        {
            if (Native.GetSystemMetrics(23) == 0) return button; // SM_SWAPBUTTON
            return button == MouseButton.Left ? MouseButton.Right : button == MouseButton.Right ? MouseButton.Left : button;
        }

        /// <summary>Presses or lets go of a button where the mouse is now.</summary>
        public static void Button(MouseButton physical, bool up) { Send(ButtonInput(physical, up)); }

        /// <summary>Moves and presses in one step, so that a hand on the mouse cannot get in between.</summary>
        public static void ButtonAt(MouseButton physical, bool up, int x, int y)
        {
            Native.INPUT i = ButtonInput(physical, up);
            Place(ref i, x, y);
            Send(i);
        }

        public static void MoveTo(int x, int y)
        {
            var i = new Native.INPUT { type = Native.INPUT_MOUSE };
            Place(ref i, x, y);
            Send(i);
        }

        public static void WheelAt(int amount, bool sideways, int x, int y)
        {
            var i = new Native.INPUT { type = Native.INPUT_MOUSE };
            i.u.mi.dwFlags = sideways ? 0x1000u : 0x0800u;
            i.u.mi.mouseData = unchecked((uint)amount);
            Place(ref i, x, y);
            Send(i);
        }

        public static void Key(Key key, bool up)
        {
            var i = new Native.INPUT { type = Native.INPUT_KEYBOARD };
            uint flags = up ? Native.KEYEVENTF_KEYUP : 0;
            if (key.Extended) flags |= Native.KEYEVENTF_EXTENDEDKEY;

            // Many games only understand the position of a key (scan code). Pause and Num Lock
            // share one position, and media keys often have none, so those go by meaning.
            bool isMediaKey = key.Vk >= 0xA6 && key.Vk <= 0xB7;
            bool byPosition = key.Scan != 0 && key.Vk != 0x13 && key.Vk != 0x90 && key.Vk != 0x2C && !isMediaKey;
            if (byPosition) flags |= Native.KEYEVENTF_SCANCODE;
            else i.u.ki.wVk = (ushort)key.Vk;

            i.u.ki.wScan = (ushort)key.Scan;
            i.u.ki.dwFlags = flags;
            Send(i);
        }

        private static Native.INPUT ButtonInput(MouseButton physical, bool up)
        {
            var i = new Native.INPUT { type = Native.INPUT_MOUSE };
            switch (physical)
            {
                case MouseButton.Left: i.u.mi.dwFlags = up ? 0x04u : 0x02u; break;
                case MouseButton.Right: i.u.mi.dwFlags = up ? 0x10u : 0x08u; break;
                case MouseButton.Middle: i.u.mi.dwFlags = up ? 0x40u : 0x20u; break;
                default:
                    i.u.mi.dwFlags = up ? 0x100u : 0x80u;
                    i.u.mi.mouseData = physical == MouseButton.Back ? 1u : 2u;
                    break;
            }
            return i;
        }

        /// <summary>Windows wants the place as 0 to 65535 over all screens together. Round up, or it lands one pixel off.</summary>
        private static void Place(ref Native.INPUT i, int x, int y)
        {
            i.u.mi.dx = Scale(x, Native.GetSystemMetrics(76), Native.GetSystemMetrics(78));
            i.u.mi.dy = Scale(y, Native.GetSystemMetrics(77), Native.GetSystemMetrics(79));
            i.u.mi.dwFlags |= Move | Absolute | WholeDesktop;
        }

        private static int Scale(int value, int start, int size)
        {
            if (size < 1) return 0;
            long v = Math.Max(0, Math.Min(size - 1L, (long)value - start));
            return (int)((v * 65536 + size - 1) / size);
        }

        private static void Send(Native.INPUT input)
        {
            Native.SendInput(1, new[] { input }, System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.INPUT)));
        }
    }

    public sealed class MouseTarget : Target
    {
        private readonly MouseButton button;
        private readonly int vk;

        public MouseTarget(MouseButton button)
        {
            this.button = Sender.Physical(button);
            vk = new[] { 0x01, 0x02, 0x04, 0x05, 0x06 }[(int)this.button];
        }

        public override void Down() { Sender.Button(button, false); }
        public override void Up() { Sender.Button(button, true); }

        public override void KeepDown(double msSinceDown)
        {
            // If the user clicks the real button while we hold it, Windows lets it go. Press it again.
            if ((Native.GetAsyncKeyState(vk) & 0x8000) == 0) Down();
        }

        public override bool IsReady()
        {
            Native.POINT p;
            if (!Native.GetCursorPos(out p)) return false; // for example while the PC is locked
            return !OwnWindow.IsAt(p.X, p.Y);
        }
    }

    /// <summary>One key on the keyboard, remembered by its position (scan code) as well as its meaning.</summary>
    public sealed class Key
    {
        public readonly int Vk;
        public readonly int Scan;
        public readonly bool Extended;

        public Key(int vk, int scan, bool extended)
        {
            Vk = vk; Scan = scan; Extended = extended;
        }

        public uint Modifier { get { return IsAlt ? Native.MOD_ALT : IsControl ? Native.MOD_CONTROL : IsShift ? Native.MOD_SHIFT : IsWindowsKey ? Native.MOD_WIN : 0; } }
        public bool IsShift { get { return Vk == 0x10 || Vk == 0xA0 || Vk == 0xA1; } }
        public bool IsControl { get { return Vk == 0x11 || Vk == 0xA2 || Vk == 0xA3; } }
        public bool IsAlt { get { return Vk == 0x12 || Vk == 0xA4 || Vk == 0xA5; } }
        public bool IsModifier { get { return IsShift || IsControl || IsAlt; } }
        public bool IsWindowsKey { get { return Vk == 0x5B || Vk == 0x5C; } }

        public bool SameAs(Key other)
        {
            return other != null && Vk == other.Vk && Scan == other.Scan && Extended == other.Extended;
        }

        /// <summary>Reads the key out of a WM_KEYDOWN message.</summary>
        public static Key FromMessage(IntPtr wParam, IntPtr lParam)
        {
            int vk = (int)wParam.ToInt64();
            long l = lParam.ToInt64();
            int scan = (int)((l >> 16) & 0xFF);
            bool extended = ((l >> 24) & 1) != 0;
            // A Chinese or Japanese input method hides the real key behind the code E5.
            if (vk == 0xE5) vk = (int)Native.MapVirtualKey((uint)scan, 3);
            return new Key(vk, scan, extended);
        }

        public string Name
        {
            get
            {
                switch (Vk)
                {
                    case 0x25: return Extended ? "Left arrow" : "Num 4";
                    case 0x26: return Extended ? "Up arrow" : "Num 8";
                    case 0x27: return Extended ? "Right arrow" : "Num 6";
                    case 0x28: return Extended ? "Down arrow" : "Num 2";
                    case 0x13: return "Pause";
                    case 0x2C: return "Print Screen";
                }
                var text = new StringBuilder(64);
                int l = (Scan << 16) | (Extended ? 1 << 24 : 0);
                if (Scan != 0 && Native.GetKeyNameText(l, text, text.Capacity) > 0) return text.ToString();
                return "Key " + Vk;
            }
        }

        public string Save()
        {
            return Vk + "," + Scan + "," + (Extended ? 1 : 0);
        }

        public static Key Load(string text)
        {
            string[] p = (text ?? "").Split(',');
            int vk, scan;
            if (p.Length != 3 || !int.TryParse(p[0], out vk) || !int.TryParse(p[1], out scan)) return null;
            if (vk < 1 || vk > 254 || scan < 0 || scan > 255) return null;
            return new Key(vk, scan, p[2] == "1");
        }
    }

    public sealed class KeyTarget : Target
    {
        private readonly List<Key> keys;
        private readonly double repeatDelayMs, repeatEveryMs;
        private double nextRepeat;

        public KeyTarget(IEnumerable<Key> keys)
        {
            this.keys = new List<Key>(keys);

            // A real key that is held down types again and again. Use the speed set in Windows.
            uint delay, speed;
            if (!Native.SystemParametersInfo(0x16, 0, out delay, 0)) delay = 1;  // 0..3 = 250..1000 ms
            if (!Native.SystemParametersInfo(0x0A, 0, out speed, 0)) speed = 31; // 0..31 = 2.5..30 per second
            repeatDelayMs = 250 * (Math.Min(delay, 3) + 1);
            repeatEveryMs = 1000.0 / (2.5 + 27.5 * Math.Min(speed, 31) / 31.0);
        }

        public override void Down()
        {
            foreach (Key k in keys) Sender.Key(k, false);
            nextRepeat = repeatDelayMs;
        }

        public override void Up()
        {
            for (int i = keys.Count - 1; i >= 0; i--) Sender.Key(keys[i], true);
        }

        public override void KeepDown(double msSinceDown)
        {
            // If the user taps the real key while we hold it, Windows lets it go. Press it again.
            foreach (Key k in keys)
                if ((Native.GetAsyncKeyState(k.Vk) & 0x8000) == 0) Sender.Key(k, false);

            Key last = keys[keys.Count - 1];
            if (msSinceDown >= nextRepeat)
            {
                if (!last.IsModifier) Sender.Key(last, false);
                nextRepeat = Math.Max(nextRepeat + repeatEveryMs, msSinceDown);
            }
        }

        public override bool IsReady()
        {
            return !OwnWindow.IsInFront();
        }
    }
}
