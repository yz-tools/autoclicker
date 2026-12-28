using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Autoclicker;

// Same presses as the real target, but only while our test window is under the mouse and in front.
internal sealed class Guarded : Target
{
    private readonly Target t; private readonly IntPtr hwnd; private readonly bool keys;
    public Guarded(Target t, IntPtr hwnd, bool keys) { this.t = t; this.hwnd = hwnd; this.keys = keys; }
    public override void Down() { t.Down(); }
    public override void Up() { t.Up(); }
    public override void KeepDown(double ms) { t.KeepDown(ms); }
    public override bool IsReady()
    {
        Native.POINT p; Native.GetCursorPos(out p);
        return Native.WindowFromPoint(p) == hwnd && (!keys || Native.GetForegroundWindow() == hwnd);
    }
}

internal static class Tests
{
    private static Pad pad; private static IntPtr hwnd; private static int bad;

    private static void Check(string name, bool ok, string info)
    {
        if (!ok) bad++;
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name + "   [" + info + "]");
    }
    private static Autoclicker.Key K(int vk, bool ext) { return new Autoclicker.Key(vk, (int)Native.MapVirtualKey((uint)vk, 0), ext); }
    private static Job Mouse(MouseButton b, bool hold, double every) { return new Job { Target = new Guarded(new MouseTarget(b), hwnd, false), Hold = hold, EveryMs = every }; }
    private static Job Keys(bool hold, double every, params Autoclicker.Key[] k) { return new Job { Target = new Guarded(new KeyTarget(k), hwnd, true), Hold = hold, EveryMs = every }; }

    private static List<Pad.Ev> Run(int max, double ms, int stopAfter, Action middle, params Job[] jobs)
    {
        pad.Take();
        var done = new ManualResetEvent(false);
        var r = new Runner(jobs.ToList(), max, ms);
        r.Finished += delegate { done.Set(); };
        r.Start();
        if (middle != null) middle();
        if (stopAfter > 0) { Thread.Sleep(stopAfter); r.Stop(); }
        if (!done.WaitOne(15000)) { r.Stop(); Check("run finished in time", false, "timeout"); }
        Thread.Sleep(150);
        return pad.Take();
    }
    private static int N(List<Pad.Ev> l, string w) { return l.Count(e => e.What == w); }
    private static string Short(List<Pad.Ev> l) { return string.Join(", ", l.Take(8).Select(e => e.What).ToArray()) + (l.Count > 8 ? " ... " + l.Last().What : ""); }
    private static bool IsDown(int vk) { return (Native.GetAsyncKeyState(vk) & 0x8000) != 0; }

    private static string Problem(params string[] lines)
    {
        string file = Path.GetTempFileName();
        try { File.WriteAllLines(file, lines); Recording.Load(file); return "none"; }
        catch (FormatException e) { return e.Message; }
        finally { File.Delete(file); }
    }

    private static void RecordingFiles()
    {
        const string head = "Autoclicker recording 1";
        var r = new Recording();
        r.Steps.Add(new Step { At = 0, Kind = StepKind.Move, X = -5, Y = 7 });
        r.Steps.Add(new Step { At = 10.5, Kind = StepKind.KeyDown, Key = K(0xA2, false) });
        r.Steps.Add(new Step { At = 20, Kind = StepKind.KeyDown, Key = K(0xA0, false) });
        r.Steps.Add(new Step { At = 30, Kind = StepKind.Down, Button = MouseButton.Forward, X = 1, Y = 2 });
        r.Steps.Add(new Step { At = 40, Kind = StepKind.Up, Button = MouseButton.Forward, X = 100, Y = 2 });
        r.Steps.Add(new Step { At = 50, Kind = StepKind.KeyUp, Key = K(0xA0, false) });
        r.Steps.Add(new Step { At = 60, Kind = StepKind.KeyUp, Key = K(0xA2, false) });
        r.Steps.Add(new Step { At = 70, Kind = StepKind.SideWheel, Amount = -120, X = 1, Y = 2 });
        string a = Path.GetTempFileName(), b = Path.GetTempFileName();
        r.Save(a); Recording.Load(a).Save(b);
        Check("a recording survives saving and opening", File.ReadAllText(a) == File.ReadAllText(b) && Recording.Load(a).Steps.Count == 8, "");
        File.Delete(a); File.Delete(b);
        string script = string.Join(" | ", r.Describe().Select(x => x.Text).ToArray());
        Check("the script is readable", script == "Ctrl + Shift + Forward drag from 1, 2 to 100, 2 | Scroll left", script);
        Check("finds the mixes of Ctrl and Shift", r.ModifierMixes().SetEquals(new uint[] { 2, 6 }), "");

        Check("refuses another kind of file", Problem("hello") == "This file is not an Autoclicker recording." && Problem() == "This file is not an Autoclicker recording.", "");
        Check("refuses an empty recording", Problem(head) == "This recording is empty.", "");
        foreach (string wrong in new[] { "x move 1 2", "5 move 1", "5 move 1 2 3", "5 jump 1 2", "5 0 1 2", "5 down top 1 2", "5 down 7 1 2", "-5 move 1 2", "5 keydown 999,1,0", "5 keydown", "99999999999 move 1 2", "5 move 1 99999999999" })
            Check("refuses \"" + wrong + "\"", Problem(head, "0 move 1 1", wrong) == "Line 3 of this recording is not right.", "");
        Check("refuses time that runs backwards", Problem(head, "9 move 1 1", "5 move 1 1").StartsWith("Line 3"), "");
    }

    private static void All()
    {
        RecordingFiles();
        List<Pad.Ev> l;
        l = Run(20, 0, 0, null, Mouse(MouseButton.Left, false, 50));
        double avg = l.Count > 2 ? (l.Last(e => e.What == "L down").At - l.First(e => e.What == "L down").At) / 19 : 0;
        Check("20 left clicks, 50 ms apart", N(l, "L down") == 20 && N(l, "L up") == 20 && Math.Abs(avg - 50) < 3, N(l, "L down") + " down, " + N(l, "L up") + " up, " + avg.ToString("0.0") + " ms apart");
        Check("test window is in front", Native.GetForegroundWindow() == hwnd, "needed for the key tests");

        l = Run(5, 0, 0, null, Mouse(MouseButton.Right, false, 60));
        Check("5 right clicks", N(l, "R down") == 5 && N(l, "R up") == 5, Short(l));
        l = Run(5, 0, 0, null, Mouse(MouseButton.Middle, false, 60));
        Check("5 middle clicks", N(l, "M down") == 5 && N(l, "M up") == 5, Short(l));

        l = Run(10, 0, 0, null, Keys(false, 60, K(0x45, false)));
        Check("press E 10 times", N(l, "E down") == 10 && N(l, "E up") == 10, Short(l));
        l = Run(3, 0, 0, null, Keys(false, 60, K(0x25, true)));
        Check("press Left arrow 3 times", N(l, "Left(ext) down") == 3 && N(l, "Left(ext) up") == 3, Short(l));
        l = Run(3, 0, 0, null, Keys(false, 60, K(0xBF, false)));
        Check("press / 3 times", N(l, "OemQuestion down") == 3, Short(l));
        l = Run(3, 0, 0, null, Keys(false, 60, K(0x20, false)));
        Check("press Space 3 times", N(l, "Space down") == 3, Short(l));

        l = Run(0, 1500, 0, delegate { Thread.Sleep(700); Check("  E is down in the middle", IsDown(0x45), ""); }, Keys(true, 0, K(0x45, false)));
        Check("hold E for 1.5 s", N(l, "E down") == 1 && N(l, "E repeat") > 5 && N(l, "E up") == 1 && l.Last().What == "E up" && Math.Abs(l.Last().At - l[0].At - 1500) < 60, N(l, "E repeat") + " repeats, held " + (l.Last().At - l[0].At).ToString("0") + " ms");
        Check("  E is let go at the end", !IsDown(0x45), "");

        l = Run(0, 0, 600, null, Keys(true, 0, K(0x10, false), K(0x57, false)));
        Check("hold Shift + W, then Stop", l.Count > 3 && l[0].What == "ShiftKey down" && l[1].What == "W down" && l.Last().What == "ShiftKey up" && !IsDown(0x10) && !IsDown(0x57), Short(l));

        l = Run(0, 0, 500, null, Mouse(MouseButton.Left, true, 0));
        Check("hold left button, then Stop", N(l, "L down") == 1 && N(l, "L up") == 1 && !IsDown(1), Short(l));

        l = Run(0, 0, 400, delegate { Thread.Sleep(300); new MouseTarget(MouseButton.Left).Up(); }, Mouse(MouseButton.Left, true, 0));
        Check("real click in the middle: hold goes on", N(l, "L down") == 2 && N(l, "L up") == 2 && !IsDown(1), Short(l));

        l = Run(10, 0, 0, null, Mouse(MouseButton.Left, false, 60), Keys(true, 0, K(0x57, false)));
        Check("hold W and click 10 times together", N(l, "L down") == 10 && N(l, "W down") == 1 && N(l, "W up") == 1 && !IsDown(0x57), Short(l));

        foreach (double every in new double[] { 10, 5 })
        {
            l = Run(0, 2000, 0, null, Mouse(MouseButton.Left, false, every));
            int c = N(l, "L down"); double want = 2000 / every;
            Check("speed " + every + " ms", c > want * 0.9 && c < want * 1.1 && c == N(l, "L up"), c / 2 + " clicks per second");
        }

        Native.POINT p; Native.GetCursorPos(out p);
        Check("no click on our own window", !new MouseTarget(MouseButton.Left).IsReady(), "");
        Check("no key in our own window", !new KeyTarget(new[] { K(0x45, false) }).IsReady(), "");
    }

    [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();

    [STAThread]
    private static int Main()
    {
        SetProcessDPIAware();
        Point before = Cursor.Position;
        pad = new Pad(); 
        pad.Shown += delegate
        {
            hwnd = pad.Handle;
            Cursor.Position = new Point(pad.Left + pad.Width / 2, pad.Top + pad.Height / 2);
            pad.Activate();
            new Thread(delegate() { 
                try { Thread.Sleep(400); All(); }
                catch (Exception ex) { bad++; Console.WriteLine("FAIL  " + ex); }
                pad.Invoke((Action)pad.Close); }) { IsBackground = true }.Start();
        };
        Application.Run(pad);
        Cursor.Position = before;
        Console.WriteLine(bad == 0 ? "ALL PASSED" : bad + " FAILED");
        return bad;
    }
}
