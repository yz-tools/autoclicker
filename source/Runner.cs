using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Autoclicker
{
    /// <summary>One job: press a target again and again, hold it down, or repeat a recording.</summary>
    public sealed class Job
    {
        public Target Target;
        public bool Hold;
        public double EveryMs = 100;

        public Recording Recording;  // if set, repeat this instead of using Target
        public double PauseMs;       // wait between two repeats of the recording

        internal int count;
        internal volatile bool waiting;

        public int Count { get { return Thread.VolatileRead(ref count); } }

        /// <summary>True while the job pauses because the Autoclicker window is in the way.</summary>
        public bool Waiting { get { return waiting; } }
    }

    /// <summary>Runs one or more jobs at the same time and always lets everything go at the end.</summary>
    public sealed class Runner
    {
        private readonly List<Job> jobs;
        private readonly int maxCount;      // 0 = no limit
        private readonly double maxMs;      // 0 = no limit
        private readonly ManualResetEvent stop = new ManualResetEvent(false);
        private readonly ManualResetEvent firstPress = new ManualResetEvent(false);
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private Thread boss;

        /// <summary>Called once, on a background thread, after everything is let go.</summary>
        public event Action Finished;

        public Runner(List<Job> jobs, int maxCount, double maxMs)
        {
            this.jobs = jobs; this.maxCount = maxCount; this.maxMs = maxMs;
        }

        public void Start()
        {
            boss = new Thread(Boss) { IsBackground = true, Name = "Autoclicker runner" };
            boss.Start();
        }

        /// <summary>Stops, and waits until every button and key is let go.</summary>
        public void Stop()
        {
            stop.Set();
            if (boss != null && Thread.CurrentThread != boss) boss.Join(2000);
        }

        private void Boss()
        {
            KeepTimersExact();
            Native.timeBeginPeriod(1);
            try
            {
                var pressing = new List<Thread>();
                var all = new List<Thread>();
                foreach (Job job in jobs)
                {
                    Job j = job;
                    var t = new Thread(delegate() { if (j.Recording != null) RunRecording(j); else if (j.Hold) RunHold(j); else RunPress(j); });
                    t.IsBackground = true;
                    t.Priority = ThreadPriority.AboveNormal;
                    all.Add(t);
                    if (!j.Hold) pressing.Add(t);
                    t.Start();
                }

                if (maxMs > 0)
                {
                    // The time starts at the first real press, not while waiting for the user to switch windows.
                    if (WaitHandle.WaitAny(new WaitHandle[] { stop, firstPress }) == 1)
                        WaitUntil(Now + maxMs);
                }
                else if (maxCount > 0 && pressing.Count > 0)
                {
                    foreach (Thread t in pressing) t.Join();
                }
                else stop.WaitOne();

                stop.Set();
                foreach (Thread t in all) t.Join();
            }
            finally
            {
                Native.timeEndPeriod(1);
                Action finished = Finished;
                if (finished != null) finished();
            }
        }

        private void RunPress(Job job)
        {
            // Keep it down for a moment. Games look at the keyboard only once per picture
            // and miss a press that is too short.
            double downMs = job.EveryMs < 4 ? 0 : Math.Min(30, job.EveryMs / 2);
            double next = Now;
            while (!stop.WaitOne(0))
            {
                if (!job.Target.IsReady())
                {
                    job.waiting = true;
                    if (stop.WaitOne(20)) return;
                    next = Now;
                    continue;
                }
                job.waiting = false;
                firstPress.Set();

                job.Target.Down();
                try { if (downMs > 0) WaitUntil(Now + downMs); }
                finally { job.Target.Up(); }

                int done = Interlocked.Increment(ref job.count);
                if (maxCount > 0 && done >= maxCount) return;

                next += job.EveryMs;
                if (Now - next > 50) next = Now; // too far behind: go on from here, no sudden burst
                if (WaitUntil(next)) return;
            }
        }

        private void RunHold(Job job)
        {
            bool down = false;
            double downSince = 0;
            try
            {
                while (!stop.WaitOne(0))
                {
                    if (!job.Target.IsReady())
                    {
                        if (down) { job.Target.Up(); down = false; }
                        job.waiting = true;
                    }
                    else if (!down)
                    {
                        job.waiting = false;
                        firstPress.Set();
                        down = true;
                        job.Target.Down();
                        downSince = Now;
                        Interlocked.Increment(ref job.count);
                    }
                    else job.Target.KeepDown(Now - downSince);

                    if (stop.WaitOne(15)) return;
                }
            }
            finally { if (down) job.Target.Up(); }
        }

        private void RunRecording(Job job)
        {
            const double shortestMs = 5; // so that a recording without any time in it cannot flood the PC
            var keys = new Dictionary<int, Key>();
            var buttons = new HashSet<MouseButton>();
            double start = Now;
            try
            {
                while (true)
                {
                    foreach (Step s in job.Recording.Steps)
                    {
                        if (WaitUntil(start + s.At)) return;

                        double due = Now;
                        while (!IsReady(s))
                        {
                            job.waiting = true;
                            if (stop.WaitOne(20)) return;
                        }
                        job.waiting = false;
                        start += Now - due; // everything after a pause moves back by that time
                        if (Now - start - s.At > 250) start = Now - s.At; // for example after sleep: no sudden burst

                        firstPress.Set();
                        Play(s, keys, buttons);
                    }
                    LetGo(keys, buttons);

                    int done = Interlocked.Increment(ref job.count);
                    if (maxCount > 0 && done >= maxCount) return;
                    start += Math.Max(shortestMs, job.Recording.DurationMs + job.PauseMs);
                    if (WaitUntil(start)) return;
                }
            }
            finally { LetGo(keys, buttons); }
        }

        /// <summary>Moving over our own window is fine, and letting go always is. Pressing something in it is not.</summary>
        private static bool IsReady(Step s)
        {
            switch (s.Kind)
            {
                case StepKind.Down:
                case StepKind.Wheel:
                case StepKind.SideWheel: return !OwnWindow.IsAt(s.X, s.Y);
                case StepKind.KeyDown: return !OwnWindow.IsInFront();
                default: return true;
            }
        }

        private static void Play(Step s, Dictionary<int, Key> keys, HashSet<MouseButton> buttons)
        {
            switch (s.Kind)
            {
                case StepKind.Move: Sender.MoveTo(s.X, s.Y); break;
                case StepKind.Wheel: Sender.WheelAt(s.Amount, false, s.X, s.Y); break;
                case StepKind.SideWheel: Sender.WheelAt(s.Amount, true, s.X, s.Y); break;
                case StepKind.Down:
                    buttons.Add(s.Button);
                    Sender.ButtonAt(Sender.Physical(s.Button), false, s.X, s.Y);
                    break;
                case StepKind.Up:
                    Sender.ButtonAt(Sender.Physical(s.Button), true, s.X, s.Y);
                    buttons.Remove(s.Button);
                    break;
                case StepKind.KeyDown:
                    keys[s.Key.Vk] = s.Key;
                    Sender.Key(s.Key, false);
                    break;
                case StepKind.KeyUp:
                    Sender.Key(s.Key, true);
                    keys.Remove(s.Key.Vk);
                    break;
            }
        }

        private static void LetGo(Dictionary<int, Key> keys, HashSet<MouseButton> buttons)
        {
            foreach (Key k in keys.Values) Sender.Key(k, true);
            foreach (MouseButton b in buttons) Sender.Button(Sender.Physical(b), true);
            keys.Clear();
            buttons.Clear();
        }

        private double Now { get { return clock.Elapsed.TotalMilliseconds; } }

        /// <summary>Returns true if we were stopped while waiting.</summary>
        private bool WaitUntil(double time)
        {
            while (true)
            {
                double left = time - Now;
                if (left <= 0) return stop.WaitOne(0);
                if (stop.WaitOne((int)Math.Min(Math.Ceiling(left), 60000))) return true;
            }
        }

        /// <summary>
        /// Windows 11 makes timers slow for apps that are hidden behind a full-screen window.
        /// That is exactly how an autoclicker is used, so ask for exact timers.
        /// </summary>
        private static void KeepTimersExact()
        {
            try
            {
                var info = new Native.POWER_THROTTLING { Version = 1, ControlMask = 1 | 4, StateMask = 0 };
                Native.SetProcessInformation(Native.GetCurrentProcess(), 4, ref info, Marshal.SizeOf(info));
            }
            catch (EntryPointNotFoundException) { } // older Windows does not have this, and does not need it
        }
    }
}
