using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using Autoclicker;

// The tab "Record and repeat": do something in the test window, let the app repeat it, and compare.
internal static partial class AppTests
{
    static Key X(int vk, bool ext) { return new Key(vk, (int)Native.MapVirtualKey((uint)vk, 0), ext); }
    static void Press(Key k, int ms) { Sender.Key(k, false); Thread.Sleep(ms); Sender.Key(k, true); Thread.Sleep(60); }
    static void Click(MouseButton b, int x, int y) { Sender.ButtonAt(b, false, x, y); Thread.Sleep(50); Sender.ButtonAt(b, true, x, y); Thread.Sleep(90); }

    static void DoSomething(int x, int y)
    {
        Click(MouseButton.Left, x, y);
        Sender.ButtonAt(MouseButton.Left, false, x, y);
        for (int i = 1; i <= 10; i++) { Sender.MoveTo(x + i * 6, y + i * 3); Thread.Sleep(15); }
        Sender.ButtonAt(MouseButton.Left, true, x + 60, y + 30); Thread.Sleep(80);
        Click(MouseButton.Right, x + 7, y + 11);
        Click(MouseButton.Back, x + 1, y + 1);
        Sender.WheelAt(-120, false, x, y); Thread.Sleep(60); Sender.WheelAt(-120, false, x, y); Thread.Sleep(60);
        Sender.Key(X(0xA1, false), false); Thread.Sleep(30); Press(X(0x57, false), 40); Sender.Key(X(0xA1, false), true); Thread.Sleep(60); // right Shift + W
        var e = new KeyTarget(new[] { X(0x45, false) }); e.Down();                                      // hold E, it types again and again
        for (int t = 0; t < 700; t += 15) { Thread.Sleep(15); e.KeepDown(t); }
        e.Up(); Thread.Sleep(60);
        Press(X(0x25, true), 40); Press(X(0x2D, true), 40);                                             // Left arrow, Insert
    }

    static string Compare(List<Pad.Ev> want, List<Pad.Ev> got, int at)
    {
        for (int i = 0; i < want.Count; i++)
        {
            Pad.Ev w = want[i], g = got[at + i];
            if (w.What != g.What) return "step " + i + ": " + w.What + " became " + g.What;
            if (w.X != g.X || w.Y != g.Y) return "step " + i + " " + w.What + ": place " + w.X + "," + w.Y + " became " + g.X + "," + g.Y;
            double late = (g.At - got[at].At) - (w.At - want[0].At);
            if (Math.Abs(late) > 30) return "step " + i + " " + w.What + ": " + late.ToString("0") + " ms off";
        }
        return "same";
    }

