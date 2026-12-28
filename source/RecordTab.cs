using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Autoclicker
{
    /// <summary>The tab "Record and repeat".</summary>
    internal sealed partial class MainWindow
    {
        private const string FileKinds = "Encore recording (*.txt)|*.txt";
        private static readonly string LastRecording = Path.Combine(Settings.Folder, "recording.txt");

        private Recorder recorder;     // set while recording
        private Recording recording;   // the recording in the window, or null

        private bool IsRecording { get { return recorder != null; } }
        private bool OnRecordTab { get { return IsOn("TabRecord"); } }

        private void ConnectRecordTab()
        {
            Get<Button>("Record").Click += delegate
            {
                if (Busy) return;
                problem = null;
                CountDown(StartRecording);
            };
            Get<Button>("RecordOpen").Click += delegate { OpenRecording(); };
            Get<Button>("RecordSave").Click += delegate { SaveRecordingAs(); };
            Get<Button>("RecordDelete").Click += delegate { DeleteRecording(); };

            foreach (string tab in new[] { "TabClick", "TabRecord" })
                Get<RadioButton>(tab).Checked += delegate { jobs = new List<Job>(); Refresh(); };

            if (File.Exists(LastRecording)) recording = TryLoad(LastRecording);
            ShowScript();
        }

        // ---------- Recording ----------

        private void StartRecording()
        {
            jobs = new List<Job>();
            RegisterHotkeyWithModifiers(new uint[0]); // so that Shift + F6 finishes it too
            var r = new Recorder(settings.Hotkey.Vk);
            if (r.Start())
            {
                recorder = r;
                timer.Start();
            }
            else
            {
                r.Stop();
                UnregisterHotkeyWithModifiers();
                timer.Stop();
                problem = "Windows does not let the app record. Close other programs that watch the keyboard and try again.";
            }
            Refresh();
        }

        private void FinishRecording()
        {
            Recording made = recorder.Stop();
            recorder = null;
            timer.Stop();
            UnregisterHotkeyWithModifiers();

            if (made.Steps.Count == 0) problem = "Nothing was recorded. Your clicks in this window do not count.";
            else
            {
                recording = made;
                KeepRecording();
                ShowScript();
            }
            Refresh();
        }

        /// <summary>Keeps the recording for the next time the app opens.</summary>
        private void KeepRecording()
        {
            try
            {
                Directory.CreateDirectory(Settings.Folder);
                recording.Save(LastRecording);
            }
            catch (Exception e)
            {
                if (!IsFileProblem(e)) throw;
                problem = "The recording works, but it could not be saved for next time.";
            }
        }

        private List<Job> RecordJobs()
        {
            return new List<Job> { new Job { Recording = recording, PauseMs = PauseMs() } };
        }

        // ---------- Files ----------

        private static bool IsFileProblem(Exception e) { return e is IOException || e is UnauthorizedAccessException; }

        private Recording TryLoad(string path)
        {
            try { return Recording.Load(path); }
            catch (FormatException e) { problem = e.Message; }
            catch (Exception e)
            {
                if (!IsFileProblem(e)) throw;
                problem = "This file could not be opened.";
            }
            return null;
        }

        private void OpenRecording()
        {
            if (Busy) return;
            var dialog = new OpenFileDialog { Filter = FileKinds, Title = "Open a recording" };
            if (dialog.ShowDialog(Window) != true) return;

            problem = null;
            Recording opened = TryLoad(dialog.FileName);
            if (opened != null)
            {
                recording = opened;
                jobs = new List<Job>();
                KeepRecording();
                ShowScript();
            }
            Refresh();
        }

        private void SaveRecordingAs()
        {
            if (Busy || recording == null) return;
            var dialog = new SaveFileDialog { Filter = FileKinds, Title = "Save the recording", FileName = "My recording.txt" };
            if (dialog.ShowDialog(Window) != true) return;

            problem = null;
            try { recording.Save(dialog.FileName); }
            catch (Exception e)
            {
                if (!IsFileProblem(e)) throw;
                problem = "The recording could not be saved there. Try another folder.";
            }
            Refresh();
        }

        private void DeleteRecording()
        {
            if (Busy || recording == null) return;
            if (MessageBox.Show(Window, "Delete this recording? Copies that you made with \u201CSave as\u201D stay.", "Encore Auto Clicker",
                                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            problem = null;
            try
            {
                File.Delete(LastRecording);
                recording = null;
                jobs = new List<Job>();
                ShowScript();
            }
            catch (Exception e)
            {
                if (!IsFileProblem(e)) throw;
                problem = "The recording could not be deleted. Try again.";
            }
            Refresh();
        }

        // ---------- Checking and showing ----------

        /// <summary>The wait between two repeats, or -1 if the user typed something that does not work. No wait (0) is fine.</summary>
        private double PauseMs()
        {
            double n = Settings.Number(Text("PauseValue"));
            double ms = n * Settings.UnitMs(Chosen("Pause", "Ms", "Sec", "Min"));
            return n >= 0 && ms <= LongestMs ? ms : -1;
        }

        private string FindRecordProblem()
        {
            if (recording == null) return "Nothing is recorded yet. Click Record first.";
            if (PauseMs() < 0) return "Check the wait between two repeats. 0 is fine too.";
            if (recording.Presses(settings.Hotkey.Vk))
                return "This recording presses " + settings.Hotkey.Name + ", your start/stop key. Pick another start/stop key.";
            return null;
        }

        private void ShowScript()
        {
            Get<ListBox>("Script").ItemsSource = recording == null ? null : recording.Describe();
        }

        private void ShowRecordTab()
        {
            Get<UIElement>("ClickPage").Visibility = OnRecordTab ? Visibility.Hidden : Visibility.Visible;
            Get<UIElement>("RecordPage").Visibility = OnRecordTab ? Visibility.Visible : Visibility.Hidden;

            bool has = recording != null;
            Show(Get<UIElement>("Script"), has);
            Show(Get<UIElement>("ScriptHelp"), !has);
            Get<TextBlock>("ScriptHelp").Text =
                "1. Click Record. You have 3 seconds to go to the right place.\n" +
                "2. Do it once: click, scroll and type.\n" +
                "3. Press " + settings.Hotkey.Name + " to finish. Your steps appear here.\n" +
                "4. Press " + settings.Hotkey.Name + " to repeat them, and again to stop.";
            Get<UIElement>("RecordSave").IsEnabled = has;
            Get<UIElement>("RecordDelete").IsEnabled = has;
            string record = has ? "Record again" : "Record";
            Get<TextBlock>("RecordText").Text = record;
            AutomationProperties.SetName(Get<Button>("Record"), record);

            bool otherScreen = has && recording.Screen != Recording.CurrentScreen();
            var info = Get<TextBlock>("RecordInfo");
            info.Text = !has ? "Nothing yet."
                : otherScreen ? "Made on another screen size. Clicks can land in the wrong place."
                : Count(recording.Clicks, "click", "clicks") + ", " + Count(recording.KeyPresses, "key", "keys") + ", " + Recording.Seconds(recording.DurationMs);
            info.SetResourceReference(TextBlock.ForegroundProperty, otherScreen ? "Danger" : "Muted");
        }

        private string RecordStatus()
        {
            string hot = settings.Hotkey.Name;
            if (IsRecording) return "Recording. " + Count(recorder.Clicks, "click", "clicks") + ", " + Count(recorder.KeyPresses, "key", "keys") + ". Press " + hot + " to finish.";

            Job job = jobs.FirstOrDefault();
            if (Running && job != null)
                return job.Waiting ? "Paused. This window is in the way. Move it or click on the other window."
                                   : "Playing. Repeated " + Count(job.Count, "time", "times") + ". Press " + hot + " to stop.";
            if (job != null) return "Stopped. Repeated " + Count(job.Count, "time", "times") + ".";
            return recording == null ? "Click Record, do it once, then press " + hot + "."
                                     : "Press " + hot + " to play and stop. It works in every window.";
        }

        private static string Count(int n, string one, string many) { return n.ToString("N0") + " " + (n == 1 ? one : many); }
    }
}
