using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace KatanaLoader
{
    static partial class Tests
    {
        const int Patience = 5000;      // ms, only ever used up when something is broken

        static void AmpSession()
        {
            Hello();
            Presets();
            LoudAndQuiet();
            LostMessages();
            HandsOnTheAmp();
            Channels();
            Saving();
            SavingGoesWrong();
            TheAmpGoesAway();
            DelayTwo();
            OverBluetooth();
            SomethingSlipsThrough();
            ASmallerAmp();
        }

        /// <summary>A pretend amp, a session with it and everything that was said.</summary>
        sealed class Rig : IDisposable
        {
            public readonly DemoLink Demo;
            public readonly Amp Amp;
            public readonly BlockingCollection<bool> Arrived = new BlockingCollection<bool>(), Changed = new BlockingCollection<bool>();
            public readonly BlockingCollection<string> Lost = new BlockingCollection<string>();
            readonly List<Data> written = new List<Data>();
            int longest, renamed, stored;

            public Rig(bool slow = false, bool open = true)
            {
                Demo = new DemoLink(slow) { Lag = 0 };
                Demo.Heard += m => {
                    longest = Math.Max(longest, m.Length);
                    var d = SysEx.Read(m);
                    if (d != null) lock (written) written.Add(d);
                    // a question has 11, an address and the number of bytes
                    if (m.Length == 17 && m[6] == 0x11 && m[7] == 0x20 && SysEx.At(m[7], m[8], m[9], m[10]) >= SysEx.StoredPatch(0))
                        Interlocked.Add(ref stored, SysEx.At(m[11], m[12], m[13], m[14]));
                };
                Amp = new Amp(Demo);
                Amp.Pace.Settle = 5;
                Amp.Pace.Gap = Amp.Pace.GapPerByte = 0;
                Amp.Arrived += Arrived.Add;
                Amp.SoundChanged += Changed.Add;
                Amp.SlotsChanged += () => Interlocked.Increment(ref renamed);
                Amp.Lost += Lost.Add;
                if (open) Open();
            }

            public void Open() { Await(Amp.Open()); }

            public int Longest { get { return longest; } }
            public int Renamed { get { return renamed; } }
            /// <summary>How many bytes of the stored channels it asked for.</summary>
            public int Stored { get { return stored; } }

            /// <summary>What was written into the sound since the last time somebody looked.</summary>
            public List<Data> Written()
            {
                lock (written)
                {
                    var all = written.Where(d => d.Address >= SysEx.Patch && d.Address < SysEx.StoredPatch(0)).ToList();
                    written.Clear();
                    return all;
                }
            }

            /// <summary>Plays it and waits until the amp has what can be heard.</summary>
            public bool Play(Patch p)
            {
                bool old;
                while (Arrived.TryTake(out old)) { }
                Amp.Play(p);
                return Next(Arrived, "the sound to arrive");
            }

            /// <summary>Waits until the rest has followed too.</summary>
            public void Follow(Patch p)
            {
                Until(() => Demo.Playing.Same(p), "every byte of " + p.Name + " is in the amp");
            }

            public void Dispose() { Amp.Dispose(); }
        }

        static T Next<T>(BlockingCollection<T> news, string what)
        {
            T item;
            if (!news.TryTake(out item, Patience)) throw new TimeoutException("waited in vain for " + what);
            return item;
        }

        static void Until(Func<bool> done, string what)
        {
            Check(SpinWait.SpinUntil(done, Patience), what);
        }

        static void Await(Task task)
        {
            try { if (!task.Wait(Patience)) throw new TimeoutException("a task never ended"); }
            catch (AggregateException e) { throw e.InnerException; }
        }

        /// <summary>For losing the first few messages, or the first few of a kind.</summary>
        static Func<byte[], bool> First(int count, Func<byte[], bool> kind = null)
        {
            return m => (kind == null || kind(m)) && count-- > 0;
        }

        static Patch Make(string name, params object[] settings)
        {
            var p = Patch.Blank();
            p.Name = name;
            for (int i = 0; i < settings.Length; i += 3) p[(string)settings[i], (string)settings[i + 1]] = (int)settings[i + 2];
            return p;
        }

        static int Where(string block, string field)
        {
            var b = Layout.Find(block);
            return SysEx.Patch + b.Address + b.Find(field).Offset;
        }

        // ---- the tests ----

        static void Hello()
        {
            DemoLink demo;
            using (var rig = new Rig())
            {
                demo = rig.Demo;
                Same(rig.Amp.Model, "KATANA-50 Gen 3", "the model");
                Same(rig.Amp.Slow, false, "a cable is quick");
                Same(string.Join(", ", rig.Amp.Slots.Select(s => s.Index + " " + s.Bank + s.Channel + " " + s.Name)),
                    "1 A1 CLEAN, 2 A2 CRUNCH, 5 B1 LEAD, 6 B2 HI-GAIN", "the channels");
                Same(rig.Amp.CurrentSlot, 1, "the channel at the start");
                Check(rig.Amp.Sound.Same(demo.Playing), "the sound at the start is known to the last byte");
                Check(demo.Editor, "the amp was asked to tell about its knobs");
                Same(rig.Written().Count, 0, "looking around changes nothing");
            }
            Until(() => !demo.Editor, "the amp is left as it was");

            using (var rig = new Rig(false, false))
            {
                rig.Amp.Pace.Answer = 30;
                rig.Demo.LoseAnswer = m => true;
                Throws(rig.Open, "does not answer");
            }
            using (var amp = new Amp(new OtherAmp())) Throws(() => Await(amp.Open()), "not a KATANA Gen 3");
        }

        /// <summary>A KATANA MkII says hello the same way, but that is all they have in common.</summary>
        sealed class OtherAmp : ILink
        {
            public string Name { get { return "MkII"; } }
            public bool Slow { get { return false; } }
            public event Action<byte[]> Received;
            public event Action<string> Lost { add { } remove { } }
            public void Send(byte[] m) { Received(new byte[] { 0xF0, 0x7E, 0x10, 0x06, 0x02, 0x41, 0x33, 0x03, 0, 0, 0, 0, 0, 0, 0xF7 }); }
            public void Dispose() { }
        }

        static void Presets()
        {
            using (var rig = new Rig())
            {
                Patch rock = rig.Demo.Kept(5), metal = rig.Demo.Kept(6);
                Check(rig.Play(rock), "the amp confirmed the first preset");
                rig.Follow(rock);
                Check(rig.Amp.Sound.Same(rock), "we know what plays");
                Check(rig.Demo.Kept(1).Name == "CLEAN", "playing keeps nothing in the amp");

                rig.Written();
                rig.Play(metal);
                rig.Follow(metal);
                int bytes = rig.Written().Sum(d => d.Bytes.Length + 13);
                Check(bytes < 200, "the next preset sends only what differs, not " + bytes + " bytes");

                rig.Play(metal);
                Same(rig.Written().Count, 0, "messages for the preset that already plays");

                // a knob in the window, dragged as fast as it goes
                for (int gain = 0; gain <= 100; gain++)
                {
                    metal["AMP", "gain"] = gain;
                    rig.Amp.Play(metal);
                }
                rig.Follow(metal);
                Check(rig.Written().All(d => d.Address == Where("AMP", "gain") && d.Bytes.Length == 1), "a knob sends one byte at a time");

                // every byte different, unused colours and pedals included
                var odd = new Patch();
                foreach (var b in Layout.Blocks.Where(b => b.Fields.Length > 0 && !b.Name.Contains("KNOB") && b.Name != "SOLO_DELAY"))
                    foreach (var f in b.Fields) f.Write(odd.Bytes, b.Start, f.Default == f.Max ? f.Min : f.Default + 1);
                odd.Name = "ODD";
                Check(rig.Play(odd), "the amp confirmed a preset that changes everything");
                rig.Follow(odd);

                // The amp turns this letter into a space, however often we send it.
                var tilde = odd.Clone();
                tilde.Bytes[3] = 126;
                Check(rig.Play(tilde), "one stubborn setting does not hold up the rest");
                Check(rig.Play(tilde), "and is not a problem the second time either");
            }
        }

        static void LoudAndQuiet()
        {
            Patch quiet = Make("QUIET", "AMP", "volume", 15, "AMP", "gain", 90, "SW", "booster", 1, "BOOSTER(2)", "effect level", 100, "BOOSTER(2)", "drive", 110),
                loud = Make("LOUD", "AMP", "volume", 90, "BOOSTER(2)", "effect level", 10),
                loudToo = Make("LOUD TOO", "AMP", "volume", 90, "SW", "booster", 1, "COLOR", "booster", 0, "BOOSTER(1)", "effect level", 20);
            using (var rig = new Rig())
                foreach (var next in new[] { quiet, loud, quiet, loudToo, loud, loudToo, quiet })
                {
                    var now = rig.Demo.Playing;
                    int most = Math.Max(Loudness(now), Loudness(next));
                    string way = now.Name + " to " + next.Name;
                    rig.Written();
                    rig.Play(next);
                    rig.Follow(next);
                    foreach (var d in rig.Written())
                    {
                        var block = Layout.Blocks[(d.Address - SysEx.Patch) / Layout.BlockStep];
                        d.Bytes.CopyTo(now.Bytes, block.Start + (d.Address - SysEx.Patch) % Layout.BlockStep);
                        Check(Loudness(now) <= most, "it got loud on the way from " + way + ", after " + block.Name);
                    }
                    Same(Loudness(now), Loudness(next), "loudness at the end, " + way);
                }
        }

        static int Loudness(Patch p)
        {
            string booster = "BOOSTER(" + p.Slot("booster") + ")";
            return p["AMP", "volume"] + (p["SW", "booster"] == 0 ? 0 : p[booster, "effect level"] + p[booster, "drive"]);
        }

        static void LostMessages()
        {
            using (var rig = new Rig())
            {
                rig.Amp.Pace.Answer = 150;
                rig.Demo.LoseMessage = First(3);
                Check(rig.Play(rig.Demo.Kept(5)), "three lost messages get sent again");
                rig.Follow(rig.Demo.Kept(5));
                rig.Demo.LoseAnswer = First(2);
                Check(rig.Play(rig.Demo.Kept(6)), "a lost answer gets asked for again");
                rig.Follow(rig.Demo.Kept(6));
            }
        }

        static void HandsOnTheAmp()
        {
            using (var rig = new Rig())
            {
                var lead = rig.Demo.Kept(5);
                rig.Play(lead);
                rig.Follow(lead);
                rig.Written();
                rig.Demo.TurnKnob("AMP", "gain", 33);
                rig.Demo.TurnKnob("DELAY(1)", "time", 750);
                Same(Next(rig.Changed, "a knob"), false, "turning a knob is not a new channel");
                Until(() => rig.Amp.Sound["DELAY(1)", "time"] == 750, "the second knob");
                Same(rig.Amp.Sound["AMP", "gain"], 33, "gain as set on the amp");

                // the next thing we send must not turn it back
                var next = rig.Amp.Sound;
                next["AMP", "bass"] = 71;
                Check(rig.Play(next), "a knob in the window after one on the amp");
                Same(rig.Demo.Playing["AMP", "gain"], 33, "gain after that");
                Same(rig.Written().Sum(d => d.Bytes.Length), 1, "bytes sent for one knob");
            }
        }

        static void Channels()
        {
            using (var rig = new Rig())
            {
                rig.Amp.Play(rig.Demo.Kept(6));
                rig.Demo.PressChannel(2);
                while (!Next(rig.Changed, "the channel button")) { }
                Same(rig.Amp.CurrentSlot, 2, "the channel pressed on the amp");
                // a bit of what we sent may have come in after the button, and then that is what plays
                Until(() => rig.Amp.Sound.Same(rig.Demo.Playing), "its sound");

                // the same button again throws away what we played
                rig.Play(rig.Demo.Kept(6));
                bool old;
                while (rig.Changed.TryTake(out old)) { }
                rig.Amp.Pace.Echo = 0;
                rig.Demo.PressChannel(2);
                while (!Next(rig.Changed, "the same channel again")) { }
                Same(rig.Amp.Sound.Name, "CRUNCH", "the sound after pressing it again");

                rig.Amp.Select(5);
                while (!Next(rig.Changed, "a channel from the window")) { }
                Until(() => rig.Amp.CurrentSlot + " " + rig.Amp.Sound.Name + " " + rig.Demo.Slot == "5 LEAD 5", "the channel picked in the window");

                // the last wish counts
                rig.Amp.Select(1);
                rig.Amp.Play(rig.Demo.Kept(6));
                Next(rig.Arrived, "the preset after the channel");
                rig.Follow(rig.Demo.Kept(6));
                Same(rig.Demo.Slot, 1, "the channel below it");

                rig.Demo.TurnKnob("AMP", "treble", 12);
                rig.Demo.HoldChannel(5);
                Until(() => rig.Amp.Slots[2].Name == "HI-GAIN" && rig.Amp.CurrentSlot == 5, "saving by hand on the amp shows");
                Until(() => rig.Amp.Sound.Same(rig.Demo.Kept(5)), "and it is what plays");
            }
        }

        static void Saving()
        {
            using (var rig = new Rig())
            {
                Patch mine = Make("MINE", "AMP", "type", 5, "AMP", "gain", 77, "FX(5)", "type", 9, "BOOSTER(3)", "drive", 99), next = Make("NEXT");
                mine.Bytes[Layout.Find("ASSIGN_FS").Start] = 1;     // nobody can hear that one, but it belongs to the sound
                var before = Enumerable.Range(0, 10).Select(rig.Demo.Kept).ToList();
                var progress = new List<double>();

                rig.Amp.Play(mine);
                var saving = rig.Amp.Store(5, progress.Add);
                rig.Amp.Play(next);         // has to wait until it is saved
                Await(saving);
                Check(rig.Demo.Kept(5).Same(mine), "the channel keeps exactly what played");
                Check(saving.Result.Same(before[5]), "we get back what was there");
                Check(Enumerable.Range(0, 10).All(n => n == 5 || rig.Demo.Kept(n).Same(before[n])), "the other channels stay as they are");
                Same(rig.Amp.CurrentSlot + " " + rig.Amp.Slots[2].Name, "5 MINE", "the channel and its new name");
                Check(rig.Renamed > 0, "the window hears about the new name");
                Check(progress.Count > 1 && progress.Last() == 1 && progress.SequenceEqual(progress.OrderBy(x => x)), "progress goes up to the end");
                rig.Follow(next);
                Check(rig.Demo.Kept(5).Same(mine), "what we played in the meantime stays out of the channel");

                // changed our mind
                rig.Amp.Play(saving.Result);
                saving = rig.Amp.Store(5, null);
                Await(saving);
                Check(rig.Demo.Kept(5).Same(before[5]) && saving.Result.Same(mine), "and back again");
            }
        }

        static void SavingGoesWrong()
        {
            using (var rig = new Rig())
            {
                rig.Amp.Pace.Saving = 40;
                Patch mine = Make("MINE", "AMP", "gain", 88), old = rig.Demo.Kept(6);
                foreach (int n in new[] { 0, 3, 9 })
                {
                    int slot = n;
                    Throws(() => Await(rig.Amp.Store(slot, null)), "no such channel");
                }

                // somebody presses a button on the amp before we are done
                bool pressed = false;
                rig.Amp.Play(mine);
                Throws(() => Await(rig.Amp.Store(6, part => { if (!pressed) rig.Demo.PressChannel(2); pressed = true; })),
                    "Somebody switched channels on the amp. Nothing was overwritten.");
                Check(rig.Demo.Kept(6).Same(old), "the channel after an interrupted save");

                Next(rig.Changed, "the other channel");
                rig.Play(mine);
                Await(rig.Amp.Store(6, null));
                Func<byte[], bool> save = m => { var d = SysEx.Read(m); return d != null && d.Address == SysEx.StoreSlot; };
                rig.Demo.LoseMessage = First(1, save);
                Await(rig.Amp.Store(6, null));      // goes out a second time

                mine["AMP", "gain"] = 12;
                rig.Play(mine);
                old = rig.Demo.Kept(6);
                rig.Demo.LoseMessage = save;
                Throws(() => Await(rig.Amp.Store(6, null)), "did not save this sound. Nothing was overwritten.");
                Check(rig.Demo.Kept(6).Same(old), "the channel when the amp doesn't listen");
                rig.Demo.LoseMessage = null;

                // Pressed at the very last moment. Too late to stop, but at least the old sound isn't lost.
                pressed = false;
                rig.Demo.Heard += m => { if (!pressed && save(m)) { pressed = true; rig.Demo.PressChannel(1); } };
                var late = rig.Amp.Store(6, null);
                Throws(() => Await(late), "The channel was overwritten.");
                Check(late.Exception.InnerException is AmpException && old.Same(((AmpException)late.Exception.InnerException).Overwritten), "the old sound comes with the bad news");
            }
        }

        static void TheAmpGoesAway()
        {
            using (var rig = new Rig())
            {
                var old = rig.Demo.Kept(5);
                rig.Amp.Play(Make("MINE"));
                var saving = rig.Amp.Store(5, part => rig.Demo.Cut());
                var waiting = rig.Amp.Store(6, null);
                Throws(() => Await(saving), "Nothing was overwritten");
                Throws(() => Await(waiting), "Nothing was overwritten");
                Next(rig.Lost, "the bad news");
                Check(rig.Demo.Kept(5).Same(old), "the channel after the cable came out");
                rig.Amp.Play(old);
                rig.Amp.Select(1);
                Throws(() => Await(rig.Amp.Store(5, null)), "connection");
                Same(rig.Lost.Count, 0, "more bad news");
            }
            using (var rig = new Rig())
            {
                rig.Amp.Pace.Answer = rig.Amp.Pace.Quiet = 40;
                rig.Demo.LoseAnswer = m => true;
                Same(rig.Play(rig.Demo.Kept(5)), false, "nobody confirmed that");
                Same(Next(rig.Lost, "the silence"), "the amp stopped answering", "why it is gone");
            }
        }

        /// <summary>The amp has something else than we think, and no message ever said so.</summary>
        static void SomethingSlipsThrough()
        {
            foreach (bool slow in new[] { false, true })
                using (var rig = new Rig(slow))
                {
                    var lead = rig.Demo.Kept(5);
                    rig.Play(lead);
                    rig.Follow(lead);
                    rig.Demo.LoseAnswer = m => true;
                    rig.Demo.TurnKnob("AMP", "gain", 7);
                    Until(() => rig.Demo.Playing["AMP", "gain"] == 7, "a knob on the amp");
                    rig.Demo.LoseAnswer = null;
                    var next = rig.Amp.Sound;
                    next["AMP", "bass"] = 20;
                    rig.Play(next);
                    Until(() => rig.Amp.Sound.Same(rig.Demo.Playing), "one more look finds it");
                }

            // a sound that is not quite what we think, right when it gets saved
            using (var rig = new Rig())
            {
                var mine = Make("MINE", "AMP", "gain", 66);
                rig.Play(mine);
                rig.Follow(mine);
                bool spoiled = false;
                rig.Demo.Heard += m => {
                    var d = SysEx.Read(m);
                    if (spoiled || d == null || d.Address != SysEx.StoreSlot) return;
                    spoiled = true;
                    rig.Demo.LoseAnswer = x => { rig.Demo.LoseAnswer = null; return true; };
                    rig.Demo.TurnKnob("AMP", "gain", 5);
                };
                Await(rig.Amp.Store(2, null));
                Check(spoiled && rig.Demo.Kept(2)["AMP", "gain"] == 66, "what got saved is looked at, and saved once more when it is wrong");
            }
        }

        /// <summary>Another model or an older firmware may not have all the parts of a sound.</summary>
        static void ASmallerAmp()
        {
            foreach (bool slow in new[] { false, true })
                foreach (string kind in new[] { "SENDRETURN", "ASSIGN_GAFC" })
                    using (var rig = new Rig(slow, false))
                    {
                        rig.Demo.Without.UnionWith(Layout.Blocks.Select(b => b.Name).Where(name => name.StartsWith(kind)));
                        rig.Amp.Pace.Answer = 400;
                        rig.Open();
                        var lead = rig.Demo.Kept(5);
                        Check(rig.Play(lead), "a preset for an amp without " + kind);
                        rig.Follow(lead);
                        var old = rig.Demo.Kept(2);
                        var saving = rig.Amp.Store(2, null);
                        Await(saving);
                        Check(rig.Demo.Kept(2).Same(lead) && saving.Result.Same(old), "and saving it");
                    }

            // it won't say what it is, and has only half of the channels
            using (var rig = new Rig(false, false))
            {
                rig.Amp.Pace.Answer = 400;
                rig.Demo.LoseAnswer = m => {
                    var d = SysEx.Read(m);
                    return d == null || new[] { 3, 4, 7, 8 }.Any(n => d.Address >= SysEx.StoredPatch(n) && d.Address < SysEx.StoredPatch(n + 1));
                };
                rig.Open();
                Same(string.Join(" ", rig.Amp.Slots.Select(s => s.Index + s.Name)), "1CLEAN 2CRUNCH 5LEAD 6HI-GAIN", "only the channels that are there");
            }
        }

        static void DelayTwo()
        {
            var patches = new List<Patch>();
            foreach (int reverb in new[] { 0, 2 })
                foreach (int layer in new[] { 0, 1, 2 })
                    patches.Add(Make("LAYER " + layer, "COLOR", "reverb", reverb, "REVERB(" + (reverb + 1) + ")", "layer mode", layer,
                        "SW", "delay2", layer == 2 ? 0 : 1, "SW", "reverb", 1, "DELAY(" + (reverb + 4) + ")", "feedback", 40 + layer));
            using (var rig = new Rig())
            {
                foreach (int i in new[] { 0, 1, 2, 0, 5, 1, 3, 2, 4, 0, 4, 5, 3 })
                {
                    Check(rig.Play(patches[i]), "delay 2 and the reverb agree");
                    rig.Follow(patches[i]);
                }
                // a preset that says both yes and no
                var torn = Make("TORN", "REVERB(1)", "layer mode", 1);
                Check(rig.Play(torn), "a contradiction doesn't go on for ever");
                Same(rig.Demo.Playing["SW", "delay2"] + " " + rig.Demo.Playing["REVERB(1)", "layer mode"], "0 2", "the switch wins");
            }
        }

        static void OverBluetooth()
        {
            using (var rig = new Rig(true))
            {
                Check(rig.Amp.Slow, "Bluetooth is slow");
                Same(rig.Amp.Sound.Name + " " + rig.Amp.Sound["AMP", "volume"] + " " + rig.Amp.Slots.Count, "CLEAN 62 4", "what we know at the start");

                // We have not read the unused colours yet. A knob must not fill them with guesses.
                var turned = rig.Amp.Sound;
                turned["AMP", "gain"] = 40;
                Check(rig.Play(turned), "a knob over Bluetooth");
                Same(rig.Written().Sum(d => d.Bytes.Length), 1, "bytes sent for a knob over Bluetooth");

                // The adapter hangs when it has to pass on whole channels, so nobody asks for them without a reason
                Thread.Sleep(1500);
                Same(rig.Stored, 4 * 16, "bytes read from the channels, just their names");

                var lead = rig.Demo.Kept(5);
                Check(rig.Play(lead), "a preset over Bluetooth");
                rig.Follow(lead);
                var saving = rig.Amp.Store(2, null);
                Await(saving);
                Check(rig.Demo.Kept(2).Same(lead) && saving.Result.Name == "CRUNCH", "saving over Bluetooth");
                Check(rig.Longest <= 128 + 13, "short messages only, not " + rig.Longest + " bytes");
            }
        }
    }
}
