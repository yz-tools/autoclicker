using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle("Encore Auto Clicker")]
[assembly: AssemblyProduct("Encore Auto Clicker")]
[assembly: AssemblyVersion("1.2.1.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace Autoclicker
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            // Windows and .NET look for their own parts next to the app first. In Downloads, a bad file could wait
            // there with the right name. So from now on they only look in the folder of Windows.
            Native.SetDefaultDllDirectories(Native.LOAD_LIBRARY_SEARCH_SYSTEM32);
            Open();
        }

        [MethodImpl(MethodImplOptions.NoInlining)] // or parts of the window are loaded before the line above runs
        private static void Open()
        {
            bool first;
            using (new Mutex(true, "EncoreAutoClicker.OneWindow", out first))
            {
                if (!first)
                {
                    // Already open: two copies would fight over the start/stop key.
                    IntPtr other = Native.FindWindow(null, "Encore Auto Clicker");
                    if (other != IntPtr.Zero) { Native.ShowWindow(other, 9); Native.SetForegroundWindow(other); }
                    return;
                }
                var app = new Application();
                app.Run(new MainWindow().Window);
            }
        }
    }

    /// <summary>The window, and the tab "Click and hold". The tab "Record and repeat" is in RecordTab.cs.</summary>
    internal sealed partial class MainWindow
    {
        private const double FastestMs = 5;
        private const double LongestMs = 24 * 60 * 60 * 1000.0;

        public readonly Window Window;
        private readonly Settings settings = Settings.Load();
        private readonly DispatcherTimer timer;
        private IntPtr hwnd;
        private bool loading = true;

        private Runner runner;
        private List<Job> jobs = new List<Job>();
        private DateTime countdownEnd;
        private bool countingDown;
        private Action afterCountdown;

        private Button picking;                      // the button that waits for a key, or null
        private readonly List<Key> picked = new List<Key>();
        private string problem;                      // a message that stays until the user changes something

        public MainWindow()
        {
            using (var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Window.xaml"))
                Window = (Window)XamlReader.Load(xaml);

            UseWindowsColours();
            ShowSettings();
            ConnectControls();
            ConnectRecordTab();
            loading = false;

            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += delegate { Tick(); };

            Window.SourceInitialized += delegate
            {
                hwnd = new WindowInteropHelper(Window).Handle;
                int dark = IsDark ? 1 : 0;
                Native.DwmSetWindowAttribute(hwnd, 20, ref dark, 4); // dark title bar
                RegisterHotkey();
                Refresh();
            };
            ComponentDispatcher.ThreadFilterMessage += OnMessage;

            // Whatever happens, never leave a key or button pressed.
            Window.Closing += delegate { StopEverything(); ReadSettings(); settings.Save(); };
            AppDomain.CurrentDomain.UnhandledException += delegate { StopNow(); };
            AppDomain.CurrentDomain.ProcessExit += delegate { StopNow(); };
            SystemEvents.SessionSwitch += delegate { Window.Dispatcher.BeginInvoke((Action)StopEverything); };
        }

        // ---------- Finding the controls ----------

        private T Get<T>(string name) where T : class { return (T)Window.FindName(name); }
        private bool IsOn(string name) { return Get<ToggleButton>(name).IsChecked == true; }
        private string Text(string name) { return Get<TextBox>(name).Text; }

        private string Chosen(string prefix, params string[] options)
        {
            return options.First(o => o == options[options.Length - 1] || IsOn(prefix + o));
        }

        private void Choose(string prefix, string value, params string[] options)
        {
            if (!options.Contains(value)) value = options[0];
            Get<RadioButton>(prefix + value).IsChecked = true;
        }

        // ---------- Settings to window and back ----------

        private void ShowSettings()
        {
            Get<CheckBox>("MouseOn").IsChecked = settings["mouse.on"] == "1";
            Choose("Mouse", settings["mouse.button"], "Left", "Right", "Middle");
            Choose("Mouse", settings["mouse.do"], "Press", "Hold");
            Choose("Mouse", settings["mouse.unit"], "Ms", "Sec", "Min");
            Get<TextBox>("MouseEvery").Text = settings["mouse.every"];

            Get<CheckBox>("KeyOn").IsChecked = settings["key.on"] == "1";
            Choose("Key", settings["key.do"], "Press", "Hold");
            Choose("Key", settings["key.unit"], "Ms", "Sec", "Min");
            Get<TextBox>("KeyEvery").Text = settings["key.every"];

            Choose("Stop", settings["stop"], "Never", "Count", "Time");
            Choose("Time", settings["stop.unit"], "Sec", "Min");
            Get<TextBox>("CountValue").Text = settings["stop.count"];
            Get<TextBox>("TimeValue").Text = settings["stop.time"];

            Choose("Tab", settings["tab"], "Click", "Record");
            Choose("Pause", settings["repeat.unit"], "Ms", "Sec", "Min");
            Get<TextBox>("PauseValue").Text = settings["repeat.pause"];
        }

        private void ReadSettings()
        {
            settings["mouse.on"] = IsOn("MouseOn") ? "1" : "0";
            settings["mouse.button"] = Chosen("Mouse", "Left", "Right", "Middle");
            settings["mouse.do"] = Chosen("Mouse", "Press", "Hold");
            settings["mouse.unit"] = Chosen("Mouse", "Ms", "Sec", "Min");
            settings["mouse.every"] = Text("MouseEvery");

            settings["key.on"] = IsOn("KeyOn") ? "1" : "0";
            settings["key.do"] = Chosen("Key", "Press", "Hold");
            settings["key.unit"] = Chosen("Key", "Ms", "Sec", "Min");
            settings["key.every"] = Text("KeyEvery");

            settings["stop"] = Chosen("Stop", "Never", "Count", "Time");
            settings["stop.unit"] = Chosen("Time", "Sec", "Min");
            settings["stop.count"] = Text("CountValue");
            settings["stop.time"] = Text("TimeValue");

            settings["tab"] = Chosen("Tab", "Click", "Record");
            settings["repeat.unit"] = Chosen("Pause", "Ms", "Sec", "Min");
            settings["repeat.pause"] = Text("PauseValue");
        }

        private void ConnectControls()
        {
            RoutedEventHandler changed = delegate { Changed(); };
            foreach (string name in new[] { "MouseOn", "KeyOn" })
            {
                Get<CheckBox>(name).Checked += changed;
                Get<CheckBox>(name).Unchecked += changed;
            }
            foreach (string name in new[] { "MouseLeft", "MouseRight", "MouseMiddle", "MousePress", "MouseHold", "MouseMs", "MouseSec", "MouseMin",
                                            "KeyPress", "KeyHold", "KeyMs", "KeySec", "KeyMin", "StopNever", "StopCount", "StopTime", "TimeSec", "TimeMin",
                                            "TabClick", "TabRecord", "PauseMs", "PauseSec", "PauseMin" })
                Get<RadioButton>(name).Checked += changed;
            foreach (string name in new[] { "MouseEvery", "KeyEvery", "CountValue", "TimeValue", "PauseValue" })
            {
                TextBox box = Get<TextBox>(name);
                box.TextChanged += delegate { Changed(); };
                box.GotKeyboardFocus += delegate { box.SelectAll(); };
            }

            Get<Button>("Go").Click += delegate { Toggle(true); };
            Get<Button>("KeyPick").Click += delegate { StartPicking("KeyPick"); };
            Get<Button>("HotPick").Click += delegate { StartPicking("HotPick"); };
            Window.PreviewMouseDown += delegate { StopPicking(); };
            Window.Deactivated += delegate { StopPicking(); };
        }

        private void Changed()
        {
            if (loading) return;
            problem = null;
            Refresh();
        }

        // ---------- Checking the numbers ----------

        /// <summary>Time between two presses, or -1 if the user typed something that does not work.</summary>
        private double EveryMs(string prefix)
        {
            double n = Settings.Number(Text(prefix + "Every"));
            double ms = n * Settings.UnitMs(Chosen(prefix, "Ms", "Sec", "Min"));
            return n > 0 && ms >= FastestMs && ms <= LongestMs ? ms : -1;
        }

        private int MaxCount()
        {
            double n = Settings.Number(Text("CountValue"));
            return n >= 1 && n == Math.Floor(n) ? (int)n : -1;
        }

        private double MaxMs()
        {
            double ms = Settings.Number(Text("TimeValue")) * Settings.UnitMs(Chosen("Time", "Sec", "Min"));
            return ms >= 100 && ms <= 7 * LongestMs ? ms : -1;
        }

        private string FindProblem()
        {
            string wrong = OnRecordTab ? FindRecordProblem() : FindClickProblem();
            if (wrong != null) return wrong;
            if (IsOn("StopCount") && MaxCount() < 0) return "Type a whole number of times, for example 100.";
            if (IsOn("StopTime") && MaxMs() < 0) return "Check the time after which it stops.";
            return null;
        }

        private string FindClickProblem()
        {
            bool mouse = IsOn("MouseOn"), key = IsOn("KeyOn");
            bool mousePress = mouse && IsOn("MousePress"), keyPress = key && IsOn("KeyPress");

            if (!mouse && !key) return "Switch on the mouse, the keyboard, or both.";
            if (mousePress && EveryMs("Mouse") < 0) return "Check the time between clicks.";
            if (keyPress && EveryMs("Key") < 0) return "Check the time between key presses.";
            if (key && settings.Keys.Any(k => k.Vk == settings.Hotkey.Vk))
                return settings.Hotkey.Name + " is your start/stop key. Pick another key to press.";
            if (IsOn("StopCount") && !mousePress && !keyPress)
                return "Holding has no count. Choose \u201CAfter some time\u201D or \u201CWhen I stop it\u201D.";
            return null;
        }

        // ---------- Start and stop ----------

        private bool Running { get { return runner != null; } }
        private bool Busy { get { return Running || IsRecording || countingDown; } }

        /// <param name="fromButton">The Start button gives 3 seconds to move the mouse to the right place.</param>
        private void Toggle(bool fromButton)
        {
            if (Running) { StopNow(); return; }
            if (IsRecording) { FinishRecording(); return; }
            if (countingDown) { CancelCountdown(); return; }

            StopPicking();
            problem = FindProblem();
            if (problem != null) { Refresh(); return; }

            if (fromButton) CountDown(StartNow);
            else StartNow();
        }

        private void CountDown(Action then)
        {
            afterCountdown = then;
            countingDown = true;
            countdownEnd = DateTime.UtcNow.AddSeconds(3);
            timer.Start();
            Refresh();
        }

        private void CancelCountdown()
        {
            countingDown = false;
            timer.Stop();
            Refresh();
        }

        private void StartNow()
        {
            ReadSettings();
            settings.Save();

            jobs = OnRecordTab ? RecordJobs() : ClickJobs();
            if (!RegisterHotkeyWithModifiers(OnRecordTab ? recording.ModifierMixes() : ClickMixes()))
            {
                problem = "Another program uses " + settings.Hotkey.Name + " together with the keys you want to press. Pick another start/stop key.";
                timer.Stop();
                Refresh();
                return;
            }

            var r = new Runner(jobs, IsOn("StopCount") ? MaxCount() : 0, IsOn("StopTime") ? MaxMs() : 0);
            r.Finished += delegate { Window.Dispatcher.BeginInvoke((Action)delegate { WhenFinished(r); }); };
            runner = r;
            r.Start();
            timer.Start();
            Refresh();
        }

        private List<Job> ClickJobs()
        {
            var list = new List<Job>();
            if (IsOn("MouseOn"))
                list.Add(new Job
                {
                    Target = new MouseTarget((MouseButton)Enum.Parse(typeof(MouseButton), settings["mouse.button"])),
                    Hold = IsOn("MouseHold"), EveryMs = EveryMs("Mouse")
                });
            if (IsOn("KeyOn"))
                list.Add(new Job { Target = new KeyTarget(settings.Keys), Hold = IsOn("KeyHold"), EveryMs = EveryMs("Key") });
            return list;
        }

        /// <summary>The mix of Alt, Ctrl and Shift that we are about to press ourselves.</summary>
        private HashSet<uint> ClickMixes()
        {
            uint mix = 0;
            if (IsOn("KeyOn")) foreach (Key k in settings.Keys) mix |= k.Modifier;
            return new HashSet<uint> { mix };
        }

        private void StopEverything()
        {
            if (countingDown) CancelCountdown();
            if (IsRecording) FinishRecording();
            StopNow();
        }

        private void StopNow()
        {
            Runner r = runner;
            if (r != null) r.Stop();
        }

        private void WhenFinished(Runner r)
        {
            if (runner != r) return;
            runner = null;
            timer.Stop();
            UnregisterHotkeyWithModifiers();
            Refresh();
        }

        private void Tick()
        {
            if (countingDown && DateTime.UtcNow >= countdownEnd) { countingDown = false; afterCountdown(); }
            else Refresh();
        }

        // ---------- The start/stop key ----------

        private bool RegisterHotkey()
        {
            Native.UnregisterHotKey(hwnd, 1);
            bool ok = Native.RegisterHotKey(hwnd, 1, Native.MOD_NOREPEAT, (uint)settings.Hotkey.Vk);
            if (!ok) problem = settings.Hotkey.Name + " is used by another program. Pick another start/stop key.";
            return ok;
        }

        /// <summary>
        /// While we hold Shift, pressing F6 counts as Shift+F6 for Windows. So while running,
        /// listen to the key together with every mix of Alt (1), Ctrl (2), Shift (4) and Windows (8) too.
        /// Returns false if a mix that we are about to press ourselves is taken.
        /// </summary>
        private bool RegisterHotkeyWithModifiers(ICollection<uint> ours)
        {
            bool ok = true;
            for (uint mix = 1; mix <= 15; mix++)
                if (!Native.RegisterHotKey(hwnd, 100 + (int)mix, mix | Native.MOD_NOREPEAT, (uint)settings.Hotkey.Vk) && ours.Contains(mix)) ok = false;
            if (!ok) UnregisterHotkeyWithModifiers();
            return ok;
        }

        private void UnregisterHotkeyWithModifiers()
        {
            for (int mix = 1; mix <= 15; mix++) Native.UnregisterHotKey(hwnd, 100 + mix);
        }

        // ---------- Picking a key ----------

        private void StartPicking(string button)
        {
            if (Busy) return;
            StopPicking();
            problem = null;
            picked.Clear();
            Native.UnregisterHotKey(hwnd, 1); // so that this key can be seen here too
            picking = Get<Button>(button);
            Refresh();
        }

        private void StopPicking()
        {
            if (picking == null) return;
            picking = null;
            RegisterHotkey();
            Refresh();
        }

        private void OnMessage(ref MSG m, ref bool handled)
        {
            if (m.message == Native.WM_HOTKEY)
            {
                handled = true;
                Toggle(false);
                return;
            }
            if (picking == null) return;

            bool repeat = ((m.lParam.ToInt64() >> 30) & 1) != 0; // still held from before
            bool down = m.message == Native.WM_KEYDOWN || m.message == Native.WM_SYSKEYDOWN;
            bool up = m.message == Native.WM_KEYUP || m.message == Native.WM_SYSKEYUP;
            if (!down && !up) return;
            handled = true;

            Key key = Key.FromMessage(m.wParam, m.lParam);
            bool isPrintScreen = key.Vk == 0x2C; // Windows only tells us when this one is let go
            if (((down && !repeat) || isPrintScreen) && !picked.Any(k => k.SameAs(key))) picked.Add(key);
            if (up && picked.Count > 0) FinishPicking();
            else Refresh();
        }

        private void FinishPicking()
        {
            // Shift, Ctrl and Alt go first, in whatever order they were pressed.
            List<Key> keys = picked.OrderBy(k => k.IsModifier ? 0 : 1).ToList();
            string message = null;

            if (keys.Any(k => k.IsWindowsKey)) message = "The Windows key does not work here. Pick another key.";
            else if (picking.Name == "KeyPick")
            {
                if (keys.Any(k => k.Vk == settings.Hotkey.Vk)) message = settings.Hotkey.Name + " is your start/stop key. Pick another key.";
                else settings.Keys = keys;
            }
            else
            {
                Key old = settings.Hotkey;
                if (keys.Count != 1 || !CanBeHotkey(keys[0])) message = "Pick F1 to F11, Pause, Scroll Lock or Insert. Other keys would stop working while you type.";
                else if (IsOn("KeyOn") && settings.Keys.Any(k => k.Vk == keys[0].Vk)) message = keys[0].Name + " is the key you want to press. Pick another one.";
                else
                {
                    settings.Hotkey = keys[0];
                    if (!RegisterHotkey())
                    {
                        message = problem;
                        settings.Hotkey = old;
                    }
                }
            }
            StopPicking();
            if (message != null) problem = message;
            Refresh();
        }

        private static bool CanBeHotkey(Key k)
        {
            // F1 to F11 (Windows keeps F12 for itself), Pause, Scroll Lock, Insert
            return (k.Vk >= 0x70 && k.Vk <= 0x7A) || k.Vk == 0x13 || k.Vk == 0x91 || k.Vk == 0x2D;
        }

        // ---------- What the window shows ----------

        private static void Show(UIElement e, bool visible) { e.Visibility = visible ? Visibility.Visible : Visibility.Collapsed; }

        private static string KeysText(IEnumerable<Key> keys) { return string.Join(" + ", keys.Select(k => k.Name).ToArray()); }

        private void Refresh()
        {
            bool busy = Busy;
            Get<UIElement>("Choices").IsEnabled = !busy;
            Get<UIElement>("Choices").Opacity = busy ? 0.55 : 1;
            Get<UIElement>("HotBox").IsEnabled = !busy;
            Get<UIElement>("HotBox").Opacity = busy ? 0.55 : 1;

            ShowCard("Mouse", "click");
            ShowCard("Key", "press");
            ShowRecordTab();
            Show(Get<UIElement>("CountBox"), IsOn("StopCount"));
            Show(Get<UIElement>("TimeBox"), IsOn("StopTime"));

            string pickText = picked.Count > 0 ? KeysText(picked) : "Press a key now";
            var keyPick = Get<Button>("KeyPick");
            var hotPick = Get<Button>("HotPick");
            keyPick.Content = picking == keyPick ? pickText : KeysText(settings.Keys);
            hotPick.Content = picking == hotPick ? pickText : settings.Hotkey.Name;

            var go = Get<Button>("Go");
            string word = Running ? "Stop" : IsRecording ? "Finish" : OnRecordTab ? "Play" : "Start";
            go.Content = countingDown ? "Cancel" : word + " (" + settings.Hotkey.Name + ")";
            go.SetResourceReference(Control.BackgroundProperty, busy ? "Danger" : "Accent");
            go.SetResourceReference(Control.ForegroundProperty, busy ? "OnDanger" : "OnAccent");

            var status = Get<TextBlock>("Status");
            status.Text = StatusText();
            status.SetResourceReference(TextBlock.ForegroundProperty, problem != null && !busy ? "Danger" : "Ink");
        }

        private void ShowCard(string prefix, string word)
        {
            bool on = IsOn(prefix + "On"), hold = IsOn(prefix + "Hold");
            var box = Get<UIElement>(prefix + "Box");
            box.IsEnabled = on;
            box.Opacity = on ? 1 : 0.45;
            Get<UIElement>(prefix + "Speed").IsEnabled = !hold;
            Get<UIElement>(prefix + "Speed").Opacity = hold ? 0.4 : 1;

            double ms = EveryMs(prefix);
            string text;
            if (hold) text = "Stays down the whole time.";
            else if (ms < 0) text = "Type a time from 5 ms to 24 hours.";
            else if (ms <= 1000)
            {
                string n = (1000 / ms).ToString("0.#");
                text = n + " " + word + (n == "1" ? "" : word == "press" ? "es" : "s") + " per second";
            }
            else if (ms <= 60000) text = "One " + word + " every " + (ms / 1000).ToString("0.##") + " seconds";
            else text = "One " + word + " every " + (ms / 60000).ToString("0.##") + " minutes";

            var hint = Get<TextBlock>(prefix + "Hint");
            hint.Text = text;
            hint.SetResourceReference(TextBlock.ForegroundProperty, !hold && ms < 0 ? "Danger" : "Muted");
        }

        private string StatusText()
        {
            string hot = settings.Hotkey.Name;
            if (countingDown)
            {
                int left = Math.Max(1, (int)Math.Ceiling((countdownEnd - DateTime.UtcNow).TotalSeconds));
                return (afterCountdown == StartRecording ? "Recording starts in " : "Starting in ") + left + ". Go to the place where it should work.";
            }
            if (OnRecordTab && picking == null && (Busy || problem == null)) return RecordStatus();
            if (Running)
            {
                if (jobs.Any(j => j.Waiting && j.Target is MouseTarget)) return "Paused. Move the mouse away from this window.";
                if (jobs.Any(j => j.Waiting)) return "Paused. Click on the window where the key should work.";
                return "Running. " + CountText();
            }
            if (picking != null) return "Press the key you want. Click anywhere to cancel.";
            if (problem != null) return problem;
            if (jobs.Any(j => j.Count > 0)) return "Stopped. " + CountText();
            return "Press " + hot + " to start and stop. It works in every window.";
        }

        private string CountText()
        {
            var parts = new List<string>();
            foreach (Job j in jobs)
            {
                bool mouse = j.Target is MouseTarget;
                string what = mouse ? "Mouse" : KeysText(settings.Keys);
                if (j.Hold) parts.Add(what + (Running ? " held down." : " let go."));
                else parts.Add(what + ": " + j.Count.ToString("N0") + (mouse ? (j.Count == 1 ? " click." : " clicks.") : (j.Count == 1 ? " press." : " presses.")));
            }
            return string.Join(" ", parts.ToArray());
        }

        // ---------- Colours ----------

        private static bool IsDark
        {
            get
            {
                object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
                return v is int && (int)v == 0;
            }
        }

        private void UseWindowsColours()
        {
            string[] names = { "Back", "Card", "Line", "Track", "Off", "Ink", "Muted", "Accent", "OnAccent", "Danger", "OnDanger" };
            string[] light = { "#F3F5F4", "#FFFFFF", "#DDE3E0", "#E9EDEB", "#8B9791", "#17201C", "#55615B", "#0B6E5B", "#FFFFFF", "#B3341F", "#FFFFFF" };
            string[] dark = { "#141917", "#1D2421", "#34403A", "#2A332F", "#6B7872", "#EDF2EF", "#A3B0A9", "#3CC7A6", "#08231C", "#FF8A73", "#2B0A04" };
            for (int i = 0; i < names.Length; i++)
                Window.Resources[names[i]] = new BrushConverter().ConvertFromString((IsDark ? dark : light)[i]);
        }
    }
}
