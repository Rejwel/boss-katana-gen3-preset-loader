using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace KatanaLoader
{
    /// <summary>
    /// Where the program keeps its things: right next to the exe, so the whole folder can move to another PC.
    /// When Windows does not let it write there, in Documents.
    /// </summary>
    sealed class Home
    {
        readonly string file;
        readonly Dictionary<string, string> settings = new Dictionary<string, string>();

        public readonly string Folder;

        public Home()
        {
            string exe = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            Folder = CanWrite(exe) ? exe : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Katana presets");
            Directory.CreateDirectory(Folder);
            file = Path.Combine(Folder, "settings.txt");
            if (!File.Exists(file)) return;
            foreach (var line in File.ReadAllLines(file))
            {
                int at = line.IndexOf('=');
                if (at > 0) settings[line.Substring(0, at).Trim()] = line.Substring(at + 1).Trim();
            }
        }

        public string Presets { get { return Path.Combine(Folder, "presets"); } }

        /// <summary>The first start: put the starter presets in place, unless the folder is already there.</summary>
        public void Unpack(string name)
        {
            if (Directory.Exists(Presets)) return;
            Directory.CreateDirectory(Presets);
            try
            {
                using (var from = BuiltIn(name))
                using (var to = File.Open(Path.Combine(Presets, name), FileMode.CreateNew)) from.CopyTo(to);
            }
            catch (IOException) { }     // a second copy of the program, started at the same moment, was faster
        }

        /// <summary>A file that was built into the exe.</summary>
        public static Stream BuiltIn(string name)
        {
            var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
            if (stream == null) throw new FileNotFoundException("Not built in: " + name);
            return stream;
        }

        /// <summary>A remembered setting, or "" when there is none.</summary>
        public string this[string key]
        {
            get { string value; return settings.TryGetValue(key, out value) ? value : ""; }
            set
            {
                if (this[key] == value) return;
                settings[key] = value;
                try { File.WriteAllLines(file, settings.Select(s => s.Key + " = " + s.Value)); }
                catch (IOException e) { Log.Write("settings not saved: " + e.Message); }
            }
        }

        static bool CanWrite(string folder)
        {
            try
            {
                // a name of its own, because another copy of the program may be trying the same right now
                using (File.Create(Path.Combine(folder, Path.GetRandomFileName()), 1, FileOptions.DeleteOnClose)) return true;
            }
            catch (UnauthorizedAccessException) { return false; }
            catch (IOException) { return false; }
        }
    }
}
