using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Autoclicker;

// Opens a small window, sends real clicks and keys to it, and checks what arrives.
// The presses only go out while the mouse is over this window and it is in front.
internal sealed class Pad : Form
{
    public struct Ev { public string What; public double At; public int X, Y; }
    public readonly List<Ev> Log = new List<Ev>();
    public int Moves;
    private readonly Stopwatch clock = Stopwatch.StartNew();

    public Pad()
    {
        Text = "Autoclicker test"; TopMost = true; Size = new Size(500, 300);
        StartPosition = FormStartPosition.CenterScreen; ImeMode = ImeMode.Disable;
        Controls.Add(new Label { Text = "Testing. Please do not touch the mouse for a moment.", AutoSize = true, Left = 20, Top = 20, Enabled = false });
    }

    protected override void WndProc(ref Message m)
    {
        string w = null;
        if (m.Msg == 0x200) Moves++;
        long l = m.LParam.ToInt64();
        switch (m.Msg)
        {
            case 0x201: case 0x203: w = "L down"; break;
            case 0x202: w = "L up"; break;
            case 0x204: case 0x206: w = "R down"; break;
            case 0x205: w = "R up"; break;
            case 0x207: case 0x209: w = "M down"; break;
            case 0x208: w = "M up"; break;
            case 0x20B: case 0x20D: w = "X" + ((m.WParam.ToInt64() >> 16) & 3) + " down"; break;
            case 0x20C: w = "X" + ((m.WParam.ToInt64() >> 16) & 3) + " up"; break;
            case 0x20A: w = "wheel " + (short)(m.WParam.ToInt64() >> 16); break;
            case 0x100: case 0x104: w = KeyName(m) + (((l >> 30) & 1) != 0 ? " repeat" : " down"); break;
            case 0x101: case 0x105: w = KeyName(m) + " up"; break;
        }
        if (w != null)
        {
            Point p = m.Msg >= 0x200 ? new Point((short)l, (short)(l >> 16)) : Point.Empty;
            if (m.Msg >= 0x200 && m.Msg != 0x20A) p = PointToScreen(p);
            lock (Log) Log.Add(new Ev { What = w, At = clock.Elapsed.TotalMilliseconds, X = p.X, Y = p.Y });
        }
        if (m.Msg == 0x104 || m.Msg == 0x105) return;
        base.WndProc(ref m);
    }

    private static string KeyName(Message m)
    {
        return ((Keys)(int)m.WParam) + ((((m.LParam.ToInt64() >> 24) & 1) != 0) ? "(ext)" : "");
    }
    public List<Ev> Take() { lock (Log) { var r = Log.ToList(); Log.Clear(); return r; } }
}


