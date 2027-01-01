using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace KatanaLoader
{
    static partial class Tests
    {
        static void Files()
        {
            StarterPack();
            RecipeWords();
            RecipeMistakes();
            RecipeUpdates();
            RecipeFits();
            ChatHelp();
            TslFiles();
            LibraryFolder();
        }

        static string Embedded(string name)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (var reader = new StreamReader(stream, Encoding.UTF8)) return reader.ReadToEnd();
        }

        static Preset One(string lines)
        {
            return Recipe.Read("[Test]\n" + lines)[0];
        }

        static void StarterPack()
        {
            var presets = Recipe.Read(Embedded("Humbuckers.txt"));
            Same(presets.Count, 18, "presets in the starter pack");
            Same(string.Join(", ", presets.Select(p => p.Group).Distinct()), "Styles, Songs", "its headings");
            foreach (var p in presets)
            {
                var back = Recipe.Read(Recipe.Write(p))[0];
                Check(back.Patch.Same(p.Patch), p.Name + " reads back the same");
                Same(back.AboutEnglish + back.AboutPolish + Recipe.Memo(back), p.AboutEnglish + p.AboutPolish + Recipe.Memo(p), p.Name + ", words");
                Check(p.Notes != "" == (p.Group == "Songs"), p.Name + ", what it was recorded with");
                Check(p.AboutEnglish != "" && p.AboutPolish != "" && p.Guitar.Pickup != "", p.Name + " says what it is for and which pickup");
                Check(Recipe.Fits(p.Patch), p.Name + " fits in a recipe");
            }
        }

        static void RecipeWords()
        {
            var p = One("amp Crunch, variation, gain 62\nbooster t-scream, drive 10, level 66, off\nmod COMP, type d-comp, level 40\nfx CHORUS, mix 70\n" +
                "delay ANALOG, 420 ms, high cut 5000\nreverb HALL, 2.6 s, level 30\neq lowmid 250 -2, low 3, high cut flat\nns 12, release 15").Patch;
            Same(Layout.Amps[p["AMP", "type"]] + p["AMP", "variation"] + p["AMP", "gain"], "Crunch162", "amp");
            Same(p["BOOSTER(1)", "type"], 11, "booster");
            Same(p["BOOSTER(1)", "effect level"], 66, "level is short for effect level");
            Same(p["SW", "booster"] + " " + p["SW", "mod"], "0 1", "off");
            Same(p["COLOR", "booster"], 0, "always the green version");
            Same(p["FX_DETAIL(1)", "COMP/type"] + " " + p["FX_DETAIL(1)", "COMP/level"], "3 40", "effect in MOD");
            Same(p["FX_DETAIL(4)", "CHORUS/direct mix"], 70, "effect in FX");
            Same(p["DELAY(1)", "time"] + " " + p["DELAY(1)", "high cut"], "420 9", "delay");
            Same(p["REVERB(1)", "time"] + " " + p["REVERB(1)", "low cut"], "26 2", "a hall keeps its low end");
            Same(p["EQ_PEQ(2)", "lowmid freq"] + " " + p["EQ_PEQ(2)", "lowmid gain"] + " " + p["EQ_PEQ(2)", "low gain"], "11 -2 3", "eq behind the amp");
            Same(p["NS", "threshold"] + " " + p["NS", "release"], "12 15", "gate");

            // The way chats write it
            p = One("Amp: Clean, gain 34\nbooster \u201960S FUZZ, drive 30\ndelay analog, 0.4 s\neq in lowmid 250 Hz \u22122 dB, high cut 8 kHz\nns off").Patch;
            Same(p["BOOSTER(1)", "type"], 18, "a curly quote");
            Same(p["DELAY(1)", "time"], 400, "seconds in a delay");
            Same(p["EQ_PEQ(1)", "lowmid gain"] + " " + p["EQ_PEQ(1)", "high cut"], "-2 11", "units and a long minus");
            Same(p["NS", "on"], 0, "gate off");
            Same(One("guitar \"neck or bridge\"").Guitar.Pickup, "neck or bridge", "quotes around a value");

            var g = One("guitar Neck, volume 7, tone 6, tuning Eb").Guitar;
            Same(g.Pickup + g.Volume + g.Tone + g.Tuning, "neck76Eb", "guitar");
            foreach (var middle in new[] { "both", "middle", "both pickups", "neck and bridge", "bridge and neck" })
                Same(One("guitar " + middle).Guitar.Pickup, "both", "\"" + middle + "\" is the switch in the middle");
        }

        static void RecipeMistakes()
        {
            string start = "# comment\r\n\r\n[Rock]\r\n";
            var mistakes = new[] {
                new[] { "amp Clean, gain 34", "1", "in brackets" },
                new[] { start + "amp Twin, gain 34", "4", "Acoustic, Clean, Pushed" },
                new[] { start + "amp Clean, gian 34", "4", "gain, volume, bass" },
                new[] { start + "amp Clean, gain 134", "4", "from 0 to 100" },
                new[] { start + "amp Clean, gain", "4", "needs a value" },
                new[] { start + "amp Clean, gain x", "4", "not a number" },
                new[] { start + "ns 12\r\namplifier Clean", "5", "guitar, amp, booster" },
                new[] { start + "ns 12\r\nns 14", "5", "line 4" },
                new[] { start + "eq lowmid 260 -2", "4", "200, 250, 315" },
                new[] { start + "delay DIGITAL, 3 s", "4", "2000 ms" },
                new[] { start + "mod COMP, type NICE", "4", "D-COMP" },
                new[] { start + "chain amp, booster", "4", "mod, booster, fx, amp" },
                new[] { start + "guitar front", "4", "neck or bridge" },
                new[] { start + "ns 12\r\n\r\n[Rock]", "6", "line 3" },
                new[] { start + "[Smells Like Teen Spirit]", "4", "16" },
                new[] { start + "[\u017B\u00F3\u0142w]", "4", "plain English letters" } };
            foreach (var m in mistakes)
                try { Recipe.Read(m[0]); Check(false, "nobody complained about " + m[0]); }
                catch (RecipeException e)
                {
                    Same(e.Line.ToString(), m[1], "line of: " + e.Message);
                    Check(e.Message.StartsWith("line " + m[1] + ": ") && e.Message.Contains(m[2]), "\"" + e.Message + "\" should mention " + m[2]);
                }
            Text.Polish = true;
            Throws(() => Recipe.Read(start + "amp Clean, gain 134"), "linijka 4: gain mo\u017Ce mie\u0107 od 0 do 100");
            Text.Polish = false;
        }

        static void RecipeUpdates()
        {
            string file = "# mine\r\n\r\n## Songs\r\n[One]\r\n# from the record\r\nns    12\r\nabout  First\r\namp  Clean , gain 34\r\n\r\n# next\r\n" +
                "[Two]\r\namp      Brown, gain 60\r\nmod CHORUS, off";
            var one = Recipe.Read(file)[0];
            Same(Recipe.Update(file, 0, one), file, "nothing changed");

            one.Patch["AMP", "gain"] = 40;
            string louder = file.Replace("amp  Clean , gain 34", "amp  Clean, gain 40, volume 50, bass 50, middle 50, treble 50, presence 50");
            Same(Recipe.Update(file, 0, one), louder, "one knob");

            one.Patch["SW", "delay"] = 1;
            Same(Recipe.Update(file, 0, one), louder.Replace("presence 50\r\n", "presence 50\r\ndelay    DIGITAL, 400 ms, feedback 22, level 50\r\n"), "a new line goes under the amp");

            var two = Recipe.Read(file)[1];
            two.Patch.Name = "Three";
            two.Patch["SW", "mod"] = 1;
            two.Guitar.Pickup = "neck";
            string moved = file.Replace("[Two]\r\n", "[Three]\r\nguitar   neck\r\n").Replace("mod CHORUS, off", "mod CHORUS");
            Same(Recipe.Update(file, 1, two), moved, "name, guitar and a button");
            two.Guitar = new Guitar { Pickup = "both", Volume = 7 };
            Same(Recipe.Update(moved, 1, two), moved.Replace("guitar   neck", "guitar   both, volume 7"), "the switch and a knob");
            two.Guitar = new Guitar();
            Same(Recipe.Update(moved, 1, two), moved.Replace("guitar   neck\r\n", ""), "nothing to set on the guitar");
            one = Recipe.Read(file)[0];
            one.AboutPolish = "Pierwszy";
            Same(Recipe.Update(file, 0, one), file.Replace("about  First\r\n", "about  First\r\nopis     Pierwszy\r\n"), "a description more");
            two = Recipe.Read("[Two]\n# from the record\nns 12\n")[0];
            two.AboutEnglish = "Second";
            Same(Recipe.Update("[Two]\n# from the record\nns 12\n", 0, two), "[Two]\n# from the record\nabout    Second\nns 12\n", "the comment stays right under the name");

            // comments
            Same(one.Notes + Recipe.Read(file)[1].Notes, "from the record", "a comment after a gap is about the next one");
            one = Recipe.Read(file)[0];
            one.Notes = "from the album\nside B";
            Same(Recipe.Update(file, 0, one), file.Replace("# from the record", "# from the album\r\n# side B"), "other comments");
            one.Notes = "";
            Same(Recipe.Update(file, 0, one), file.Replace("# from the record\r\n", ""), "and none");
            two = Recipe.Read(file)[1];
            two.Notes = "a\n\nb";
            Same(Recipe.Update(file, 1, two), file.Replace("[Two]\r\n", "[Two]\r\n# a\r\n#\r\n# b\r\n"), "new ones go under the name");
            Same(Recipe.Read(Recipe.Write(two))[0].Notes, two.Notes, "they are written and read back");
            string between = "[One]\nns 12\n# loud!\namp Lead, gain 50\n";
            one = Recipe.Read(between)[0];
            one.Patch["NS", "threshold"] = 13;
            Same(Recipe.Update(between, 0, one), between.Replace("ns 12", "ns 13"), "a comment further down stays where it is");

            Same(Recipe.Remove(file, 0), file.Remove(file.IndexOf("[One]"), file.IndexOf("# next") - file.IndexOf("[One]")), "the first one out");
            Same(Recipe.Remove(file, 1), file.Remove(file.IndexOf("[Two]")), "the last one out");
        }

        static void RecipeFits()
        {
            Check(Recipe.Fits(Patch.Blank()), "an empty patch fits");
            var p = Patch.Blank();
            p["COLOR", "delay"] = 2; p["SW", "delay"] = 1; p["DELAY(3)", "time"] = 555; p["DELAY(3)", "mod rate"] = 77; p["NS", "on"] = 0;
            Check(Recipe.Fits(p), "the red version of an effect fits too");
            var back = Recipe.Read(Recipe.Write(new Preset { Patch = p }).Replace("[]", "[x]"))[0].Patch;
            Same(back["COLOR", "delay"] + " " + back["DELAY(1)", "type"] + " " + back["DELAY(1)", "time"] + " " + back["DELAY(1)", "mod rate"], "0 4 555 77", "and comes back as the green one");

            foreach (var other in new[] { "SOLO_COM/on", "CONTOUR_COM/select", "PEDALFX_COM/on", "SENDRETURN/on", "SW/delay2", "OTHER/cabinet resonance" })
            {
                p = Patch.Blank();
                p[other.Split('/')[0], other.Split('/')[1]] = 1;
                Check(!Recipe.Fits(p), other + " has no line in a recipe");
            }
            p = One("eq lowmid 250 -2").Patch;
            p["EQ_EACH(2)", "type"] = 1;
            Check(!Recipe.Fits(p), "neither has the graphic equalizer");
        }

        /// <summary>A chat only knows what we tell it.</summary>
        static void ChatHelp()
        {
            string help = Embedded("ChatHelp.txt");
            foreach (var name in Layout.Amps.Concat(Layout.Boosters).Concat(Layout.Delays).Concat(Layout.Reverbs).Concat(Layout.Chains))
                Check(help.Contains(name), "the text for chats lacks " + name);
            Same(Recipe.Read(Recipe.Clean(help)).Count, 6, "the examples in it");

            // Every effect with the values it starts from: "COMP: type BOSS COMP (or HI-BAND...), sustain 50"
            var lines = help.Split('\n').Select(l => Regex.Replace(l, @" ?\([^)]*\)|\. .*|\r", "")).ToList();
            foreach (var effect in Layout.Effects)
            {
                string line = lines.FirstOrDefault(l => l.StartsWith(effect.Name + ": "));
                Check(line != null, "the text for chats lacks " + effect.Name);
                if (line == null) continue;
                var p = One("mod " + line.Replace(effect.Name + ": ", effect.Name + ", ")).Patch;
                var block = Layout.Find("FX_DETAIL(1)");
                Check(p.Bytes.Skip(block.Start).Take(block.Size).SequenceEqual(block.Defaults), effect.Name + " starts from what the text says");
            }
        }

        static void TslFiles()
        {
            var patches = Recipe.Read(Embedded("Humbuckers.txt")).Take(3).Select(p => p.Patch).ToList();
            string json = Tsl.Write("Zestaw \"\u017C\"", patches);
            var back = Tsl.Read(json);
            Check(back.Count == 3 && back.Zip(patches, (a, b) => a.Same(b)).All(same => same), "a .tsl reads back the same");
            Same(Tsl.NameOf(json), "Zestaw \"\u017C\"", "its name");

            Throws(() => Tsl.Read(json.Replace("KATANA Gen3", "KATANA MkII")), "KATANA MkII");
            Throws(() => Tsl.Read(json.Substring(0, 5000)), "damaged");
            Throws(() => Tsl.Read("[Rock]"), "not a Tone Studio file");
            Throws(() => Tsl.Read(json.Replace("\"PATCH%FX(1)\":[\"03\"]", "\"PATCH%FX(1)\":[\"33\"]")), "FX(1) type 51");
            Same(Tsl.Read(json.Replace("\"PATCH%NS\"", "\"PATCH%XX\""))[0]["NS", "threshold"], 5, "a missing block keeps the amp's default");

            string noted = json.Replace("\"memo\":\"\"", "\"memo\":{\"memo\":\"Loud\",\"isToneCentralPatch\":false}");
            patches[1]["AMP", "gain"] = 11;
            var preset = Tsl.ReadPresets(noted)[1];
            preset.Patch = patches[1];
            string changed = Tsl.Update(noted, 1, preset);
            Check(Tsl.Read(changed).Zip(patches, (a, b) => a.Same(b)).All(same => same), "one patch changed, the others not");
            Check(preset.AboutEnglish == "Loud" && changed.Split(new[] { "{\"memo\":\"Loud\"," }, 0).Length == 4, "the notes stay");
            preset.AboutPolish = "G\u0142o\u015Bno";
            preset.Guitar = new Guitar { Pickup = "both", Volume = 7, Tone = 6 };
            Check(Tsl.Update(noted, 1, preset).Contains("Guitar: both, volume 7, tone 6"), "the guitar goes to the note");
            preset = Tsl.ReadPresets(Tsl.Update(noted, 1, preset))[1];
            Same(preset.AboutEnglish + preset.AboutPolish + preset.Guitar.Pickup + preset.Guitar.Volume + preset.Guitar.Tone, "LoudG\u0142o\u015Bnoboth76", "and comes back from it");
            preset.Notes = "a Vox\nno pedals";
            preset = Tsl.ReadPresets(Tsl.Update(noted, 1, preset))[1];
            Same(preset.AboutEnglish + "/" + preset.Notes, "Loud/a Vox\nno pedals", "so do the comments");
            Same(string.Join(", ", Tsl.Read(Tsl.Remove(noted, 1)).Select(p => p.Name)), patches[0].Name + ", " + patches[2].Name, "one patch out");
        }

        static void LibraryFolder()
        {
            string folder = Path.Combine(Path.GetTempPath(), "katana-tests-" + Guid.NewGuid().ToString("N"));
            Func<string, string> at = name => Path.Combine(folder, name);
            try
            {
                using (var library = new Library(folder, false))
                {
                    int news = 0;
                    library.Changed += () => news++;
                    Same(library.Presets.Count, 0, "a new library");

                    // our own files
                    var rock = library.Add(One("# a Marshall\nabout Loud\nguitar bridge\namp Crunch, gain 48"));
                    Same(rock.File + rock.Group + rock.Place + rock.Notes, at("My presets.txt") + "0a Marshall", "where it went, comment and all");
                    Same(library.Add(rock).Name, "Test 2", "the same name again");
                    var louder = rock.Patch.Clone();
                    louder["AMP", "gain"] = 60;
                    rock.Guitar = new Guitar { Pickup = "both", Tone = 6 };
                    rock = library.Save(rock, louder);
                    Same(rock.Patch["AMP", "gain"] + rock.About + rock.Guitar.Pickup + rock.Guitar.Tone, "60Loudboth6", "saved with its words and the guitar");
                    Same(library.Presets[1].Patch["AMP", "gain"], 48, "the other one stays");
                    Check(library.Presets[0] == rock, "the list has the new one");
                    library.Refresh();
                    Same(news, 0, "our own changes are not news");

                    louder["CONTOUR_COM", "select"] = 2;
                    var odd = library.Save(rock, louder);
                    Same(odd.File + odd.About + odd.Guitar.Pickup, at("My presets.tsl") + "Loudboth", "a recipe has no contour");
                    Check(odd.Patch.Same(louder), "the .tsl has it all");
                    odd.Guitar = new Guitar { Pickup = "neck" };
                    odd = library.Save(odd, louder);
                    Same(library.Presets[odd.Place].Guitar.Pickup + odd.About, "neckLoud", "another pickup in a .tsl");
                    library.Remove(odd);
                    Check(!File.Exists(at("My presets.tsl")) && library.Presets.Count == 2, "gone with its file");

                    // files from elsewhere
                    string mine = "\uFEFF# mine\n[A]\namp Lead, gain 60\n";
                    File.WriteAllText(at("Band.txt"), mine.Substring(1), new UTF8Encoding(true));
                    library.Refresh();
                    library.Refresh();
                    Check(news == 1 && library.Presets.Count == 3 && library.Presets[0].Name == "A", "a new file, told once");
                    var a = library.Presets[0].Patch.Clone();
                    a["AMP", "gain"] = 61;
                    library.Save(library.Presets[0], a);
                    Same(Encoding.UTF8.GetString(File.ReadAllBytes(at("Band.txt"))), mine.Replace("gain 60", "gain 61, volume 50, bass 50, middle 50, treble 50, presence 50"), "mark, comment and line ends stay");

                    File.WriteAllText(at("Band.txt"), "[A]\namp Lead, gain 6O");
                    library.Refresh();
                    Same(news + " " + library.Presets[0].Patch["AMP", "gain"], "2 61", "a broken file, the last good version stays");
                    Check(library.Problems.Count == 1 && library.Problems[0].StartsWith("Band.txt, line 2: "), "what is wrong and where");
                    Same(library.Save(library.Presets[0], a).File, at("My presets.txt"), "nothing gets lost while it is broken");
                    File.Delete(at("Band.txt"));
                    library.Refresh();
                    Check(news == 3 && library.Problems.Count == 0, "and gone");

                    // pasted from a chat
                    var pasted = library.Paste("Here you go:\n\n```\n[Test]\n# recorded on a Vox\namp Clean, gain 30\n```\nHave fun!");
                    Same(pasted.Count + pasted[0].Name, "1Test 3", "pasted");
                    Check(File.ReadAllText(pasted[0].File).Contains("[Test 3]\r\n# recorded on a Vox\r\namp Clean, gain 30"), "with its comment");
                    Throws(() => library.Paste("[Test]\n\namp Twin"), "line 3");
                    Throws(() => library.Paste("Hello"), "no preset here");
                    Same(library.Paste(Tsl.Write("Two: sets", new[] { a, louder }))[1].File, at("Two sets.tsl"), "the inside of a .tsl");

                    // what was in the amp
                    Check(library.Keep(a, "A CH1") == null, "we have that one");
                    a["AMP", "bass"] = 1;
                    var kept = library.Keep(a, "A CH1");
                    Check(kept.File == at("From the amp.tsl") && kept.About.StartsWith("A CH1, ") && kept.Patch.Same(a), "this one we didn't");
                    Check(library.Keep(a, "B CH2") == null, "once is enough");

                    Library.Export(at("out.tsl"), "Out", Enumerable.Repeat(a, 21));
                    Same(Tsl.Read(File.ReadAllText(at("out.tsl"))).Count + Tsl.NameOf(File.ReadAllText(at("out 2.tsl"))), "20Out 2", "twenty to a file for the phone");
                    Same(library.Import(at("out 2.tsl")).Count, 1, "a file that is already here");
                    Throws(() => library.Import(at("song.mp3")), ".tsl");
                    Check(!Directory.GetFiles(folder).Any(f => f.EndsWith(".new")), "nothing left behind");
                }
                LibraryGroups(folder, at("Songs.txt"));
            }
            finally { Directory.Delete(folder, true); }
        }

        /// <summary>One copy of the program adds, the other has the folder open.</summary>
        static void LibraryGroups(string folder, string songs)
        {
            foreach (var old in Directory.GetFiles(folder)) File.Delete(old);
            string first = "## Songs\r\n\r\n[One]\r\nns 12\r\n", last = "\r\n# for the band\r\n## Styles\r\n\r\n[Two]\r\nns 12\r\n";
            File.WriteAllText(songs, first + "\r\n\r\n" + last);
            using (var window = new Library(folder, false))
            using (var other = new Library(folder, false))
            {
                int news = 0;
                window.Changed += () => news++;
                var added = One("ns 20");
                added.Group = "## songs";     // the way list_presets shows it
                string recipe = Recipe.Write(added);
                Same(other.Add(added).File, songs, "the file that has the group");
                Same(File.ReadAllText(songs), first + "\r\n" + recipe + last, "at the end of its group, one line around");
                window.Refresh();
                Same(news + " " + string.Join(", ", window.Presets.Select(p => p.Name + "/" + p.Group)), "1 One/Songs, Test/Songs, Two/Styles", "the other copy sees it when asked");

                File.AppendAllText(songs, "# by hand\r\n");
                window.Add(added);
                window.Refresh();
                Same(news, 2, "somebody else's change noticed while adding is told later");
                window.Remove(window.Presets.First(p => p.Name == "Test 2"));

                added.Group = "Church";
                other.Add(added);
                added.Group = "";
                other.Add(added);
                added.Group = "CHURCH";
                string mine = File.ReadAllText(other.Add(added).File);
                Check(mine.StartsWith("# ") && mine.Substring(mine.IndexOf("[")) == recipe.Replace("[Test]", "[Test 2]") + "\r\n## Church\r\n\r\n" + recipe
                    + "\r\n" + recipe.Replace("[Test]", "[Test 3]"), "a new group in our own file, and what has none above it");
            }
        }
    }
}
