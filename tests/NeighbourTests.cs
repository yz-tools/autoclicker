using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Autoclicker;

// Files next to the app. Downloads is full of files from strangers, and one of them could have the name of a part of Windows.
// The app must never start such a file. So a copy of the app gets harmless empty files with these names as neighbours.
internal static partial class AppTests
{
    static List<string> Loaded() { proc.Refresh(); return proc.Modules.Cast<ProcessModule>().Select(m => m.FileName).ToList(); }

    // Clicks for a moment, and opens and closes a window for files. The app loads most of its parts only when it needs them.
    static int UseIt()
    {
        Pick("TabClick"); Thread.Sleep(200); // the app opens with the last tab
        ToPad(true); Tap(0x75); Thread.Sleep(500); Tap(0x75); int clicks = N(pad.Take(), "L down");
        Pick("TabRecord"); Thread.Sleep(200); Native.SetForegroundWindow(app); ClickOn("RecordOpen");
        bool opened = WaitFor(delegate { return FileName() != null; }, 8000), closed = false;
        for (int i = 0; i < 5 && opened && !closed; i++)       // a key that comes too early gets lost
        {
            Thread.Sleep(300); SendKeys.SendWait("{ESC}");
            closed = WaitFor(delegate { return Native.FindWindow(null, "Open a recording") == IntPtr.Zero; }, 1000);
        }
        Thread.Sleep(300);
        return closed ? clicks : 0;
    }

    static void TestNeighbours()
    {
        var wa = Screen.PrimaryScreen.WorkingArea;
        Pad(delegate { pad.Size = new Size(260, 200); pad.Location = new Point(wa.Left, wa.Bottom - 200); pad.TopMost = true; });
        Open(); UseIt();
        var names = Loaded().Select(f => Path.GetFileName(f).ToLowerInvariant()).Where(n => n.EndsWith(".dll")).Distinct().ToList();
        proc.CloseMainWindow(); proc.WaitForExit(5000);

        string folder = Path.Combine(shots, "neighbours"), copy = Path.Combine(folder, Path.GetFileName(exe));
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder); File.Copy(exe, copy);
        foreach (string n in names) File.Copy(Path.Combine(shots, "empty.dll"), Path.Combine(folder, n));

        try
        {
            exe = copy; Open(); int clicks = UseIt();
            var wrong = Loaded().Where(f => Path.GetDirectoryName(f).Equals(folder, StringComparison.OrdinalIgnoreCase) && !f.Equals(copy, StringComparison.OrdinalIgnoreCase)).Select(Path.GetFileName).ToList();
            Check("works with empty files next to it", clicks > 0, names.Count + " files, " + clicks + " clicks");
            Check("loads nothing from its own folder", names.Count > 100 && wrong.Count == 0, wrong.Count == 0 ? "nothing" : string.Join(", ", wrong));
        }
        finally
        {
            if (!proc.HasExited) { proc.CloseMainWindow(); proc.WaitForExit(5000); }
            WaitFor(delegate { try { Directory.Delete(folder, true); return true; } catch (IOException) { } catch (UnauthorizedAccessException) { } return false; }, 5000);
        }
    }
}
