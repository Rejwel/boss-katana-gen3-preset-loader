using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace KatanaLoader
{
    /// <summary>
    /// The folder with presets: text recipes and .tsl files. An editor, Tone Studio or another copy of this program may
    /// change it at any time, so the files are the truth and this is only what we last saw in them.
    /// </summary>
    sealed class Library : IDisposable
    {
        const int PhoneLimit = 20;      // the phone app takes no more in one file

        sealed class Source
        {
            public string Path, Text;   // no text: it couldn't be opened
            public Encoding Encoding;
            public List<Preset> Presets = new List<Preset>();
            public string Problem;
        }

        readonly object gate = new object();
        readonly Mutex others;          // for a second copy of the program with the same folder
        readonly FileSystemWatcher watcher;
        readonly Timer timer;
        List<Source> files = new List<Source>();
        IList<Preset> presets = new Preset[0];
        IList<string> problems = new string[0];
        bool news;      // somebody else changed something and we haven't told yet
        bool closed;

        public string Folder { get; private set; }
        /// <summary>By file name, then in the order of the file. A new list after every change.</summary>
        public IList<Preset> Presets { get { return presets; } }
        /// <summary>What is wrong in the files, a sentence each. Presets read before the mistake stay on the list.</summary>
        public IList<string> Problems { get { return problems; } }
        /// <summary>Somebody else changed the files and we have read them again. Mostly comes on a background thread.</summary>
        public event Action Changed;

        /// <summary>Reads the folder at once and, unless told not to, keeps an eye on it.</summary>
        public Library(string folder, bool watch = true)
        {
            Folder = Path.GetFullPath(folder);
            Directory.CreateDirectory(Folder);
            string name = Regex.Replace(Folder.ToLowerInvariant(), @"\W", "");
            try { others = new Mutex(false, "KatanaPresets-" + name.Substring(Math.Max(0, name.Length - 200))); }
            catch (UnauthorizedAccessException) { others = new Mutex(); }   // the other one runs as administrator
            if (watch)
            {
                timer = new Timer(state => Refresh(), null, Timeout.Infinite, Timeout.Infinite);
                watcher = new FileSystemWatcher(Folder) {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
                // Editors save in a few steps, so wait until it's quiet.
                watcher.Changed += (s, e) => LookIn(300);
                watcher.Created += (s, e) => LookIn(300);
                watcher.Deleted += (s, e) => LookIn(300);
                watcher.Renamed += (s, e) => LookIn(300);
                watcher.Error += (s, e) => LookIn(300);
                watcher.EnableRaisingEvents = true;
            }
            Refresh();
        }

        public void Dispose()
        {
            // Outside the lock: it waits for its last event, and that one waits for the lock.
            if (watcher != null) watcher.Dispose();
            lock (gate)
            {
                closed = true;
                if (timer != null) timer.Dispose();
                others.Dispose();
            }
        }

        void LookIn(int milliseconds)
        {
            lock (gate)
                if (!closed && timer != null) timer.Change(milliseconds, Timeout.Infinite);
        }

        /// <summary>Reads what changed on disk, right now, without waiting for Windows to tell us.</summary>
        public void Refresh()
        {
            bool tell;
            lock (gate)
            {
                if (closed) return;
                tell = Alone(() => news);
                news = false;
                if (files.Any(f => f.Text == null)) LookIn(1000);   // somebody still holds one of them
            }
            var changed = Changed;
            if (tell && changed != null) changed();
        }

        /// <param name="ours">A file we have just written ourselves. That's no news.</param>
        void Reload(string ours = null)
        {
            string[] paths;
            try { paths = Directory.GetFiles(Folder); }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }

            var now = paths.Where(p => IsTsl(p) || IsRecipe(p)).OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase)
                .Select(Look).Where(f => f != null).ToList();
            if (now.SequenceEqual(files)) return;
            news |= !now.Where(f => !Same(f.Path, ours)).SequenceEqual(files.Where(f => !Same(f.Path, ours)));
            files = now;
            presets = now.SelectMany(f => f.Presets).ToList().AsReadOnly();
            problems = now.Where(f => f.Problem != null).Select(f => f.Problem).ToList().AsReadOnly();
        }

        /// <summary>The file as it is now, or what we already have when nothing changed in it. Null when it's gone.</summary>
        Source Look(string path)
        {
            var before = files.FirstOrDefault(f => Same(f.Path, path));
            var now = new Source { Path = path };
            string name = Path.GetFileName(path);
            try
            {
                Open(now);
                if (before == null || before.Text != now.Text)
                {
                    now.Presets = Parse(path, now.Text);
                    return now;
                }
                before.Encoding = now.Encoding;
                return before;
            }
            catch (FormatException e) { now.Problem = name + (e is RecipeException ? ", " : ": ") + e.Message; }
            catch (FileNotFoundException) { return null; }
            catch (IOException) { now.Problem = Busy(name); }
            catch (UnauthorizedAccessException) { now.Problem = Busy(name); }
            if (before != null)
            {
                if (now.Text == null && before.Text == null) return before;
                now.Presets = before.Presets;       // the last good version
            }
            return now;
        }

        static string Busy(string name)
        {
            return string.Format(Text.Say("{0}: can't open it, another program may be using it", "{0}: nie da się otworzyć, może używa go inny program"), name);
        }

        static List<Preset> Parse(string path, string text)
        {
            var presets = IsTsl(path) ? Tsl.ReadPresets(text) : Recipe.Read(text);
            foreach (var p in presets) p.File = path;
            return presets;
        }

        // ---- changing ----

        /// <summary>Takes a recipe or the inside of a .tsl file, with or without a chat's talk around it.</summary>
        public IList<Preset> Paste(string text)
        {
            text = text ?? "";
            return Alone<IList<Preset>>(() =>
            {
                if (text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n').StartsWith("{"))
                {
                    if (Tsl.Read(text).Count == 0) throw Nothing();
                    return Put(Free(Tsl.NameOf(text), ".tsl"), text, null).Presets.ToList();
                }

                string recipe = Recipe.Clean(text);
                var came = Recipe.Read(recipe);
                if (came.Count == 0) throw Nothing();
                var file = Mine(".txt");
                var taken = file.Presets.Concat(came).Select(p => p.Name).ToList();
                foreach (var p in came.Where(p => file.Presets.Any(other => other.Name == p.Name)))
                {
                    p.Patch.Name = Unique(p.Name, taken);
                    taken.Add(p.Name);
                    recipe = Recipe.Update(recipe, p.Place, p);
                }
                var all = Put(file.Path, Recipe.Insert(file.Text, recipe, ""), file.Encoding).Presets;
                return came.Select(p => all.First(x => x.Name == p.Name)).ToList();
            });
        }

        /// <summary>Copies a file into the folder. One that is already here just gives its presets.</summary>
        public IList<Preset> Import(string path)
        {
            if (!IsTsl(path) && !IsRecipe(path))
                throw new FormatException(Text.Say("Only .tsl files and recipes in .txt files will work here.", "Tu zadziałają tylko pliki .tsl i przepisy w plikach .txt."));
            var file = new Source { Path = Path.GetFullPath(path) };
            Open(file);
            if (Parse(file.Path, file.Text).Count == 0) throw Nothing();
            return Alone<IList<Preset>>(() =>
            {
                string name = Path.GetFileNameWithoutExtension(path);
                var here = files.FirstOrDefault(f => Same(f.Path, file.Path) || f.Text == file.Text && Path.GetFileName(f.Path).StartsWith(name));
                return (here ?? Put(Free(name, Path.GetExtension(path)), file.Text, file.Encoding)).Presets.ToList();
            });
        }

        /// <summary>
        /// Adds a preset to its group, in whichever recipe file has a heading like that, or else to "My presets". A sound
        /// with something a recipe has no line for goes to "My presets.tsl", which holds everything but has no groups.
        /// </summary>
        public Preset Add(Preset p)
        {
            return Alone(() =>
            {
                var added = Copy(p, p.Patch);
                string group = Regex.Replace(p.Group, @"\s+", " ").Trim(' ', '#');
                if (!Recipe.Fits(p.Patch)) return AddTo(Mine(".tsl"), added);

                var file = files.FirstOrDefault(f => group != "" && IsRecipe(f.Path) && f.Problem == null && Recipe.HasGroup(f.Text, group)) ?? Mine(".txt");
                added.Patch.Name = Unique(added.Name, file.Presets.Select(x => x.Name).ToList());
                return Put(file.Path, Recipe.Insert(file.Text, Recipe.Write(added), group), file.Encoding).Presets.First(x => x.Name == added.Name);
            });
        }

        /// <summary>
        /// Writes a preset with a new sound, and with the words and the guitar it has now, back to its place. The rest of the
        /// file stays as it was. When that can't be done, because the file is broken now or a recipe can't hold the new sound,
        /// the old preset stays and the new one is added to "My presets".
        /// </summary>
        public Preset Save(Preset p, Patch patch)
        {
            return Alone(() =>
            {
                var saved = Copy(p, patch);
                var file = files.FirstOrDefault(f => Same(f.Path, p.File) && f.Problem == null);
                int place = file == null ? -1 : Find(file, p);
                if (place < 0 || IsRecipe(p.File) && !Recipe.Fits(patch)) return Add(saved);
                if (IsTsl(p.File)) return Put(file.Path, Tsl.Update(file.Text, place, saved), file.Encoding).Presets[place];
                saved.Patch.Name = Unique(saved.Name, file.Presets.Where((x, i) => i != place).Select(x => x.Name).ToList());
                return Put(file.Path, Recipe.Update(file.Text, place, saved), file.Encoding).Presets[place];
            });
        }

        /// <summary>Takes a preset out of its file. A file with nothing left in it goes too.</summary>
        public void Remove(Preset p)
        {
            Alone(() =>
            {
                var file = files.FirstOrDefault(f => Same(f.Path, p.File));
                if (file != null && file.Problem != null) throw new FormatException(file.Problem);
                int place = file == null ? -1 : Find(file, p);
                if (place < 0) return false;
                string text = IsTsl(file.Path) ? Tsl.Remove(file.Text, place) : Recipe.Remove(file.Text, place);
                bool empty = IsTsl(file.Path) ? file.Presets.Count == 1 : text.Trim() == "";
                if (!empty) Put(file.Path, text, file.Encoding);
                else
                {
                    File.Delete(file.Path);
                    Reload(file.Path);
                }
                return true;
            });
        }

        /// <summary>
        /// Looks after a sound that was in the amp before we write over it. "from" says where it was, like "A CH1".
        /// Null when the same sound is already in the library.
        /// </summary>
        public Preset Keep(Patch old, string from)
        {
            return Alone(() =>
            {
                if (presets.Any(p => SameSound(p.Patch, old))) return null;
                string day = DateTime.Now.ToString("d MMMM yyyy", CultureInfo.GetCultureInfo(Text.Say("en-GB", "pl-PL")));
                return AddTo(Mine(".tsl", "From the amp", "Z pieca"), new Preset { Patch = old, AboutEnglish = from + ", " + day });
            });
        }

        /// <summary>Files for the phone app: "Les Paul.tsl", and "Les Paul 2.tsl" when there are more than twenty.</summary>
        public static void Export(string path, string name, IEnumerable<Patch> patches)
        {
            var all = patches.ToList();
            for (int i = 0; i == 0 || i < all.Count; i += PhoneLimit)
            {
                string number = i == 0 ? "" : " " + (i / PhoneLimit + 1);
                string file = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + number + ".tsl");
                Write(file, Tsl.Write(name + number, all.Skip(i).Take(PhoneLimit)), null);
            }
        }

        // ---- files ----

        /// <summary>
        /// Every change goes through here. It starts from the files as they are now and nobody else gets in between, neither
        /// another thread nor another copy of the program.
        /// </summary>
        T Alone<T>(Func<T> change)
        {
            lock (gate)
            {
                bool ours;
                try { ours = others.WaitOne(3000); }
                catch (AbandonedMutexException) { ours = true; }    // the other one crashed half way
                try
                {
                    Reload();
                    return change();
                }
                finally { if (ours) others.ReleaseMutex(); }
            }
        }

        /// <summary>Our own file for new presets. When somebody broke it, the next one, so that nothing gets lost.</summary>
        Source Mine(string extension, string english = "My presets", string polish = "Moje presety")
        {
            string name = Text.Say(english, polish), other = Text.Say(polish, english);
            // Made before somebody switched the language? Then it stays where it is.
            if (!File.Exists(Path.Combine(Folder, name + extension)) && File.Exists(Path.Combine(Folder, other + extension))) name = other;
            for (int n = 1; ; n++)
            {
                string path = Path.Combine(Folder, name + (n == 1 ? "" : " " + n) + extension);
                var file = files.FirstOrDefault(f => Same(f.Path, path));
                if (file != null && file.Problem == null) return file;
                if (file == null && !File.Exists(path))
                    return new Source { Path = path, Text = extension == ".tsl" ? Tsl.Write(name, new Patch[0]) : "# " + Text.Say(
                        "Change anything here and save the file, the program reads it again by itself.",
                        "Tu można wszystko zmieniać. Po zapisaniu pliku program sam wczyta go jeszcze raz.") + Environment.NewLine };
            }
        }

        Preset AddTo(Source tsl, Preset p)
        {
            return Put(tsl.Path, Tsl.Add(tsl.Text, p), tsl.Encoding).Presets.Last();
        }

        /// <summary>Writes a file of ours and reads it back at once.</summary>
        Source Put(string path, string text, Encoding encoding)
        {
            Write(path, text, encoding);
            Reload(path);
            var file = files.First(f => Same(f.Path, path));
            if (file.Problem != null) throw new FormatException(file.Problem);
            return file;
        }

        /// <summary>To a file next to it first, so a power cut can't leave half a library.</summary>
        static void Write(string path, string text, Encoding encoding)
        {
            encoding = encoding ?? new UTF8Encoding(false);
            var bytes = encoding.GetPreamble().Concat(encoding.GetBytes(text)).ToArray();
            string next = path + ".new";
            try
            {
                using (var file = File.Create(next))
                {
                    file.Write(bytes, 0, bytes.Length);
                    file.Flush(true);
                }
                if (!File.Exists(path)) File.Move(next, path);
                else
                    try { Patiently(() => File.Replace(next, path, null)); }
                    catch (IOException) { File.Copy(next, path, true); }    // not every drive can swap two files
            }
            finally { File.Delete(next); }
        }

        static void Open(Source file)
        {
            byte[] bytes = null;
            Patiently(() =>
            {
                using (var stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var copy = new MemoryStream())
                {
                    stream.CopyTo(copy);
                    bytes = copy.ToArray();
                }
            });
            try { Decode(file, bytes, new UTF8Encoding(false, true)); }
            catch (DecoderFallbackException) { Decode(file, bytes, Encoding.Default); }     // an old editor, in the Windows code page
        }

        // The reader notices a mark at the start of the file and then uses what the mark says.
        static void Decode(Source file, byte[] bytes, Encoding encoding)
        {
            using (var reader = new StreamReader(new MemoryStream(bytes), encoding))
            {
                file.Text = reader.ReadToEnd();
                file.Encoding = reader.CurrentEncoding;
            }
        }

        /// <summary>Somebody may be saving the file this very moment. It gets a quarter of a second.</summary>
        static void Patiently(Action action)
        {
            for (int tries = 1; ; tries++)
                try { action(); return; }
                catch (Exception e)
                {
                    if (tries == 10 || !(e is IOException || e is UnauthorizedAccessException)) throw;
                    Thread.Sleep(25);
                }
        }

        /// <summary>A path nobody uses yet: "Name.tsl", "Name 2.tsl"...</summary>
        string Free(string name, string extension)
        {
            name = Regex.Replace(name, "[" + Regex.Escape(new string(Path.GetInvalidFileNameChars())) + "]", "").Trim(' ', '.');
            if (name == "") name = Text.Say("Pasted", "Wklejone");
            string path = Path.Combine(Folder, name + extension);
            for (int n = 2; File.Exists(path); n++) path = Path.Combine(Folder, name + " " + n + extension);
            return path;
        }

        // ---- small things ----

        static int Find(Source file, Preset p)
        {
            if (p.Place < file.Presets.Count && file.Presets[p.Place].Name == p.Name) return p.Place;
            return file.Presets.FindIndex(x => x.Name == p.Name);       // it moved, somebody edited the file
        }

        static Preset Copy(Preset p, Patch patch)
        {
            var copy = new Preset { Patch = patch.Clone(), AboutEnglish = p.AboutEnglish, AboutPolish = p.AboutPolish, Notes = p.Notes, Guitar = p.Guitar.Clone() };
            string name = Regex.Replace(patch.Name, @"[^\x20-\x7D]", " ").Trim();
            copy.Patch.Name = name == "" ? Text.Say("No name", "Bez nazwy") : name;
            return copy;
        }

        /// <summary>"Rock", "Rock 2", "Rock 3", never longer than the amp's display.</summary>
        static string Unique(string name, ICollection<string> taken)
        {
            string result = name;
            for (int n = 2; taken.Contains(result); n++)
                result = name.Substring(0, Math.Min(name.Length, 15 - n.ToString().Length)).TrimEnd() + " " + n;
            return result;
        }

        /// <summary>Whatever its name and wherever the knobs stood.</summary>
        static bool SameSound(Patch a, Patch b)
        {
            return Layout.Blocks.Where(x => x.Name != "COM" && !x.Name.StartsWith("PATCH_KNOB"))
                .All(x => Enumerable.Range(x.Start, x.Size).All(i => a.Bytes[i] == b.Bytes[i]));
        }

        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        static bool IsTsl(string path) { return Same(Path.GetExtension(path), ".tsl"); }

        static bool IsRecipe(string path) { return Same(Path.GetExtension(path), ".txt"); }

        static FormatException Nothing()
        {
            return new FormatException(Text.Say("There is no preset here. A preset starts with its name in brackets, like [Rock].",
                "Nie ma tu żadnego presetu. Preset zaczyna się od nazwy w nawiasach, np. [Rock]."));
        }
    }
}
