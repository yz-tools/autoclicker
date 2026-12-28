using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Autoclicker
{
    /// <summary>
    /// Writes down what the user does with the mouse and the keyboard, in every window.
    /// It only listens between Start and Stop. What happens in the Autoclicker window
    /// and the start/stop key itself are left out.
    /// </summary>
    public sealed class Recorder
    {
        private const double MsBetweenMoves = 8;

        private readonly int startStopVk;
        private readonly Recording recording = new Recording();
        private readonly Dictionary<int, Key> keysDown = new Dictionary<int, Key>();
        private readonly HashSet<MouseButton> buttonsDown = new HashSet<MouseButton>();
        private readonly Stopwatch clock = new Stopwatch();
        private readonly ManualResetEvent ready = new ManualResetEvent(false);
        private Thread thread;
        private uint threadId;
        private bool working;
        private double lastMove = -1000;
        private int clicks, keyPresses;

        public int Clicks { get { return Thread.VolatileRead(ref clicks); } }
        public int KeyPresses { get { return Thread.VolatileRead(ref keyPresses); } }

        public Recorder(int startStopVk) { this.startStopVk = startStopVk; }

        /// <summary>Returns false if Windows does not let us listen.</summary>
        public bool Start()
        {
            // Windows calls us for every mouse and key event, so this needs a thread that is always free.
            thread = new Thread(Listen) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "Autoclicker recorder" };
            thread.Start();
            ready.WaitOne();
            return working;
        }

        public Recording Stop()
        {
            double end = clock.Elapsed.TotalMilliseconds;
            do Native.PostThreadMessage(threadId, 0x12, IntPtr.Zero, IntPtr.Zero); // WM_QUIT
            while (!thread.Join(100));

            // Something still held down is let go at the moment the recording ends.
            Native.POINT p;
            Native.GetCursorPos(out p);
            foreach (Key k in keysDown.Values) recording.Steps.Add(new Step { At = end, Kind = StepKind.KeyUp, Key = k });
            foreach (MouseButton b in buttonsDown) recording.Steps.Add(new Step { At = end, Kind = StepKind.Up, Button = b, X = p.X, Y = p.Y });
            Trim();
            return recording;
        }

        /// <summary>
        /// Cuts the waiting at the start, and the way of the mouse to the Stop button at the end.
        /// The user sets the wait between two repeats in the window.
        /// </summary>
        private void Trim()
        {
            List<Step> steps = recording.Steps;
            int last = steps.FindLastIndex(s => s.Kind != StepKind.Move);
            if (last >= 0) steps.RemoveRange(last + 1, steps.Count - last - 1);
            if (steps.Count == 0) return;
            double first = steps[0].At;
            foreach (Step s in steps) s.At = Math.Round(s.At - first, 1);
        }

        private void Listen()
        {
            threadId = Native.GetCurrentThreadId();
            Native.HookProc onKey = OnKey, onMouse = OnMouse; // keep them alive while Windows uses them
            IntPtr module = Native.GetModuleHandle(null);
            clock.Start();
            IntPtr keyHook = Native.SetWindowsHookEx(13, onKey, module, 0);
            IntPtr mouseHook = Native.SetWindowsHookEx(14, onMouse, module, 0);
            working = keyHook != IntPtr.Zero && mouseHook != IntPtr.Zero;
            ready.Set();
            try
            {
                Native.MESSAGE m;
                if (working) while (Native.GetMessage(out m, IntPtr.Zero, 0, 0) > 0) { }
            }
            finally
            {
                if (keyHook != IntPtr.Zero) Native.UnhookWindowsHookEx(keyHook);
                if (mouseHook != IntPtr.Zero) Native.UnhookWindowsHookEx(mouseHook);
            }
            GC.KeepAlive(onKey);
            GC.KeepAlive(onMouse);
        }

        private IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code == 0)
            {
                var k = (Native.KEYHOOK)Marshal.PtrToStructure(lParam, typeof(Native.KEYHOOK));
                int message = (int)wParam;
                bool down = message == Native.WM_KEYDOWN || message == Native.WM_SYSKEYDOWN;
                // Above 255 are extra events that Windows makes up itself, for example for AltGr.
                // E7 is text from another program, not a key.
                if (k.vk != startStopVk && k.scan <= 255 && k.vk != 0xE7 && k.vk > 0 && k.vk < 255) Write(k, down);
            }
            return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        private void Write(Native.KEYHOOK k, bool down)
        {
            int vk = (int)k.vk;
            // Windows marks the right Shift as "extended" here, but does not know it that way when we send it.
            bool extended = (k.flags & 1) != 0 && vk != 0xA1;
            if (down)
            {
                bool first = !keysDown.ContainsKey(vk);
                if (first && OwnWindow.IsInFront()) return;
                if (first)
                {
                    keysDown[vk] = new Key(vk, (int)k.scan, extended);
                    Interlocked.Increment(ref keyPresses);
                }
            }
            else if (!keysDown.ContainsKey(vk)) return; // was pressed before the recording, or in our window

            Add(new Step { Kind = down ? StepKind.KeyDown : StepKind.KeyUp, Key = keysDown[vk] });
            if (!down) keysDown.Remove(vk);
        }

        private IntPtr OnMouse(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code == 0)
            {
                var m = (Native.MOUSEHOOK)Marshal.PtrToStructure(lParam, typeof(Native.MOUSEHOOK));
                Write(m, (int)wParam);
            }
            return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        private void Write(Native.MOUSEHOOK m, int message)
        {
            var s = new Step { X = m.pt.X, Y = m.pt.Y };
            int high = (short)(m.mouseData >> 16);
            switch (message)
            {
                case 0x200: s.Kind = StepKind.Move; break;
                case 0x201: s.Kind = StepKind.Down; s.Button = MouseButton.Left; break;
                case 0x202: s.Kind = StepKind.Up; s.Button = MouseButton.Left; break;
                case 0x204: s.Kind = StepKind.Down; s.Button = MouseButton.Right; break;
                case 0x205: s.Kind = StepKind.Up; s.Button = MouseButton.Right; break;
                case 0x207: s.Kind = StepKind.Down; s.Button = MouseButton.Middle; break;
                case 0x208: s.Kind = StepKind.Up; s.Button = MouseButton.Middle; break;
                case 0x20B: s.Kind = StepKind.Down; s.Button = high == 1 ? MouseButton.Back : MouseButton.Forward; break;
                case 0x20C: s.Kind = StepKind.Up; s.Button = high == 1 ? MouseButton.Back : MouseButton.Forward; break;
                case 0x20A: s.Kind = StepKind.Wheel; s.Amount = high; break;
                case 0x20E: s.Kind = StepKind.SideWheel; s.Amount = high; break;
                default: return;
            }

            if (s.Kind == StepKind.Up)
            {
                if (!buttonsDown.Remove(s.Button)) return;
            }
            else if (s.Kind == StepKind.Move)
            {
                double now = clock.Elapsed.TotalMilliseconds;
                if (now - lastMove < MsBetweenMoves) return;
                if (buttonsDown.Count == 0 && OwnWindow.IsAt(s.X, s.Y)) return;
                lastMove = now;
            }
            else
            {
                if (OwnWindow.IsAt(s.X, s.Y)) return;
                if (s.Kind == StepKind.Down)
                {
                    buttonsDown.Add(s.Button);
                    Interlocked.Increment(ref clicks);
                }
            }
            Add(s);
        }

        private void Add(Step s)
        {
            s.At = clock.Elapsed.TotalMilliseconds;
            recording.Steps.Add(s);
        }
    }
}
