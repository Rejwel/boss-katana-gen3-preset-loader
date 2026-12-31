using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace KatanaLoader
{
    /// <summary>A line of a recipe that makes no sense. The message starts with its number.</summary>
    sealed class RecipeException : FormatException
    {
        public readonly int Line;

        public RecipeException(int line, string message)
            : base(string.Format(Text.Say("line {0}: {1}", "linijka {0}: {1}"), line, message))
        {
            Line = line;
        }
    }

    /// <summary>
    /// Presets as text: a name in brackets, then a line for each part of the sound. docs/recipes.md shows the
    /// whole format from the outside.
    /// </summary>
    static class Recipe
    {
        // In the order we write them. A file may have them in any order.
        static readonly string[] Keys = {
            "about", "opis", "guitar", "amp", "booster", "mod", "fx", "chain", "eq in", "delay", "reverb", "eq", "ns" };
        static readonly string[] Buttons = { "booster", "mod", "fx", "delay", "reverb" };
        static readonly string[] Pickups = { "neck", "both", "bridge", "neck or bridge" };

        // A key with the space after it.
        static readonly Regex Key = new Regex(
            @"^\s*(about|opis|guitar|amp|booster|mod|fx|delay|reverb|eq\s+in|eq|ns|chain)(\s*:\s*|\s+|$)", RegexOptions.IgnoreCase);

        // Nobody says "effect level". The long name works too, and wins when the effect has a "level" of its own.
        static readonly Dictionary<string, string> ShortNames = new Dictionary<string, string> {
            { "effect level", "level" }, { "direct mix", "mix" }, { "low gain", "low" }, { "high gain", "high" } };

        // Always written. The other settings only when they are not where they start.
        static readonly Dictionary<string, string[]> Main = new Dictionary<string, string[]> {
            { "amp", new[] { "gain", "volume", "bass", "middle", "treble", "presence" } },
            { "booster", new[] { "drive", "tone", "bottom", "effect level" } },
            { "delay", new[] { "feedback", "effect level" } },
            { "reverb", new[] { "effect level" } } };

        // ---- reading ----

        public static List<Preset> Read(string text)
        {
            var presets = new List<Preset>();
            var names = new Dictionary<string, int>();  // where each one was
            var keys = new Dictionary<string, int>();   // the same, within one preset
            string group = "";
            int number = 0;
            var rows = Split(text.TrimStart('\uFEFF'));
            foreach (var row in rows)
            {
                number++;
                string line = row.Text.Trim();
                try
                {
                    if (HeadingOf(line) != null) group = HeadingOf(line);
                    else if (IsName(line))
                    {
                        var preset = new Preset { Group = group, Place = presets.Count, Notes = NotesOf(Comments(rows, number - 1)) };
                        preset.Patch.Name = CheckName(Plain(line.Substring(1, line.Length - 2)));
                        OnlyOnce(names, "[" + preset.Name + "]", number);
                        keys.Clear();
                        presets.Add(preset);
                    }
                    else if (line != "" && line[0] != '#')
                    {
                        if (presets.Count == 0)
                            throw Wrong("a preset starts with its name in brackets, like [Rock]", "preset zaczyna się od nazwy w nawiasach, np. [Rock]");
                        string key = KeyOf(line);
                        if (key == null)
                            throw Wrong("I don't know \"{0}\". A line can start with: {1}", "nie znam \"{0}\". Linijka może się zaczynać od: {1}",
                                line.Split(' ')[0], string.Join(", ", Keys));
                        OnlyOnce(keys, "\"" + key + "\"", number);
                        Take(presets[presets.Count - 1], key, line.Substring(Key.Match(line).Length));
                    }
                }
                catch (FormatException e) { throw new RecipeException(number, e.Message); }
            }
            return presets;
        }

        static void OnlyOnce(Dictionary<string, int> seen, string what, int line)
        {
            if (seen.ContainsKey(what))
                throw Wrong("{0} is already on line {1}", "{0} jest już w linijce {1}", what, seen[what]);
            seen.Add(what, line);
        }

        static string CheckName(string name)
        {
            if (name == "")
                throw Wrong("a preset needs a name in the brackets", "w nawiasach musi być nazwa presetu");
            if (name.Length > 16)
                throw Wrong("\"{0}\" is too long, the amp has room for 16 characters", "\"{0}\" się nie zmieści, piec ma miejsce na 16 znaków", name);
            if (name.Any(c => c < 32 || c > 125))
                throw Wrong("the amp can't show \"{0}\", it only knows plain English letters", "piec nie pokaże \"{0}\", nie zna polskich liter", name);
            return name;
        }

        static void Take(Preset preset, string key, string value)
        {
            if (key == "about") preset.AboutEnglish = value;
            else if (key == "opis") preset.AboutPolish = value;
            else
            {
                var parts = Regex.Replace(Plain(value), "[\"`\u201C\u201D]", "").Split(',').Select(p => p.Trim()).Where(p => p != "").ToList();
                if (parts.Count == 0) throw Wrong("there is nothing after \"{0}\"", "po \"{0}\" nic nie ma", key);
                if (key == "guitar") TakeGuitar(preset.Guitar, parts);
                else TakeSound(preset.Patch, key, parts);
            }
        }

        static void TakeGuitar(Guitar guitar, List<string> parts)
        {
            foreach (string part in parts)
            {
                string pickup = Regex.Replace(part.ToLowerInvariant(), " (pickups?|position)$", "");
                if (new[] { "middle", "neck and bridge", "bridge and neck" }.Contains(pickup)) pickup = "both";
                if (pickup == "bridge or neck") pickup = "neck or bridge";
                if (Pickups.Contains(pickup)) guitar.Pickup = pickup;
                else if (Begins(part, "volume")) guitar.Volume = Whole("volume", After(part, "volume"), 0, 10);
                else if (Begins(part, "tone")) guitar.Tone = Whole("tone", After(part, "tone"), 0, 10);
                else if (Begins(part, "tuning")) guitar.Tuning = After(part, "tuning");
                else throw Unknown(part, string.Join(", ", Pickups) + ", volume 7, tone 6, tuning Eb");
            }
        }

        static void TakeSound(Patch p, string key, List<string> parts)
        {
            if (key == "chain")
            {
                int chain = Array.IndexOf(Layout.Chains, string.Join(", ", parts).ToLowerInvariant());
                if (chain < 0)
                    throw Wrong("the amp can't do that order. It can do: {0}", "piec nie zna takiej kolejności. Zna: {0}", string.Join(" / ", Layout.Chains));
                p["OTHER", "chain"] = chain;
                return;
            }
            if (key != "amp")
            {
                bool off = parts.RemoveAll(part => Is(part, "off")) > 0;
                parts.RemoveAll(part => Is(part, "on"));
                p[SwitchBlock(key), SwitchField(key)] = off ? 0 : 1;
                if (Buttons.Contains(key)) p["COLOR", key] = 0;     // green, the first of its three versions
                if (off && parts.Count == 0) return;                // "delay off" says it all
            }

            string effect = "";
            var types = Types(key);
            if (types != null)
            {
                string type = parts.Count == 0 ? "" : parts[0];
                int n = Pick(types, type);
                p[TypeBlock(p, key), "type"] = n;
                if (key == "mod" || key == "fx") effect = types[n] + "/";
                if (key == "reverb")
                {
                    // Big rooms get their low end and stay dense, small ones would only get muddy.
                    bool big = types[n] == "HALL" || types[n] == "MODULATE";
                    p["REVERB(1)", "low cut"] = Array.IndexOf(Layout.LowCut, big ? 25 : 400);
                    p["REVERB(1)", "density"] = big ? 10 : 5;
                }
                parts.RemoveAt(0);
            }
            foreach (string part in parts) TakeSetting(p, key, effect, part);
        }

        static void TakeSetting(Patch p, string key, string effect, string part)
        {
            string block = BlockOf(p, key);
            if (key == "amp" && Is(part, "variation")) part = "variation 1";
            if (key == "ns" && char.IsDigit(part[0])) part = "threshold " + part;

            // "420 ms", "2.6 s"
            var time = Regex.Match(part, @"^(?:time )?(\d[\d.]*) ?(ms|s)?$", RegexOptions.IgnoreCase);
            if (time.Success && (key == "delay" || key == "reverb"))
            {
                bool delay = key == "delay";
                double t = Number(time.Groups[1].Value);
                if (delay && Is(time.Groups[2].Value, "s")) t *= 1000;
                if (!delay && Is(time.Groups[2].Value, "ms")) t /= 1000;
                if (delay ? t < 1 || t > 2000 : t < 0.1 || t > 10)
                    throw Wrong("the time goes from {0} to {1}, not {2}", "czas może mieć od {0} do {1}, a tu jest {2}", delay ? "1" : "0.1", delay ? "2000 ms" : "10 s", part);
                p[block, "time"] = (int)Math.Round(delay ? t : t * 10);
                return;
            }

            var settings = Settings(block, effect);
            // "lowmid 250 -2" is 250 Hz, two dB down
            var mid = Regex.Match(part, @"^(lowmid|highmid) (\d[\d.]* ?k?(?:hz)?) ([+-]?\d\S*(?: db)?)$", RegexOptions.IgnoreCase);
            if (mid.Success && settings.Any(s => s.FullName == "lowmid freq"))
            {
                foreach (string end in new[] { "freq", "gain" })
                {
                    var s = settings.First(x => x.FullName == mid.Groups[1].Value.ToLowerInvariant() + " " + end);
                    p[block, s.Field.Name] = Value(s, mid.Groups[end == "freq" ? 2 : 3].Value);
                }
                return;
            }

            var setting = settings.Where(s => Begins(part, s.Name)).OrderByDescending(s => s.Name.Length).FirstOrDefault()
                ?? settings.FirstOrDefault(s => Begins(part, s.FullName));
            if (setting == null)
            {
                if (settings.Any(s => Is(part, s.Name) || Is(part, s.FullName)))
                    throw Wrong("\"{0}\" needs a value after it", "po \"{0}\" musi być wartość", part);
                throw Unknown(part, (key == "delay" ? "420 ms, " : key == "reverb" ? "2.6 s, " : "") + string.Join(", ",
                    settings.Where(s => !s.FullName.EndsWith("mid gain")).Select(s => s.Name.Replace("mid freq", "mid 250 -2"))));
            }
            p[block, setting.Field.Name] = Value(setting, After(part, Begins(part, setting.Name) ? setting.Name : setting.FullName));
        }

        static int Value(Setting s, string text)
        {
            string[] names;
            if (Layout.Choices.TryGetValue(s.Field.Name, out names)) return Pick(names, text);
            var scale = s.Field.Scale;
            if (scale == null) return Whole(s.Name, text, s.Field.Min, s.Field.Max);
            int at = Array.IndexOf(scale, Is(text, "flat") ? 0 : Number(text));
            if (at < 0)
                throw Wrong("{0} can't be {1}. Choose: {2}", "{0} nie może mieć {1}. Do wyboru: {2}", s.Name, text, string.Join(", ", scale.Select(x => Hertz(x))));
            return at;
        }

        static int Pick(string[] names, string name)
        {
            int at = Array.FindIndex(names, n => Is(n, name));
            if (at < 0) throw Wrong("there is no \"{0}\" here. Choose: {1}", "nie ma tu \"{0}\". Do wyboru: {1}", name, string.Join(", ", names));
            return at;
        }

        static int Whole(string name, string text, int min, int max)
        {
            double n = Math.Round(Number(text));
            if (n < min || n > max)
                throw Wrong("{0} goes from {1} to {2}, not {3}", "{0} może mieć od {1} do {2}, a tu jest {3}", name, min, max, text);
            return (int)n;
        }

        static double Number(string text)
        {
            var m = Regex.Match(text, @"^([+-]?\d+(?:\.\d+)?) ?(k?)(?:hz|db|ms|%)?$", RegexOptions.IgnoreCase);
            if (!m.Success) throw Wrong("\"{0}\" is not a number", "\"{0}\" to nie liczba", text);
            return double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * (m.Groups[2].Value == "" ? 1 : 1000);
        }

        // ---- writing ----

        /// <summary>The whole preset, from its name down.</summary>
        public static string Write(Preset p)
        {
            var empty = new Preset();
            var lines = Keys.Where(k => k == "amp" || k == "ns" || Describe(p, k) != Describe(empty, k)).Select(k => k.PadRight(9) + Describe(p, k));
            return string.Concat(new[] { "[" + p.Name + "]" }.Concat(Commented(p.Notes)).Concat(lines).Select(l => l + Environment.NewLine));
        }

        /// <summary>
        /// Changes one preset in a file, its words, comments and the guitar included. Lines that still say the same are left
        /// the way and where somebody wrote them, and so is everything around.
        /// </summary>
        public static string Update(string text, int place, Preset p)
        {
            var old = Read(text)[place];
            var rows = Split(text);
            int start = Starts(rows)[place];
            var lines = rows.GetRange(start, EndOf(rows, start) - start).Where(r => KeyOf(r.Text) != null).ToDictionary(r => KeyOf(r.Text));
            string newline = NewLine(rows);

            var last = rows[start];     // a new line goes below this one
            if (old.Name != p.Name) last.Text = Regex.Replace(last.Text, @"\[.*\]", m => "[" + p.Name + "]");
            var notes = Commented(p.Notes).Select(l => new Row { Text = l, End = newline }).ToList();
            if (NotesOf(notes) != old.Notes)
            {
                foreach (var row in Comments(rows, start)) rows.Remove(row);
                if (last.End == "") last.End = newline;
                rows.InsertRange(start + 1, notes);
            }
            foreach (var row in Comments(rows, start))
                if (row == rows[rows.IndexOf(last) + 1]) last = row;
            foreach (string key in Keys)
            {
                Row row;
                string now = Describe(p, key);
                bool same = now == Describe(old, key);
                if (lines.TryGetValue(key, out row))
                {
                    string head = Key.Match(row.Text).Value;
                    if (head.TrimEnd() == head) head = head.PadRight(9);
                    if (!same) row.Text = head + now;
                    if (now == "") { rows.Remove(row); continue; }      // no description or nothing to set on the guitar
                }
                else if (!same)
                {
                    row = new Row { Text = key.PadRight(9) + now, End = newline };
                    if (last.End == "") { last.End = newline; row.End = ""; }
                    rows.Insert(rows.IndexOf(last) + 1, row);
                }
                if (row != null && rows.IndexOf(row) > rows.IndexOf(last)) last = row;
            }
            return Join(rows);
        }

        /// <summary>Takes one preset out of a file, with the comments that belong to it.</summary>
        public static string Remove(string text, int place)
        {
            var rows = Split(text);
            int start = Starts(rows)[place], last = LastOf(rows, start), end = EndOf(rows, start);
            while (last + 1 < end && rows[last + 1].Text.Trim() == "") last++;
            rows.RemoveRange(start, last + 1 - start);
            return Join(rows);
        }

        /// <summary>Is there a heading like that in the file?</summary>
        public static bool HasGroup(string text, string group)
        {
            return Split(text).Any(r => Is(HeadingOf(r.Text), group));
        }

        /// <summary>
        /// Puts presets at the end of a group, one empty line away from what is around them. "" is the part above the first
        /// heading. A group that isn't there yet begins at the end of the file.
        /// </summary>
        public static string Insert(string text, string recipe, string group)
        {
            var rows = Split(text);
            string newline = NewLine(rows);
            int heading = group == "" ? -1 : rows.FindIndex(r => Is(HeadingOf(r.Text), group)), end = rows.Count;
            if (group != "" && heading < 0) recipe = "## " + group + "\n\n" + recipe.Trim();
            else
            {
                int next = rows.FindIndex(heading + 1, r => HeadingOf(r.Text) != null), top = next;
                if (next >= 0) end = next;
                // A comment right above the next heading is about that one.
                while (top > heading + 1 && IsComment(rows[top - 1].Text)) top--;
                if (top > heading + 1 && rows[top - 1].Text.Trim() == "") end = top;
            }

            string before = Join(rows.GetRange(0, end)).TrimEnd(), after = Join(rows.GetRange(end, rows.Count - end));
            var added = Split(recipe.Trim());
            added = added.Where((r, i) => r.Text.Trim() != "" || added[i - 1].Text.Trim() != "").ToList();
            return (before == "" ? "" : before + newline + newline) + string.Concat(added.Select(r => r.Text + newline)) + (after == "" ? "" : newline + after);
        }

        /// <summary>
        /// What somebody copied from a chat or a forum, without the talk around the preset. The rest stays on the same
        /// lines, so the numbers in error messages are right.
        /// </summary>
        public static string Clean(string text)
        {
            var rows = Split(text.TrimStart('\uFEFF'));
            bool inside = !rows.Any(r => r.Text.Trim().StartsWith("```")), started = false;
            foreach (var row in rows)
            {
                string line = row.Text.Trim();
                bool fence = line.StartsWith("```");
                if (fence) inside = !inside;
                started |= inside && IsName(line);
                if (fence || !inside || !started || HeadingOf(line) != null) row.Text = "";
            }
            return Join(rows);
        }

        /// <summary>Is there a line for everything you can hear in this patch?</summary>
        public static bool Fits(Patch p)
        {
            if (Tsl.Odd(p) != null) return false;
            bool more = p["SOLO_COM", "on"] == 1 || p["CONTOUR_COM", "select"] > 0 || p["PEDALFX_COM", "on"] == 1 || p["SENDRETURN", "on"] == 1
                || p["SW", "delay2"] == 1 || p["OTHER", "cabinet resonance"] > 0;
            bool harmony = p["OTHER", "master key"] > 0 && (p.EffectIn("mod").Name == "HARMONIST" || p.EffectIn("fx").Name == "HARMONIST");
            bool pedals = Layout.Blocks.Any(b => b.Name.StartsWith("ASSIGN_") && !b.Defaults.SequenceEqual(p.Bytes.Skip(b.Start).Take(b.Size)));
            // "eq in" is always the first equalizer, in front of the amp, and "eq" the second, behind it. Both parametric.
            bool strangeEq = new[] { 1, 2 }.Any(n => p["EQ_EACH(" + n + ")", "on"] == 1
                && (p["EQ_EACH(" + n + ")", "position"] != n - 1 || p["EQ_EACH(" + n + ")", "type"] != 0));
            if (more || harmony || pedals || strangeEq) return false;

            // The lines are the only thing that stays, so they have to say it all.
            var preset = new Preset { Patch = p.Clone() };
            preset.Patch.Name = "x";
            string text = Write(preset);
            return Write(Read(text)[0]) == text;
        }

        /// <summary>
        /// Everything about a preset that is not the sound, for files with room for a note only. Plain sentences, because
        /// other programs show them too.
        /// </summary>
        public static string Memo(Preset p)
        {
            string about = Describe(p, "about"), opis = Describe(p, "opis"), guitar = Describe(p, "guitar");
            return string.Join("\n", new[] { about, opis == "" ? "" : "Opis: " + opis, guitar == "" ? "" : "Guitar: " + guitar }
                .Concat(Commented(p.Notes)).Where(l => l != ""));
        }

        public static void TakeMemo(Preset p, string memo)
        {
            var about = new List<string>();
            var rows = Split(memo);
            p.Notes = NotesOf(rows.Where(r => IsComment(r.Text)));
            foreach (string line in rows.Where(r => !IsComment(r.Text)).Select(r => r.Text.Trim()).Where(l => l != ""))
            {
                if (line.StartsWith("Opis: ")) p.AboutPolish = line.Substring(6);
                else if (line.StartsWith("Guitar: "))
                {
                    try { Take(p, "guitar", line.Substring(8)); }
                    catch (FormatException) { about.Add(line); }    // "Guitar: my old Strat"
                }
                else about.Add(line);
            }
            p.AboutEnglish = string.Join(" ", about);
        }

        /// <summary>What stands after the key.</summary>
        static string Describe(Preset p, string key)
        {
            switch (key)
            {
                case "about": return Regex.Replace(p.AboutEnglish, @"\s+", " ").Trim();
                case "opis": return Regex.Replace(p.AboutPolish, @"\s+", " ").Trim();
                case "guitar": return Describe(p.Guitar);
                case "chain": return Layout.Chains[p.Patch["OTHER", "chain"]];
                default: return Describe(p.Patch, key);
            }
        }

        static string Describe(Guitar g)
        {
            var said = new List<string>();
            if (g.Pickup != "") said.Add(g.Pickup);
            if (g.Volume != null) said.Add("volume " + g.Volume);
            if (g.Tone != null) said.Add("tone " + g.Tone);
            if (g.Tuning != "") said.Add("tuning " + g.Tuning.Replace(',', ' '));
            return string.Join(", ", said);
        }

        static string Describe(Patch p, string key)
        {
            string block = BlockOf(p, key), effect = "";
            var said = new List<string>();
            var start = Patch.Blank();      // what the line gives when it says nothing but the type
            var types = Types(key);
            if (types != null)
            {
                said.Add(types[p[TypeBlock(p, key), "type"]]);
                if (key == "mod" || key == "fx") effect = said[0] + "/";
                TakeSound(start, key, new List<string>(said));
            }
            string startBlock = BlockOf(start, key);

            if (key == "amp" && p[block, "variation"] == 1) said.Add("variation");
            if (key == "delay") said.Add(Digits(p[block, "time"]) + " ms");
            if (key == "reverb") said.Add((p[block, "time"] / 10.0).ToString("0.0", CultureInfo.InvariantCulture) + " s");
            if (key == "ns") said.Add(Digits(p[block, "threshold"]));

            var settings = Settings(block, effect);
            var main = Main.ContainsKey(key) ? Main[key] : new string[0];
            Func<Setting, string> value = s => Show(s.Field, p[block, s.Field.Name]);
            Func<Setting, bool> matters = s => main.Contains(s.FullName) || Layout.Choices.ContainsKey(s.Field.Name)
                || p[block, s.Field.Name] != start[startBlock, s.Field.Name];
            foreach (var s in settings.OrderBy(s => main.Contains(s.FullName) ? Array.IndexOf(main, s.FullName) : main.Length))
            {
                if (key == "amp" && s.Name == "variation" || key == "ns" && s.Name == "threshold" || s.FullName.EndsWith("mid gain")) continue;
                if (s.FullName.EndsWith("mid freq"))
                {
                    var gain = settings.First(g => g.FullName == s.FullName.Replace("freq", "gain"));
                    if (matters(s) || matters(gain)) said.Add(s.FullName.Replace("freq", "") + value(s) + " " + value(gain));
                }
                else if (matters(s)) said.Add(s.Name + " " + value(s));
            }
            if (said.Count == 0) said.Add("level 0");       // an equalizer that is on and does nothing
            if (key != "amp" && p[SwitchBlock(key), SwitchField(key)] == 0) said.Add("off");
            return string.Join(", ", said);
        }

        static string Show(Field field, int value)
        {
            string[] names;
            if (Layout.Choices.TryGetValue(field.Name, out names)) return names[value];
            return field.Scale == null ? Digits(value) : Hertz(field.Scale[value]);
        }

        static string Hertz(double number) { return number == 0 ? "flat" : Digits(number); }

        static string Digits(double number) { return number.ToString(CultureInfo.InvariantCulture); }

        // ---- where things are ----

        /// <summary>One thing a line can set.</summary>
        sealed class Setting
        {
            public string Name, FullName;   // "level", "effect level"
            public Field Field;
        }

        static List<Setting> Settings(string block, string effect)
        {
            var fields = Layout.Find(block).Fields.Where(f => f.Name.StartsWith(effect, StringComparison.Ordinal)).ToArray();
            var names = fields.Select(f => f.Name.Substring(effect.Length)).ToArray();
            var settings = new List<Setting>();
            for (int i = 0; i < fields.Length; i++)
            {
                string name = names[i], brief;
                if (name == "on" || effect == "" && (name == "type" || name == "time")) continue;   // these have their own way
                if (!ShortNames.TryGetValue(name, out brief) || names.Contains(brief)) brief = name;
                settings.Add(new Setting { Name = brief, FullName = name, Field = fields[i] });
            }
            return settings;
        }

        static string[] Types(string key)
        {
            switch (key)
            {
                case "amp": return Layout.Amps;
                case "booster": return Layout.Boosters;
                case "mod": case "fx": return Layout.Effects.Select(e => e.Name).ToArray();
                case "delay": return Layout.Delays;
                case "reverb": return Layout.Reverbs;
                default: return null;
            }
        }

        /// <summary>An effect has three blocks, one for each colour of its button. Only the one in use counts.</summary>
        static string BlockOf(Patch p, string key)
        {
            switch (key)
            {
                case "amp": return "AMP";
                case "eq in": return "EQ_PEQ(1)";
                case "eq": return "EQ_PEQ(2)";
                case "ns": return "NS";
                case "mod": case "fx": return "FX_DETAIL(" + p.Slot(key) + ")";
                default: return key.ToUpperInvariant() + "(" + p.Slot(key) + ")";
            }
        }

        static string TypeBlock(Patch p, string key) { return BlockOf(p, key).Replace("FX_DETAIL", "FX"); }

        static string SwitchBlock(string key)
        {
            return key == "ns" ? "NS" : key == "eq in" ? "EQ_EACH(1)" : key == "eq" ? "EQ_EACH(2)" : "SW";
        }

        static string SwitchField(string key) { return SwitchBlock(key) == "SW" ? key : "on"; }

        // ---- text ----

        /// <summary>A line and what ends it, so that a file can be put back together exactly as it was.</summary>
        sealed class Row
        {
            public string Text, End;
        }

        static List<Row> Split(string text)
        {
            return Regex.Matches(text, @"([^\r\n]*)(\r\n|\r|\n|\z)").Cast<Match>().Where(m => m.Length > 0)
                .Select(m => new Row { Text = m.Groups[1].Value, End = m.Groups[2].Value }).ToList();
        }

        static string Join(List<Row> rows) { return string.Concat(rows.Select(r => r.Text + r.End)); }

        static string NewLine(List<Row> rows)
        {
            return rows.Count > 0 && rows[0].End != "" ? rows[0].End : Environment.NewLine;
        }

        static List<int> Starts(List<Row> rows)
        {
            return Enumerable.Range(0, rows.Count).Where(i => IsName(rows[i].Text.Trim())).ToList();
        }

        static int EndOf(List<Row> rows, int start)
        {
            int next = rows.FindIndex(start + 1, r => IsName(r.Text.Trim()) || HeadingOf(r.Text) != null);
            return next < 0 ? rows.Count : next;
        }

        /// <summary>The last line that is about this preset. A comment right under it counts, after a gap it's already about the next one.</summary>
        static int LastOf(List<Row> rows, int start)
        {
            int end = EndOf(rows, start), last = start;
            for (int i = start; i < end; i++)
                if (KeyOf(rows[i].Text) != null) last = i;
            while (last + 1 < end && rows[last + 1].Text.Trim() != "") last++;
            return last;
        }

        static List<Row> Comments(List<Row> rows, int start)
        {
            return rows.GetRange(start, LastOf(rows, start) + 1 - start).Where(r => IsComment(r.Text)).ToList();
        }

        /// <summary>Comments without what makes them comments.</summary>
        static string NotesOf(IEnumerable<Row> comments)
        {
            return string.Join("\n", comments.Select(r => Regex.Replace(r.Text.Trim(), "^# ?", "").Trim()));
        }

        /// <summary>And back.</summary>
        static IEnumerable<string> Commented(string notes)
        {
            return notes.Trim() == "" ? new string[0] : Split(notes.Trim()).Select(r => ("# " + r.Text.Trim()).TrimEnd());
        }

        static bool IsComment(string line) { return line.TrimStart().StartsWith("#"); }

        static bool IsName(string line) { return line.Length > 1 && line[0] == '[' && line[line.Length - 1] == ']'; }

        /// <summary>"## Songs" gives "Songs", any other line null.</summary>
        static string HeadingOf(string line)
        {
            var m = Regex.Match(line, @"^\s*##(?!#)\s*(\S.*?)\s*#*\s*$");
            return m.Success ? Regex.Replace(m.Groups[1].Value, @"\s+", " ") : null;
        }

        static string KeyOf(string line)
        {
            var m = Key.Match(line);
            return m.Success ? Regex.Replace(m.Groups[1].Value, @"\s+", " ").ToLowerInvariant() : null;
        }

        /// <summary>Undoes what chats and word processors do to text: curly quotes, long minuses, hard spaces.</summary>
        static string Plain(string text)
        {
            text = text.Replace('\u2018', '\'').Replace('\u2019', '\'').Replace('\u2212', '-').Replace('\u2013', '-').Replace("\u2192", "->");
            return Regex.Replace(text, @"\s+", " ").Trim();
        }

        static bool Is(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        static bool Begins(string part, string name) { return part.StartsWith(name + " ", StringComparison.OrdinalIgnoreCase); }

        static string After(string part, string name) { return part.Substring(name.Length + 1); }

        static FormatException Unknown(string part, string allowed)
        {
            return Wrong("I don't know \"{0}\". Here you can write: {1}", "nie znam \"{0}\". Tu można wpisać: {1}", part, allowed);
        }

        static FormatException Wrong(string english, string polish, params object[] values)
        {
            return new FormatException(string.Format(Text.Say(english, polish), values));
        }
    }
}
