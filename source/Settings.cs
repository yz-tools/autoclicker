using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Autoclicker
{
    /// <summary>
    /// The choices in the window, saved as a small text file so they are still there next time.
    /// Numbers stay as the text the user typed; Parse checks them.
    /// </summary>
    public sealed class Settings
    {
        /// <summary>
        /// Still the folder of version 1.1, when the app was called Autoclicker, so that nobody loses choices or a recording.
        /// The tests set AUTOCLICKER_DATA, so that they do not touch the ones of the user.
        /// </summary>
        public static readonly string Folder = Environment.GetEnvironmentVariable("AUTOCLICKER_DATA")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Autoclicker");

        private static readonly string FilePath = Path.Combine(Folder, "settings.txt");

        private readonly Dictionary<string, string> values = new Dictionary<string, string>
        {
            { "mouse.on", "1" }, { "mouse.button", "Left" }, { "mouse.do", "Press" }, { "mouse.every", "100" }, { "mouse.unit", "Ms" },
            { "key.on", "0" }, { "key.keys", "32,57,0" }, { "key.do", "Press" }, { "key.every", "100" }, { "key.unit", "Ms" },
            { "stop", "Never" }, { "stop.count", "100" }, { "stop.time", "10" }, { "stop.unit", "Sec" },
            { "tab", "Click" }, { "repeat.pause", "500" }, { "repeat.unit", "Ms" },
            { "hotkey", "117,64,0" }
        };

        public string this[string name]
        {
            get { return values[name]; }
            set { values[name] = value; }
        }

        public List<Key> Keys
        {
            get
            {
                List<Key> keys = values["key.keys"].Split(' ').Select(Key.Load).Where(k => k != null).ToList();
                return keys.Count > 0 ? keys : new List<Key> { new Key(0x20, 57, false) };
            }
            set { values["key.keys"] = string.Join(" ", value.Select(k => k.Save()).ToArray()); }
        }

        public Key Hotkey
        {
            get { return Key.Load(values["hotkey"]) ?? new Key(0x75, 64, false); }
            set { values["hotkey"] = value.Save(); }
        }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int i = line.IndexOf('=');
                    if (i > 0 && s.values.ContainsKey(line.Substring(0, i))) s.values[line.Substring(0, i)] = line.Substring(i + 1);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return s;
        }

        /// <summary>Not being able to save is no reason to stop the app, so errors are ignored.</summary>
        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllLines(FilePath, values.Select(v => v.Key + "=" + v.Value).ToArray());
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Reads a number typed with a dot or a comma ("0.5" or "0,5"). Returns -1 if it is not a number.</summary>
        public static double Number(string text)
        {
            double n;
            bool ok = double.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out n);
            return ok ? n : -1;
        }

        public static double UnitMs(string unit)
        {
            return unit == "Min" ? 60000 : unit == "Sec" ? 1000 : 1;
        }
    }
}
