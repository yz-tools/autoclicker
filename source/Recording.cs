using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Autoclicker
{
    public enum StepKind { Move, Down, Up, Wheel, SideWheel, KeyDown, KeyUp }

    /// <summary>One thing that happened, and when (in milliseconds after the start).</summary>
    public sealed class Step
    {
        public double At;
        public StepKind Kind;
        public int X, Y;            // everything except keys
        public MouseButton Button;  // Down, Up
        public int Amount;          // Wheel, SideWheel
        public Key Key;             // KeyDown, KeyUp

        public bool IsKey { get { return Kind == StepKind.KeyDown || Kind == StepKind.KeyUp; } }
    }

    /// <summary>One line of the script as the window shows it.</summary>
    public sealed class ScriptLine
    {
        public string Time { get; set; }
        public string Text { get; set; }
        public override string ToString() { return Time + "  " + Text; }
    }

    /// <summary>A recording: a list of steps that can be saved as a readable text file.</summary>
    public sealed class Recording
    {
        private const string FirstLine = "Autoclicker recording 1"; // the name of version 1.1, so that older recordings still open
        private const int LongestFile = 50 * 1024 * 1024;

        public readonly List<Step> Steps = new List<Step>();
        public string Screen = CurrentScreen();

        public double DurationMs { get { return Steps.Count == 0 ? 0 : Steps[Steps.Count - 1].At; } }
        public int Clicks { get { return Steps.Count(s => s.Kind == StepKind.Down); } }

        /// <summary>Key presses. A key that is held down types again and again, but counts once.</summary>
        public int KeyPresses
        {
            get
            {
                var down = new HashSet<int>();
                int n = 0;
                foreach (Step s in Steps)
                {
                    if (s.Kind == StepKind.KeyDown && down.Add(s.Key.Vk)) n++;
                    if (s.Kind == StepKind.KeyUp) down.Remove(s.Key.Vk);
                }
                return n;
            }
        }

        public bool Presses(int vk) { return Steps.Any(s => s.Kind == StepKind.KeyDown && s.Key.Vk == vk); }

        /// <summary>Every mix of Alt, Ctrl, Shift and Windows that is down at some moment, as Windows flags.</summary>
        public HashSet<uint> ModifierMixes()
        {
            var mixes = new HashSet<uint>();
            var down = new Dictionary<int, uint>();
            foreach (Step s in Steps.Where(s => s.IsKey && s.Key.Modifier != 0))
            {
                if (s.Kind == StepKind.KeyDown) down[s.Key.Vk] = s.Key.Modifier;
                else down.Remove(s.Key.Vk);
                mixes.Add(down.Values.Aggregate(0u, (a, b) => a | b));
            }
            mixes.Remove(0);
            return mixes;
        }

        /// <summary>The size and place of all screens together. Clicks only fit if this is still the same.</summary>
        public static string CurrentScreen()
        {
            return string.Join(" ", new[] { 76, 77, 78, 79 }.Select(i => Native.GetSystemMetrics(i).ToString(CultureInfo.InvariantCulture)).ToArray());
        }

        // ---------- Saving and opening ----------

        public void Save(string path)
        {
            var c = CultureInfo.InvariantCulture;
            var t = new StringBuilder();
            t.AppendLine(FirstLine);
            t.AppendLine("screen " + Screen);
            t.AppendLine("# Each line: the time in milliseconds, then what happens.");
            foreach (Step s in Steps)
            {
                t.Append(s.At.ToString("0.#", c)).Append(' ').Append(s.Kind.ToString().ToLowerInvariant()).Append(' ');
                if (s.IsKey) t.Append(s.Key.Save()).Append(' ').Append(s.Key.Name);
                else
                {
                    if (s.Kind == StepKind.Down || s.Kind == StepKind.Up) t.Append(s.Button.ToString().ToLowerInvariant()).Append(' ');
                    if (s.Kind == StepKind.Wheel || s.Kind == StepKind.SideWheel) t.Append(s.Amount.ToString(c)).Append(' ');
                    t.Append(s.X.ToString(c)).Append(' ').Append(s.Y.ToString(c));
                }
                t.AppendLine();
            }

            // Write next to it first, so that a full disk cannot destroy the old recording.
            string temp = path + ".new";
            File.WriteAllText(temp, t.ToString(), new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
        }

        /// <summary>Throws FormatException, with a message for the user, if the file is not a recording.</summary>
        public static Recording Load(string path)
        {
            if (new FileInfo(path).Length > LongestFile) throw new FormatException("This file is too big for a recording.");
            string[] lines = File.ReadAllLines(path);
            if (lines.Length == 0 || lines[0].Trim() != FirstLine) throw new FormatException("This file is not an Encore recording.");

            var r = new Recording { Screen = "" };
            double last = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line == "" || line[0] == '#') continue;
                if (line.StartsWith("screen ")) { r.Screen = line.Substring(7); continue; }

                Step s = Parse(line.Split(' '));
                if (s == null || s.At < last) throw new FormatException("Line " + (i + 1) + " of this recording is not right.");
                last = s.At;
                r.Steps.Add(s);
            }
            if (r.Steps.Count == 0) throw new FormatException("This recording is empty.");
            return r;
        }

        private static Step Parse(string[] p)
        {
            var s = new Step();
            const double longest = 7 * 24 * 60 * 60 * 1000.0;
            if (p.Length < 3 || !double.TryParse(p[0], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out s.At) || !(s.At <= longest)) return null;
            if (!TryName(p[1], out s.Kind)) return null;
            if (s.IsKey) return (s.Key = Key.Load(p[2])) != null ? s : null;

            int next = 2;
            if ((s.Kind == StepKind.Down || s.Kind == StepKind.Up) && !TryName(p[next++], out s.Button)) return null;
            if ((s.Kind == StepKind.Wheel || s.Kind == StepKind.SideWheel) && !TryNumber(p[next++], out s.Amount)) return null;
            return p.Length == next + 2 && TryNumber(p[next], out s.X) && TryNumber(p[next + 1], out s.Y) ? s : null;
        }

        private static bool TryNumber(string text, out int n)
        {
            return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n);
        }

        private static bool TryName<T>(string text, out T value) where T : struct
        {
            // Enum.TryParse also takes numbers, which have no meaning here.
            return Enum.TryParse(text, true, out value) && char.IsLetter(text[0]) && Enum.IsDefined(typeof(T), value);
        }

        // ---------- The script in plain words ----------

        private sealed class Entry
        {
            public double At;
            public string What, Where = "";
            public Step Down;
            public bool OnlyHelps; // a Shift, Ctrl or Alt that was used together with another key
        }

        public List<ScriptLine> Describe()
        {
            var entries = new List<Entry>();
            var buttons = new Dictionary<MouseButton, Entry>();
            var keys = new Dictionary<int, Entry>();
            Step lastWheel = null;

            foreach (Step s in Steps)
            {
                Entry e;
                switch (s.Kind)
                {
                    case StepKind.Down:
                        e = new Entry { At = s.At, Down = s, What = Mix(keys) + s.Button + " click", Where = " at " + s.X + ", " + s.Y };
                        entries.Add(e);
                        buttons[s.Button] = e;
                        break;

                    case StepKind.Up:
                        if (!buttons.TryGetValue(s.Button, out e)) break;
                        buttons.Remove(s.Button);
                        if (Math.Abs(s.X - e.Down.X) > 8 || Math.Abs(s.Y - e.Down.Y) > 8)
                        {
                            e.What = e.What.Replace(" click", " drag");
                            e.Where = " from " + e.Down.X + ", " + e.Down.Y + " to " + s.X + ", " + s.Y;
                        }
                        else if (s.At - e.At >= 500) e.What = e.What.Replace(" click", " hold") + " " + Seconds(s.At - e.At);
                        break;

                    case StepKind.Wheel:
                    case StepKind.SideWheel:
                        bool sameScroll = lastWheel != null && lastWheel.Kind == s.Kind && Math.Sign(lastWheel.Amount) == Math.Sign(s.Amount) && s.At - lastWheel.At < 500;
                        lastWheel = s;
                        if (sameScroll) break;
                        string way = s.Kind == StepKind.Wheel ? (s.Amount > 0 ? "up" : "down") : (s.Amount > 0 ? "right" : "left");
                        entries.Add(new Entry { At = s.At, What = Mix(keys) + "Scroll " + way });
                        break;

                    case StepKind.KeyDown:
                        if (keys.ContainsKey(s.Key.Vk)) break; // still held down
                        bool helper = s.Key.Modifier != 0;
                        e = new Entry { At = s.At, Down = s, What = (helper ? "" : Mix(keys)) + s.Key.Name };
                        entries.Add(e);
                        keys[s.Key.Vk] = e;
                        break;

                    case StepKind.KeyUp:
                        if (!keys.TryGetValue(s.Key.Vk, out e)) break;
                        keys.Remove(s.Key.Vk);
                        if (s.At - e.At >= 500) e.Where = ", hold " + Seconds(s.At - e.At);
                        break;
                }
            }

            if (entries.Count == 0 && Steps.Count > 0) entries.Add(new Entry { What = "Mouse movement only" });
            return entries.Where(e => !e.OnlyHelps).Select(e => new ScriptLine { Time = Seconds(e.At), Text = e.What + e.Where }).ToList();
        }

        /// <summary>"Ctrl + " while Ctrl is down. The line for Ctrl itself is then not needed any more.</summary>
        private static string Mix(Dictionary<int, Entry> keys)
        {
            string text = "";
            foreach (Entry e in keys.Values.Where(e => e.Down.Key.Modifier != 0).OrderBy(e => e.At))
            {
                e.OnlyHelps = true;
                text += e.Down.Key.Name + " + ";
            }
            return text;
        }

        public static string Seconds(double ms) { return (ms / 1000).ToString(ms < 10000 ? "0.00" : "0.0") + " s"; }
    }
}