    static List<string> ScriptLines() { return El("Script").FindAll(TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>().Select(e => e.Current.Name).ToList(); }
    static void Invoke(string id) { ((InvokePattern)El(id).GetCurrentPattern(InvokePattern.Pattern)).Invoke(); }

    // What stands in the box for the file name in a window of Windows. Null as long as the box does not take keys.
    static string FileName()
    {
        try
        {
            var e = AutomationElement.FocusedElement;
            if (e == null || e.Current.ProcessId != proc.Id || e.Current.ClassName != "Edit") return null;
            return ((ValuePattern)e.GetCurrentPattern(ValuePattern.Pattern)).Current.Value;
        }
        catch (ElementNotAvailableException) { return null; }
    }

    // Keys that come too early get lost. So Enter comes only when the whole name is there, or a file could land in another folder.
    static void InDialog(string id, string title, string path)
    {
        Native.SetForegroundWindow(app); ClickOn(id);
        if (!WaitFor(delegate { return FileName() != null; }, 8000)) { Check(title, false, "the window did not open"); return; }
        string keys = "{HOME}+{END}" + System.Text.RegularExpressions.Regex.Replace(path, @"[+^%~(){}\[\]]", "{$0}"); bool there = false;
        for (int i = 0; i < 3 && !there; i++) { Thread.Sleep(300); SendKeys.SendWait(keys); there = WaitFor(delegate { return FileName() == path; }, 1500); }
        if (!there) Check(title, false, "the file name did not arrive: " + FileName());
        SendKeys.SendWait(there ? "{ENTER}" : "{ESC}{ESC}");
        WaitFor(delegate { return Native.FindWindow(null, title) == IntPtr.Zero; }, 5000); Thread.Sleep(300);
    }

    static void TestRecordTab()
    {
        Open(); Pick("TabRecord"); Thread.Sleep(200);
        var wa = Screen.PrimaryScreen.WorkingArea; var wr = win.Current.BoundingRectangle;
        Check("window fits on the screen", wr.Height <= wa.Height, wr.Width + "x" + wr.Height);
        Pad(delegate { pad.Size = new Size(260, 200); pad.Location = new Point(wa.Left, wa.Bottom - 200); });
        Shot("4-record-empty.png");
        Tap(0x75); Check("nothing to play yet", Status() == "Nothing is recorded yet. Click Record first.", Status());

        ClickOn("Record"); string s = Status(); Check("counts down", s.StartsWith("Recording starts in 3"), s);
        WaitFor(delegate { return Status().StartsWith("Recording. "); }, 5000);
        pad.Take(); int x = pad.Left + 80, y = pad.Top + 90;
        DoSomething(x, y);
        var want = pad.Take(); Shot("5-recording.png");
        ClickOn("RecordInfo"); Tap(0x51);                      // in the app itself: must not be recorded
        s = Status(); Tap(0x75); Thread.Sleep(200);
        Check("counts while recording", s == "Recording. 4 clicks, 5 keys. Press F6 to finish.", s);
        List<string> lines = ScriptLines(); Shot("6-recorded.png");
        string text = string.Join(" | ", lines.Select(l => l.Substring(l.IndexOf("  ") + 2)).ToArray());
        text = System.Text.RegularExpressions.Regex.Replace(text, "hold [0-9.]+ s", "hold N s");
        Check("script shows the steps", text == "Left click at " + x + ", " + y + " | Left drag from " + x + ", " + y + " to " + (x + 60) + ", " + (y + 30) + " | Right click at " + (x + 7) + ", " + (y + 11)
            + " | Back click at " + (x + 1) + ", " + (y + 1) + " | Scroll down | Right Shift + W | E, hold N s | Left arrow | Insert", text);

        Pick("StopCount"); Type("CountValue", "2"); Type("PauseValue", "300"); Pick("PauseMs");
        pad.Take(); pad.Moves = 0; Tap(0x75);
        WaitFor(delegate { return Status().StartsWith("Stopped"); }, 12000); Thread.Sleep(100);
        var got = pad.Take().Where(e => !e.What.StartsWith("F6")).ToList(); // letting go of the start key itself
        Check("repeats it 2 times", got.Count == want.Count * 2 && Status() == "Stopped. Repeated 2 times.", got.Count + " steps, " + want.Count + " recorded. " + Status());
        if (got.Count == want.Count * 2)
        {
            string a = Compare(want, got, 0), b = Compare(want, got, want.Count);
            Check("same steps, places and timing", a == "same" && b == "same", a + ", " + b);
            double gap = got[want.Count].At - got[want.Count - 1].At;
            Check("waits 300 ms in between", Math.Abs(gap - 300) < 30, gap.ToString("0") + " ms");
        }
        Check("repeats the mouse movement", pad.Moves >= 16, pad.Moves + " moves");

        Pick("StopNever"); Tap(0x75);
        bool held = WaitFor(delegate { return IsDown(0x45); }, 4000); Thread.Sleep(100); Shot("7-playing.png");
        Tap(0x75); Thread.Sleep(150);
        Check("F6 stops in the middle and lets go", held && !IsDown(0x45) && !IsDown(1) && Status().StartsWith("Stopped"), Status());

        // The app window lies on top of the recorded place.
        Pad(delegate { pad.TopMost = false; });
        var move = (TransformPattern)win.GetCurrentPattern(TransformPattern.Pattern);
        Native.SetForegroundWindow(app); move.Move(pad.Left, pad.Top - 100); Thread.Sleep(300); pad.Take();
        Tap(0x75); Thread.Sleep(500); s = Status();
        Check("waits if its own window is in the way", s.StartsWith("Paused.") && pad.Take().Count == 0, s);
        move.Move(wr.X, 0); Thread.Sleep(900); int n = pad.Take().Count;
        Check("goes on when the window is moved away", n > 3, n + " steps");
        Tap(0x75); Thread.Sleep(150);
        move.Move(wr.X, wr.Y); Pad(delegate { pad.TopMost = true; });

        // Pick a start/stop key that the recording presses itself.
        ClickOn("HotPick"); Press(X(0x2D, true), 40); Thread.Sleep(150); Press(X(0x2D, true), 40); Thread.Sleep(150);
        Check("refuses its own start/stop key in a recording", Status().StartsWith("This recording presses " + Name("HotPick")), Status());
        ClickOn("HotPick"); Tap(0x75);

        ClickOn("Record"); WaitFor(delegate { return Status().StartsWith("Recording. "); }, 5000); Tap(0x75); Thread.Sleep(200);
        Check("an empty recording does not replace the old one", Status().StartsWith("Nothing was recorded") && ScriptLines().SequenceEqual(lines), Status());

        // Files
        string file = Path.Combine(Path.GetTempPath(), "autoclicker-test-data", "copy.txt"), broken = Path.Combine(Path.GetTempPath(), "autoclicker-test-data", "broken.txt");
        InDialog("RecordSave", "Save the recording", file);
        Check("Save as makes a file", File.Exists(file) && File.ReadAllLines(file)[0] == "Autoclicker recording 1", "");
        ClickOn("RecordDelete"); WaitFor(delegate { return Native.FindWindow("#32770", "Encore Auto Clicker") != IntPtr.Zero; }, 5000); Thread.Sleep(300);
        Tap(0x59); Thread.Sleep(200);                          // Y for Yes
        Check("Delete asks and removes it", El("Script") == null && !File.Exists(Path.Combine(Path.GetTempPath(), "autoclicker-test-data", "recording.txt")), Status());
        File.WriteAllText(broken, "hello");
        InDialog("RecordOpen", "Open a recording", broken);
        Check("a wrong file gives a message", Status() == "This file is not an Encore recording.", Status());
        InDialog("RecordOpen", "Open a recording", file);
        Check("Open brings the recording back", El("Script") != null && ScriptLines().SequenceEqual(lines), Status());

        ((WindowPattern)win.GetCurrentPattern(WindowPattern.Pattern)).Close(); proc.WaitForExit(5000);
        Open();
        Check("tab and recording are remembered", El("Script") != null && ScriptLines().SequenceEqual(lines), Status());
    }
}
