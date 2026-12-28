using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using Autoclicker;

// Starts the real EncoreAutoClicker.exe, uses its window like a person would, and checks what a second window receives.
internal static partial class AppTests
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    static Pad pad; static IntPtr padHwnd; static int bad; static string exe, shots;
    static AutomationElement win; static IntPtr app; static Process proc;

    static void Check(string name, bool ok, string info) { if (!ok) bad++; Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name + "   [" + info + "]"); }
    static int N(List<Pad.Ev> l, string w) { return l.Count(e => e.What == w); }
    static bool IsDown(int vk) { return (Native.GetAsyncKeyState(vk) & 0x8000) != 0; }
    static AutomationElement El(string id) { return win.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id)); }
    static void Pick(string id) { ((SelectionItemPattern)El(id).GetCurrentPattern(SelectionItemPattern.Pattern)).Select(); }
    static void Flip(string id, bool on) { var t = (TogglePattern)El(id).GetCurrentPattern(TogglePattern.Pattern); if ((t.Current.ToggleState == ToggleState.On) != on) t.Toggle(); }
    static void Type(string id, string v) { ((ValuePattern)El(id).GetCurrentPattern(ValuePattern.Pattern)).SetValue(v); }
    static string Status() { return El("Status").Current.Name; }
    static string Name(string id) { return El(id).Current.Name; }
    static Key K(int vk) { return new Key(vk, (int)Native.MapVirtualKey((uint)vk, 0), false); }
    static void Tap(params int[] vk) { var t = new KeyTarget(vk.Select(K)); t.Down(); Thread.Sleep(40); t.Up(); Thread.Sleep(120); }
    static void MoveTo(string id) { var r = El(id).Current.BoundingRectangle; Cursor.Position = new Point((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2)); }
    static void ClickOn(string id) { MoveTo(id); Thread.Sleep(80); var m = new MouseTarget(MouseButton.Left); m.Down(); Thread.Sleep(40); m.Up(); Thread.Sleep(200); }
    static void ToPad(bool click)
    {
        Cursor.Position = new Point(pad.Left + pad.Width / 2, pad.Top + pad.Height / 2); Thread.Sleep(60);
        if (click) { var m = new MouseTarget(MouseButton.Left); m.Down(); Thread.Sleep(30); m.Up(); Thread.Sleep(150); }
        pad.Take();
    }
    static bool WaitFor(Func<bool> f, int ms) { var s = Stopwatch.StartNew(); while (s.ElapsedMilliseconds < ms) { if (f()) return true; Thread.Sleep(40); } return false; }
    static void Shot(string file)
    {
        var r = win.Current.BoundingRectangle;
        using (var b = new Bitmap((int)r.Width, (int)r.Height)) { using (var g = Graphics.FromImage(b)) g.CopyFromScreen((int)r.X, (int)r.Y, 0, 0, b.Size); b.Save(Path.Combine(shots, file)); }
    }
    static void Open()
    {
        proc = Process.Start(exe);
        WaitFor(delegate { proc.Refresh(); return proc.HasExited || proc.MainWindowHandle != IntPtr.Zero; }, 8000);
        if (proc.HasExited) throw new Exception("The app closed itself right after the start.");
        app = proc.MainWindowHandle;
        WaitFor(delegate { win = AutomationElement.FromHandle(app); return El("Go") != null; }, 5000); // a new window can still be empty
        Native.SetForegroundWindow(app); Thread.Sleep(400);
    }
    static void Pad(Action a) { pad.Invoke(a); Thread.Sleep(150); }

    static void TestClickTab()
    {
        Open();
        var wa = Screen.PrimaryScreen.WorkingArea; var wr = win.Current.BoundingRectangle;
        Check("window fits on the screen", wr.Height <= wa.Height && wr.Width <= wa.Width, wr.Width + "x" + wr.Height + " on " + wa.Width + "x" + wa.Height);
        Shot("1-start.png");
        // Put the test window in a corner so that both windows can be reached.
        Pad(delegate { pad.Size = new Size(220, 160); pad.Location = new Point(wa.Left, wa.Bottom - 160); });
        Process second = Process.Start(exe); 
        Check("second copy closes itself", second.WaitForExit(5000) && !proc.HasExited, "");

        Pick("StopCount"); Type("CountValue", "20"); Type("MouseEvery", "50");
        Check("hint shows the speed", Name("MouseHint") == "20 clicks per second", Name("MouseHint"));
        ToPad(true); Tap(0x75);
        WaitFor(delegate { return Status().StartsWith("Stopped"); }, 4000);
        var l = pad.Take();
        Check("F6 starts, 20 clicks, stops by itself", N(l, "L down") == 20 && N(l, "L up") == 20, Status());

        Type("MouseEvery", "abc"); Tap(0x75);
        Check("wrong number gives a message", Status() == "Check the time between clicks.", Status());
        Type("MouseEvery", "0,1"); Pick("MouseSec");
        Check("comma works, 0,1 sec", Name("MouseHint") == "10 clicks per second", Name("MouseHint"));

        Flip("KeyOn", true);
        // Under a Chinese input method Windows hides the real key. Try that too.
        ClickOn("KeyPick"); Check("waits for a key", Name("KeyPick") == "Press a key now", Name("KeyPick"));
        Tap(0x75); Check("F6 is refused as key to press", Status().Contains("start/stop key"), Status());
        PostMessage(app, 0x50, IntPtr.Zero, (IntPtr)0x08040804); Thread.Sleep(400);
        ClickOn("KeyPick"); Tap(0x45);
        Check("pick E with Chinese input", Name("KeyPick").ToUpper() == "E", Name("KeyPick"));
        PostMessage(app, 0x50, IntPtr.Zero, (IntPtr)0x04094409); Thread.Sleep(200);
        ClickOn("KeyPick"); Tap(0x57, 0x10);
        Check("pick W with Shift", Name("KeyPick") == "Shift + W", Name("KeyPick"));
        ClickOn("HotPick"); Tap(0x41);
        Check("A is refused as start/stop key", Status().StartsWith("Pick F1") && Name("HotPick") == "F6", Status());

        Pick("KeyHold"); Pick("StopNever"); Thread.Sleep(100); Shot("2-both.png");
        ToPad(true); Tap(0x75); Thread.Sleep(700);
        bool held = IsDown(0x10) && IsDown(0x57); string s = Status(); Shot("3-running.png");
        Tap(0x75); Thread.Sleep(200); l = pad.Take();
        Check("holds Shift + W while clicking", held && N(l, "L down") >= 6, N(l, "L down") + " clicks, " + s);
        Check("F6 stops it although Shift is held", Status().StartsWith("Stopped") && !IsDown(0x10) && !IsDown(0x57), Status());

        // The Start button: countdown, waits while the mouse is over the app, and Stop can be clicked.
        Flip("KeyOn", false); ClickOn("Go"); s = Status(); 
        Check("Start button counts down", s.StartsWith("Starting in 3"), s);
        WaitFor(delegate { return Status().StartsWith("Paused"); }, 4500);
        Check("pauses over its own window", Status().StartsWith("Paused. Move"), Status());
        ToPad(false); Thread.Sleep(600); l = pad.Take();
        Check("clicks after the mouse moves away", N(l, "L down") >= 5, N(l, "L down") + " clicks");
        ClickOn("Go"); Thread.Sleep(200);
        Check("Stop button can be clicked", Status().StartsWith("Stopped"), Status());

        // Hidden behind a full-screen window, like a game.
        Pick("MouseMs"); Type("MouseEvery", "10"); Pick("StopTime"); Type("TimeValue", "2");
        Pad(delegate { pad.Tag = pad.Bounds; pad.Bounds = Screen.PrimaryScreen.Bounds; });
        ToPad(true); Tap(0x75); Thread.Sleep(2400); l = pad.Take();
        Check("full speed behind a full-screen window, stops after 2 s", N(l, "L down") > 185 && N(l, "L down") < 215, N(l, "L down") + " clicks (200 wanted)");
        Pad(delegate { pad.Bounds = (Rectangle)pad.Tag; });

        // Closing the app must let the key go, and the choices must still be there next time.
        Flip("MouseOn", false); Flip("KeyOn", true); Pick("StopNever");
        ToPad(true); Tap(0x75); Thread.Sleep(300); held = IsDown(0x57);
        ((WindowPattern)win.GetCurrentPattern(WindowPattern.Pattern)).Close();
        bool closed = proc.WaitForExit(5000);
        Check("closing the app lets the keys go", held && closed && !IsDown(0x57) && !IsDown(0x10), "was held: " + held);
        Open();
        Check("choices are remembered", Name("KeyPick") == "Shift + W" && ((ValuePattern)El("MouseEvery").GetCurrentPattern(ValuePattern.Pattern)).Current.Value == "10", Name("KeyPick"));
    }

    [STAThread]
    static int Main(string[] a)
    {
        SetProcessDPIAware(); exe = a[0]; shots = a[1];
        string data = Path.Combine(Path.GetTempPath(), "autoclicker-test-data");
        if (Directory.Exists(data)) Directory.Delete(data, true);
        Environment.SetEnvironmentVariable("AUTOCLICKER_DATA", data); // do not touch the choices of the user
        foreach (string name in new[] { "EncoreAutoClicker", "Autoclicker" }) // the second is version 1.1, which uses F6 too
            if (Process.GetProcessesByName(name).Length > 0) { Console.WriteLine("Close " + name + " first."); return 1; }
        Point before = Cursor.Position; pad = new Pad();
        pad.Shown += delegate
        {
            padHwnd = pad.Handle;
            new Thread(delegate()
            {
                try { if (a[2] == "record") TestRecordTab(); else if (a[2] == "neighbours") TestNeighbours(); else TestClickTab(); } catch (Exception ex) { bad++; Console.WriteLine("FAIL  " + ex); }
                finally // no copy was open before the tests, so every copy that is open now belongs to them
                {
                    foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe))) { p.CloseMainWindow(); if (!p.WaitForExit(3000)) p.Kill(); }
                }
                pad.Invoke((Action)pad.Close);
            }) { IsBackground = true }.Start();
        };
        Application.Run(pad); Cursor.Position = before;
        Console.WriteLine(bad == 0 ? "ALL PASSED" : bad + " FAILED");
        return bad;
    }
}
