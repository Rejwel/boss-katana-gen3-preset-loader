using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace KatanaLoader
{
    /// <summary>A channel of the amp.</summary>
    sealed class Slot
    {
        public int Index;       // as the amp counts: 1, 2, 5 and 6 on a KATANA-50
        public string Bank;     // "A" or "B"
        public int Channel;     // the number on the button
        public string Name;
    }

    /// <summary>The amp did not do what we asked. The message is meant for the person in front of it.</summary>
    sealed class AmpException : Exception
    {
        public AmpException(string message) : base(message) { }
        /// <summary>What the channel held before, if it is gone although the saving failed.</summary>
        public Patch Overwritten;
    }

    /// <summary>All the waiting there is, in milliseconds, so it can be tuned in one place.</summary>
    sealed class Pace
    {
        public int Settle = 150;        // nothing sent for this long: time to check what arrived
        public int Answer = 600;        // no answer for this long: ask again
        public int Tries = 3;
        public int Quiet = 5000;        // not a word for this long: is the amp still there?
        public int Switching = 150;     // the amp reports a new channel twice, this far apart at most
        public int Echo = 600;          // the same channel reported again this soon doesn't mean somebody pressed it again
        public int Saving = 1500;       // no word about a save for this long: ask for it again
        public double Gap, GapPerByte;  // how long to keep quiet after a message
        public int Piece = 256;         // the most bytes in one message
        public int Questions = 12;      // how many answers we wait for at the same time

        /// <summary>Bluetooth adapters choke when messages come too close together. Tone Studio leaves the same gaps.</summary>
        public static Pace Bluetooth()
        {
            return new Pace { Answer = 2000, Gap = 20, GapPerByte = 0.32, Piece = 128, Questions = 4 };
        }
    }

    /// <summary>
    /// Talks to the amp. One thread does all of it: it knows what the amp has and what should play, and sends whatever
    /// differs, starting with what you can hear. Picking a preset, dragging a knob and making up for a lost message are
    /// the same job that way, and a newer wish simply takes the place of the old one.
    /// All events come on that thread.
    /// </summary>
    sealed class Amp : IDisposable
    {
        const int Enough = 3;       // after sending something this many times we believe that the amp doesn't want it
        const int Bridge = 12;      // a message costs 13 bytes on top, so a few unchanged ones in between are cheaper than a second message
        const int NotOurs = 256;    // in "refused": never write this one

        static readonly Dictionary<int, string> Models = new Dictionary<int, string> {
            { 5, "KATANA-50" }, { 6, "KATANA-100" }, { 7, "KATANA-100/212" }, { 8, "KATANA-Head" }, { 9, "KATANA-Artist" },
            { 10, "KATANA-50 EX" }, { 11, "KATANA-Artist Head" } };

        readonly ILink link;
        readonly Thread worker;
        readonly TaskCompletionSource<bool> opened = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly Pace Pace;

        /// <summary>True: the amp went to another channel. False: somebody turned a knob on it.</summary>
        public event Action<bool> SoundChanged;
        public event Action SlotsChanged;
        /// <summary>Everything you can hear is in the amp. True: the amp confirmed it when asked.</summary>
        public event Action<bool> Arrived;
        public event Action<string> Lost;

        // ---- shared with other threads, only under the lock ----

        readonly object gate = new object();
        readonly Queue<byte[]> inbox = new Queue<byte[]>();
        readonly List<Wish> wishes = new List<Wish>();
        readonly Patch sound = new Patch();     // what should play
        IList<Slot> slots = new Slot[0];
        string model = "", broken;
        int current = -1, calls;
        bool closing, over;

        /// <summary>What somebody wants from the amp, in this order. Any part can be missing.</summary>
        sealed class Wish
        {
            public int Slot = -1;
            public Patch Patch;
            public Saving Save;
        }

        sealed class Saving
        {
            public int Slot;
            public Action<double> Progress;
            public readonly TaskCompletionSource<Patch> Done = new TaskCompletionSource<Patch>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public Amp(ILink link)
        {
            this.link = link;
            Pace = link.Slow ? Pace.Bluetooth() : new Pace();
            memory = Enumerable.Range(0, 11).Select(_ => Enumerable.Repeat(-1, Layout.Size).ToArray()).ToArray();
            there = memory[0];
            for (int i = 0; i < Layout.Size; i++) refused[i] = Layout.Blocks[Home[i]].Name.StartsWith("PATCH_KNOB") ? NotOurs : -1;
            link.Received += m => { lock (gate) { inbox.Enqueue(m); Monitor.PulseAll(gate); } };
            link.Lost += why => { lock (gate) { broken = why; Monitor.PulseAll(gate); } };
            worker = new Thread(Work) { IsBackground = true, Name = "amp" };
        }

        public string Model { get { lock (gate) return model; } }
        public bool Slow { get { return link.Slow; } }
        public IList<Slot> Slots { get { lock (gate) return slots; } }
        /// <summary>0 is the panel.</summary>
        public int CurrentSlot { get { lock (gate) return current; } }

        /// <summary>A copy of what plays now, as far as we know.</summary>
        public Patch Sound
        {
            get
            {
                lock (gate)
                {
                    var newest = wishes.LastOrDefault(w => w.Patch != null);
                    return (newest == null ? sound : newest.Patch).Clone();
                }
            }
        }

        /// <summary>Says hello and learns what the amp is, what its channels are called and what it plays.</summary>
        public Task Open()
        {
            worker.Start();
            return opened.Task;
        }

        /// <summary>Plays a sound. The amp keeps nothing, and only what differs is sent, so this is also the way to turn a knob.</summary>
        public void Play(Patch patch)
        {
            lock (gate) { NewestWish().Patch = patch.Clone(); Wake(); }
        }

        /// <summary>Like pressing a channel button on the amp.</summary>
        public void Select(int slot)
        {
            lock (gate)
            {
                var wish = NewestWish();
                wish.Slot = slot;
                wish.Patch = null;
                Wake();
            }
        }

        /// <summary>Keeps the sound that plays now in a channel and returns what was there before. What you play in the meantime waits.</summary>
        public Task<Patch> Store(int slot, Action<double> progress)
        {
            var save = new Saving { Slot = slot, Progress = progress };
            lock (gate)
            {
                if (over) save.Done.SetException(new AmpException(Broken + " " + Safe));
                else if (slots.All(s => s.Index != slot)) save.Done.SetException(new AmpException(Text.Say("The amp has no such channel.", "Piec nie ma takiego kana\u0142u.")));
                else { NewestWish().Save = save; Wake(); }
            }
            return save.Done.Task;
        }

        // A wish that ends with saving is complete, whatever comes later has to wait for it.
        Wish NewestWish()
        {
            var newest = wishes.LastOrDefault();
            if (newest == null || newest.Save != null) wishes.Add(newest = new Wish());
            return newest;
        }

        void Wake()
        {
            calls++;
            Monitor.PulseAll(gate);
        }

        public void Dispose()
        {
            lock (gate) { closing = true; Wake(); }
            if (worker.IsAlive && worker != Thread.CurrentThread) worker.Join(1000);
            link.Dispose();
        }

        // ---- from here on it all happens on the worker's thread ----

        readonly int[][] memory;                                // what the amp has: [0] plays now, [1 + n] is kept in slot n. -1: never looked
        readonly int[] there;                                   // the same as memory[0]
        readonly bool[] proven = new bool[Layout.Size];         // the amp said so itself, and we did not write it since
        readonly long[] confirmed = new long[Layout.Size];      // when it last said so, counted in messages
        readonly bool[] madeUp = new bool[Layout.Size];         // never read, "sound" just has something harmless there
        readonly int[] refused = new int[Layout.Size];          // a value the amp doesn't take
        readonly int[] failures = new int[Layout.Size];         // how often it had something else there than we sent
        readonly bool[] absent = new bool[Layout.Size];         // this amp doesn't have it at all
        readonly int[] silences = new int[Layout.Blocks.Length];    // how many questions about a block it passed over
        readonly long[] written = new long[Layout.Size];        // when we last wrote it, counted in messages
        readonly List<Question> questions = new List<Question>();
        Wish wish;
        long sent;                                              // messages so far
        long lastSent, lastHeard, lastAnswer, lastReport = -10000, clear, alarm;
        int id = -1, rounds, missed, seen, going = -1, reports, saved = -1, curiosity = 3;
        bool stranger, fresh, partial, owed, turned, saving, looked;

        static readonly Stopwatch Clock = Stopwatch.StartNew();
        static long Now { get { return Clock.ElapsedMilliseconds; } }

        sealed class Gone : Exception
        {
            public Gone(string message) : base(message) { }
        }

        void Work()
        {
            bool open = false;
            Exception end = null;
            try
            {
                Greet();
                open = opened.TrySetResult(true);
                while (true)
                {
                    alarm = 0;
                    Step();
                    Rest(alarm);
                }
            }
            catch (Exception e) { end = e; }

            bool closed;
            var left = new List<Wish> { wish ?? new Wish() };
            lock (gate)
            {
                closed = closing;
                over = true;
                left.AddRange(wishes);
                wishes.Clear();
            }
            Log.Write("amp: " + (end is Gone || end is AmpException ? end.Message : end.ToString()));
            opened.TrySetException(end as AmpException ?? new AmpException(Broken));
            foreach (var save in left.Select(w => w.Save).Where(s => s != null)) save.Done.TrySetException(new AmpException(Broken + " " + Safe));
            if (closed)
            {
                try { link.Send(SysEx.Set(SysEx.EditorMode, 0)); }
                catch (Exception e) { Log.Write("no goodbye: " + e.Message); }
            }
            else if (open && Lost != null) Lost(end.Message);
        }

        /// <summary>Does the most urgent thing, or sets the alarm for when there will be one.</summary>
        void Step()
        {
            lock (gate)
            {
                wish = wishes.FirstOrDefault();
                wishes.Remove(wish);
            }
            if (wish != null)
            {
                if (wish.Slot >= 0) Switch(wish.Slot);
                if (wish.Patch != null) Take(wish.Patch);
                if (wish.Save != null) Save(wish.Save);
                wish = null;
                return;
            }
            if (TooEarly(clear)) return;
            if (missed > 0 && !owed) { Knock(); return; }
            if (fresh) { Reload(Called); return; }

            if (!Delivered(Audible(), Pace.Questions, Interrupted)) return;
            if (owed)
            {
                owed = false;
                rounds = 0;
                Raise(Arrived, Doubts(Audible()).Count == 0);
                return;
            }

            // Now the rest of the patch, and then everything else we don't know yet. Bluetooth gets one question at a time.
            int atOnce = link.Slow ? 1 : Pace.Questions;
            if (!Delivered(All, atOnce, Interrupted)) return;
            if (!looked)
            {
                if (!TooEarly(Math.Max(lastHeard, lastSent) + 4 * Pace.Settle)) LookAgain(atOnce);
                return;
            }
            if (curiosity > 0 && Wonder(atOnce)) return;
            if (TooEarly(Math.Max(lastHeard, lastSent) + Pace.Quiet)) return;
            Knock();
        }

        bool TooEarly(long time)
        {
            if (Now >= time) return false;
            alarm = time;
            return true;
        }

        /// <summary>Sleeps until the given time, or until something comes in or somebody wants something.</summary>
        void Rest(long until)
        {
            lock (gate)
            {
                long left = until - Now;
                if (left > 0 && inbox.Count == 0 && broken == null && calls == seen) Monitor.Wait(gate, (int)left);
                seen = calls;
            }
            Listen();
        }

        // Has anybody asked for something new?
        bool Called() { lock (gate) return wishes.Count > 0; }
        bool Interrupted() { return fresh || Called(); }
        static bool Never() { return false; }

        // ---- hello ----

        void Greet()
        {
            // The first message sometimes gets lost, so say it again.
            for (int i = 0; i < Pace.Tries && id < 0 && !stranger; i++)
            {
                Send(SysEx.WhoAreYou);
                long limit = Now + Pace.Answer;
                while (id < 0 && !stranger && Now < limit) Rest(limit);
            }
            if (stranger) throw new AmpException(Text.Say("This is not a KATANA Gen 3.", "To nie jest KATANA Gen 3."));
            if (id < 0 && AskFor(SysEx.CurrentSlot, 2, 1) == null) throw NoAnswer();

            string name;
            if (!Models.TryGetValue(id, out name)) name = "KATANA";
            lock (gate) model = name + " Gen 3";
            // Only the Artist has a delay in its solo. The others ignore whatever we write there.
            if (!name.Contains("Artist"))
                for (int i = 0; i < Layout.Size; i++)
                    if (Layout.Blocks[Home[i]].Name == "SOLO_DELAY") refused[i] = NotOurs;

            var level = AskFor(SysEx.EditorLevel, 1, Pace.Tries);
            if (level == null || level[0] != 1) Log.Write("amp: editor level " + (level == null ? "unknown" : level[0].ToString()));
            for (int i = 0; i < Pace.Tries; i++)
            {
                Send(SysEx.Set(SysEx.EditorMode, 1));
                var mode = AskFor(SysEx.EditorMode, 1, 1);
                if (mode == null || mode[0] == 1) break;
            }

            if (AskFor(SysEx.CurrentSlot, 2, Pace.Tries) == null) throw NoAnswer();
            int channels = id == 5 ? 2 : 4;
            var numbers = Enumerable.Range(1, channels).Concat(Enumerable.Range(5, channels)).ToList();
            var names = numbers.Select(n => Whole("COM", n + 1)).ToList();
            Read(() => Unknown(names), Never, Pace.Questions);
            // One that keeps quiet about its name isn't there, unless they all do.
            var known = numbers.Where(n => memory[n + 1][Layout.Find("COM").Start] >= 0).ToList();
            NameSlots(known.Count > 0 ? known : numbers);
            ReadSound(Never);
            if (Setting("AMP", "volume") < 0) throw NoAnswer();
            Adopt();
            fresh = false;
            Log.Write(string.Format("amp: {0}, model {1}, {2}, channel {3}", Model, id, link.Name, current));
        }

        static AmpException NoAnswer()
        {
            return new AmpException(Text.Say("The amp does not answer. Is it on, and is no other program talking to it?",
                "Piec nie odpowiada. Jest w\u0142\u0105czony? Nie gada z nim inny program?"));
        }

        static string Broken { get { return Text.Say("The connection to the amp broke.", "Po\u0142\u0105czenie z piecem si\u0119 zerwa\u0142o."); } }
        static string Safe { get { return Text.Say("Nothing was overwritten.", "Nic nie zosta\u0142o nadpisane."); } }

        void NameSlots(IEnumerable<int> numbers)
        {
            var com = Layout.Find("COM");
            var list = numbers.Select(n => new Slot {
                Index = n, Bank = n < 5 ? "A" : "B", Channel = n < 5 ? n : n - 4,
                Name = Encoding.ASCII.GetString(memory[n + 1].Skip(com.Start).Take(com.Size).Select(b => (byte)Math.Max(b, 32)).ToArray()).TrimEnd() });
            lock (gate) slots = list.ToList().AsReadOnly();
        }

        // ---- parts of a patch ----

        /// <summary>A stretch of a patch inside one block, by position in Patch.Bytes.</summary>
        sealed class Part
        {
            public int Area;        // which patch, as in "memory"
            public int From, End;
            public bool Vital;      // worth checking at once, even over Bluetooth
        }

        static readonly int[] Home = new int[Layout.Size];                                      // the block a byte belongs to
        static readonly int[] First = new int[Layout.Size], Last = new int[Layout.Size];        // where its setting begins and ends
        static readonly List<Part> All = Layout.Blocks.Select(b => new Part { From = b.Start, End = b.Start + b.Size, Vital = true }).ToList();

        static Amp()
        {
            for (int n = 0; n < Layout.Blocks.Length; n++)
            {
                // A setting never goes in halves. Where we don't know the settings, neither does the block.
                var block = Layout.Blocks[n];
                Action<int, int> join = (from, size) => {
                    for (int i = from; i < from + size; i++) { Home[i] = n; First[i] = from; Last[i] = from + size - 1; }
                };
                join(block.Start, block.Size);
                foreach (var f in block.Fields) join(block.Start + f.Offset, f.Size);
            }
        }

        static Part Whole(string name, int area = 0, bool vital = false)
        {
            var b = Layout.Find(name);
            return new Part { Area = area, From = b.Start, End = b.Start + b.Size, Vital = vital };
        }

        static int Index(string block, string field)
        {
            var b = Layout.Find(block);
            return b.Start + b.Find(field).Offset;
        }

        // What a setting is going to be when we are done. -1 when we have no idea yet.
        int Setting(string block, string field)
        {
            int i = Index(block, field);
            return madeUp[i] ? there[i] : sound.Bytes[i];
        }

        /// <summary>
        /// What you can hear, in the order it should change: colours not in use and settings of other effects stay out.
        /// Turning down comes first and turning up comes last, so nothing gets loud on the way.
        /// </summary>
        List<Part> Audible()
        {
            Part amp = Whole("AMP", 0, true), switches = Whole("SW", 0, true);
            var parts = new List<Part> { amp, Whole("OTHER") };

            // the settings before the switch that leads to them
            int booster = Setting("COLOR", "booster"), mod = Setting("COLOR", "mod"), fx = Setting("COLOR", "fx"),
                delay = Setting("COLOR", "delay"), reverb = Setting("COLOR", "reverb");
            if (booster >= 0) parts.Add(Whole("BOOSTER(" + (booster + 1) + ")", 0, true));
            if (mod >= 0) parts.AddRange(EffectParts(mod + 1));
            if (fx >= 0) parts.AddRange(EffectParts(fx + 4));
            if (delay >= 0) parts.Add(Whole("DELAY(" + (delay + 1) + ")", 0, true));
            if (reverb >= 0) parts.Add(Whole("REVERB(" + (reverb + 1) + ")", 0, true));
            if (reverb >= 0 && Setting("SW", "delay2") == 1) parts.Add(Whole("DELAY(" + (reverb + 4) + ")", 0, true));
            parts.Add(Whole("COLOR", 0, true));
            parts.Add(switches);

            foreach (var n in new[] { "(1)", "(2)" })
            {
                int type = Setting("EQ_EACH" + n, "type");
                if (type >= 0) parts.Add(Whole((type == 0 ? "EQ_PEQ" : "EQ_GE10") + n));
                parts.Add(Whole("EQ_EACH" + n));
            }
            int contour = Setting("CONTOUR_COM", "select");
            if (contour > 0) parts.Add(Whole("CONTOUR(" + contour + ")"));
            foreach (var name in new[] { "NS", "CONTOUR_COM", "SOLO_EQ", "SOLO_COM", "PEDALFX", "PEDALFX_COM", "SENDRETURN" }) parts.Add(Whole(name));
            if (refused[Index("SOLO_DELAY", "on")] != NotOurs) parts.Add(Whole("SOLO_DELAY"));

            int volume = Index("AMP", "volume");
            if (there[volume] >= 0 && sound.Bytes[volume] > there[volume])
            {
                parts.Remove(amp);
                parts.Remove(switches);
                parts.Add(amp);
                parts.Add(switches);
            }
            parts.Add(Whole("COM"));
            return parts;
        }

        IEnumerable<Part> EffectParts(int n)
        {
            int type = Setting("FX(" + n + ")", "type");
            if (type >= 0)
            {
                var fields = Layout.Effects[type].Fields;
                int start = Layout.Find("FX_DETAIL(" + n + ")").Start;
                yield return new Part { From = start + fields.First().Offset, End = start + fields.Last().Offset + fields.Last().Size, Vital = true };
            }
            yield return Whole("FX(" + n + ")", 0, true);
        }

        /// <summary>The same parts, cut down to the stretch where the test is true.</summary>
        static List<Part> Narrow(IEnumerable<Part> parts, Func<Part, int, bool> test)
        {
            var result = new List<Part>();
            foreach (var p in parts)
            {
                int from = p.From, end = p.End;
                while (from < end && !test(p, from)) from++;
                while (end > from && !test(p, end - 1)) end--;
                if (from < end) result.Add(new Part { Area = p.Area, From = from, End = end, Vital = p.Vital });
            }
            return result;
        }

        List<Part> Unknown(IEnumerable<Part> parts) { return Narrow(parts, (p, i) => memory[p.Area][i] < 0 && !absent[i]); }

        // Sent, but the amp has not confirmed it.
        List<Part> Doubts(IEnumerable<Part> parts)
        {
            return Narrow(parts.Where(p => p.Vital || !link.Slow), (p, i) => !proven[i] && !madeUp[i] && refused[i] != NotOurs);
        }

        bool Differs(int i) { return !madeUp[i] && there[i] != sound.Bytes[i] && refused[i] != NotOurs && refused[i] != sound.Bytes[i]; }

        // ---- sending ----

        void Send(byte[] message)
        {
            while (Now < clear) Rest(clear);
            try { link.Send(message); }
            catch (Exception e) { throw new Gone(e.Message); }
            sent++;
            lastSent = Now;
            clear = lastSent + (long)(Pace.Gap + Pace.GapPerByte * message.Length);
        }

        /// <summary>One step closer to having these parts in the amp. True when they are there, or when nobody answers.</summary>
        bool Delivered(List<Part> parts, int atOnce, Func<bool> stop)
        {
            if (SwitchOff() || Put(parts)) return false;
            if (missed > 0 || Doubts(parts).Count == 0) return true;
            if (TooEarly(lastSent + Pace.Settle)) return false;
            rounds = Math.Min(rounds + 1, Enough);
            Read(() => Doubts(parts), stop, atOnce);
            return false;
        }

        /// <summary>Sends the first thing that differs. False when nothing does.</summary>
        bool Put(IEnumerable<Part> parts)
        {
            foreach (var part in parts)
                for (int i = part.From; i < part.End; i++)
                {
                    if (!Differs(i)) continue;
                    int from = First[i], last = Last[i];
                    for (int k = last + 1; k < part.End && !madeUp[k] && k - last <= Bridge && Last[k] - from < Pace.Piece; k++)
                        if (Differs(k)) last = Last[k];
                    Write(from, sound.Bytes.Skip(from).Take(last + 1 - from).ToArray());
                    return true;
                }
            return false;
        }

        /// <summary>What has to go off goes off before anything else changes.</summary>
        bool SwitchOff()
        {
            var sw = Layout.Find("SW");
            var off = Enumerable.Range(sw.Start, sw.Size).Where(i => Differs(i) && sound.Bytes[i] == 0).ToList();
            if (off.Count == 0) return false;
            // those that only go on now have to wait a little
            Write(off[0], Enumerable.Range(off[0], off.Last() + 1 - off[0]).Select(i => there[i] > 0 ? sound.Bytes[i] : (byte)0).ToArray());
            return true;
        }

        void Write(int from, byte[] bytes)
        {
            Send(SysEx.Set(Address(0, from), bytes));
            looked = false;
            clear += 2 * rounds * (clear - lastSent);       // what got lost the first time goes slower
            for (int n = 0; n < bytes.Length; n++)
            {
                bool changed = there[from + n] != bytes[n];
                Expect(from + n, bytes[n]);
                if (changed) Couple(from + n);
            }
        }

        void Expect(int i, int value)
        {
            there[i] = value;
            proven[i] = false;
            written[i] = sent;
        }

        /// <summary>
        /// The amp keeps delay 2 and the layer mode of the reverb in step: change one and the other follows (2 means "no delay").
        /// It doesn't mention it, so we count on it here and have a look later.
        /// </summary>
        void Couple(int i)
        {
            int second = Index("SW", "delay2"), reverb = there[Index("COLOR", "reverb")];
            for (int n = 0; n < 3; n++)
            {
                int layer = Index("REVERB(" + (n + 1) + ")", "layer mode");
                if (i == second && n == reverb && there[layer] >= 0) Expect(layer, there[i] == 0 ? 2 : there[layer] == 2 ? 1 : there[layer]);
                if (i == layer) Expect(second, n != reverb ? there[second] : there[i] == 2 ? 0 : 1);
            }
        }

        /// <summary>The amp has something else there than we sent. It got lost, or the amp doesn't want it.</summary>
        void Failed(int i, int value)
        {
            // The same knob turned by hand looks just like this. In that case the next message will say so.
            clear = Math.Max(clear, Now + Pace.Settle / 3);
            if (++failures[i] < Enough || refused[i] == NotOurs || value == sound.Bytes[i]) return;
            var block = Layout.Blocks[Home[i]];
            Log.Write(string.Format("amp: {0} +{1} stays at {2}, it won't take {3}", block.Name, i - block.Start, value, sound.Bytes[i]));
            refused[i] = sound.Bytes[i];
        }

        // ---- asking ----

        /// <summary>A question on its way. The answer has to fit it, anything else is news from the amp.</summary>
        sealed class Question
        {
            public int From, End;       // addresses
            public int Left = 1;        // answers still to come
            public bool Range;          // one answer for every block on the way
            public bool Passed;         // something asked later is answered already, so nothing more will come
            public long Asked, Time;
            public byte[] Answer;       // the last one
        }

        static readonly int PatchStep = SysEx.StoredPatch(1) - SysEx.StoredPatch(0);

        // The block that some bytes from a patch belong to, null when they don't fit in one.
        static Block BlockOf(Data d)
        {
            int offset = d.Address - SysEx.Patch, n = offset % PatchStep / Layout.BlockStep;
            if (d.Address < SysEx.Patch || d.Address >= SysEx.StoredPatch(10) || n >= Layout.Blocks.Length) return null;
            return offset % Layout.BlockStep + d.Bytes.Length <= Layout.Blocks[n].Size ? Layout.Blocks[n] : null;
        }

        static int Address(int area, int i)
        {
            var block = Layout.Blocks[Home[i]];
            return (area == 0 ? SysEx.Patch : SysEx.StoredPatch(area - 1)) + block.Address + i - block.Start;
        }

        IEnumerable<Question> QuestionsFor(List<Part> parts)
        {
            if (!link.Slow && parts.Count > Pace.Questions && parts.All(p => p.Area == parts[0].Area))
            {
                // One question can cover many blocks. The amp answers block by block and skips the holes.
                int first = Home[parts.Min(p => p.From)], last = Home[parts.Max(p => p.From)];
                yield return new Question {
                    From = Address(parts[0].Area, Layout.Blocks[first].Start), Left = last - first + 1, Range = true,
                    End = Address(parts[0].Area, Layout.Blocks[last].Start) + Layout.Blocks[last].Size };
                yield break;
            }
            foreach (var p in parts)
                for (int i = p.From; i < p.End; i += Pace.Piece)
                    yield return new Question { From = Address(p.Area, i), End = Address(p.Area, i) + Math.Min(Pace.Piece, p.End - i) };
        }

        void Ask(Question q)
        {
            Send(SysEx.Ask(q.From, q.End - q.From));
            q.Asked = sent;
            q.Time = lastSent;
            questions.RemoveAll(old => old.Left == 0 || old.Time < Now - 5 * Pace.Answer);
            questions.Add(q);
        }

        /// <summary>Waits until only so many questions are open. False when the amp keeps quiet or when it is time to stop.</summary>
        bool Answered(IList<Question> asked, int open, Func<bool> stop, bool control = false)
        {
            while (asked.Count(q => q.Left > 0 && !q.Passed) > open)
            {
                long quiet = Math.Max(lastSent, lastAnswer), limit = quiet + Pace.Answer;
                if (stop() || Now >= limit) return false;
                if (control)
                {
                    // It answers one after another. So ask something it always knows: once that is here, the rest won't come any more.
                    limit = asked.Any(q => q.Passed) ? 0 : quiet + Pace.Answer / 4;
                    control = Now < limit;
                    if (!control) { Ask(new Question { From = SysEx.CurrentSlot, End = SysEx.CurrentSlot + 2 }); continue; }
                }
                Rest(limit);
            }
            return true;
        }

        /// <summary>Asks for what is missing until nothing is. What got lost on the way is simply missing again.</summary>
        bool Read(Func<List<Part>> missing, Func<bool> stop, int atOnce)
        {
            int silent = 0, skipped = 0, idle = 0;
            while (silent < Pace.Tries && skipped < Pace.Tries && idle < 5 * Pace.Tries)
            {
                var parts = missing();
                var asked = new List<Question>();
                foreach (var q in QuestionsFor(parts))
                {
                    if (stop() || !Answered(asked, atOnce - 1, stop, true)) break;
                    Ask(q);
                    asked.Add(q);
                }
                if (stop()) return false;
                if (asked.Count == 0) return true;
                Answered(asked, 0, stop, true);
                if (stop()) return false;

                var left = missing();
                if (left.Sum(p => parts.Sum(q => Common(p, q))) < parts.Sum(p => p.End - p.From)) { silent = skipped = idle = 0; continue; }
                idle++;
                var holes = left.Where(p => asked.Any(q => q.Passed && q.From <= Address(p.Area, p.From) && q.End > Address(p.Area, p.From))).ToList();
                if (holes.Count == 0) silent++;
                else if (!Missing(holes) && ++skipped == Pace.Tries && LacksToo(holes, stop, atOnce)) skipped = 0;
            }
            if (stop()) return false;
            if (skipped < Pace.Tries) missed = Math.Max(missed, 1);
            Log.Write("amp: no answer about " + string.Join(", ", missing().Select(p => Layout.Blocks[Home[p.From]].Name + (p.Area == 0 ? "" : " of channel " + (p.Area - 1)))));
            return false;
        }

        static int Common(Part a, Part b)
        {
            return a.Area != b.Area ? 0 : Math.Max(0, Math.Min(a.End, b.End) - Math.Max(a.From, b.From));
        }

        /// <summary>
        /// The amp answers, but not about these. The smaller models may not have all the blocks, so after a few times we go on
        /// without. False for a channel, because that can be missing as a whole.
        /// </summary>
        bool Missing(List<Part> holes)
        {
            if (holes.Any(p => p.Area > 0)) return false;
            foreach (int n in holes.Select(p => Home[p.From]).Distinct())
            {
                if (++silences[n] < 2 * Pace.Tries) continue;
                var block = Layout.Blocks[n];
                Log.Write("amp: it has no " + block.Name);
                for (int i = block.Start; i < block.Start + block.Size; i++) { absent[i] = true; refused[i] = NotOurs; }
            }
            return true;
        }

        // Is it that way with the sound that plays, too?
        bool LacksToo(List<Part> holes, Func<bool> stop, int atOnce)
        {
            var here = holes.Select(p => new Part { From = p.From, End = p.End, Vital = true }).ToList();
            return Read(() => Narrow(here, (p, i) => !proven[i] && !absent[i]), stop, atOnce) && here.All(p => absent[p.From]);
        }

        /// <summary>
        /// One more look when nothing has happened for a moment. MIDI doesn't tell which answer belongs to which question, so
        /// with a hand on the amp and clicks in the window at the same time we may have got something wrong.
        /// </summary>
        void LookAgain(int atOnce)
        {
            long start = sent;
            looked = true;
            if (!Read(() => Narrow(link.Slow ? Audible() : All, (p, i) => confirmed[i] <= start && !absent[i]), Interrupted, atOnce)) looked = false;
        }

        /// <summary>A few bytes that are not part of a patch. Null when there is no answer.</summary>
        byte[] AskFor(int address, int size, int tries)
        {
            for (int i = 0; i < tries; i++)
            {
                var q = new Question { From = address, End = address + size };
                Ask(q);
                if (Answered(new[] { q }, 0, Never)) return q.Answer;
            }
            return null;
        }

        /// <summary>Nobody has said anything for a while. Is the amp still there?</summary>
        void Knock()
        {
            var q = new Question { From = SysEx.CurrentSlot, End = SysEx.CurrentSlot + 2 };
            Ask(q);
            if (!Answered(new[] { q }, 0, Called) && !Called() && ++missed == 2) throw new Gone("the amp stopped answering");
        }

        /// <summary>
        /// There is time to read what we have not seen yet, so that saving doesn't have to wait for it. Only on a cable: the
        /// BT-DUAL tends to hang while it passes on whole channels, and only switching the amp off and on brings it back.
        /// </summary>
        bool Wonder(int atOnce)
        {
            if (link.Slow) return false;
            var numbers = Slots.Select(s => s.Index).OrderBy(n => n == current ? 0 : 1);
            var parts = numbers.Select(n => Unknown(Kept(n))).FirstOrDefault(p => p.Count > 0);
            if (parts != null)
            {
                int area = parts[0].Area;
                if (!Read(() => Unknown(Kept(area - 1)), Interrupted, atOnce) && !Interrupted()) curiosity--;
                return true;
            }
            if (!partial) return false;
            if (Read(() => Unknown(All), Interrupted, atOnce))
            {
                // Now the sound is complete, the unused colours too.
                Adopt();
                Raise(SoundChanged, there.SequenceEqual(memory[current + 1]));
            }
            else if (!Interrupted()) curiosity--;
            return true;
        }

        static IEnumerable<Part> Kept(int slot)
        {
            return All.Select(p => new Part { Area = slot + 1, From = p.From, End = p.End, Vital = true });
        }

        // ---- listening ----

        void Listen()
        {
            while (true)
            {
                byte[] message;
                lock (gate)
                {
                    if (closing) throw new Gone("closed");
                    if (inbox.Count == 0)
                    {
                        if (broken != null) throw new Gone(broken);
                        break;
                    }
                    message = inbox.Dequeue();
                }
                Hear(message);
            }
            if (!turned) return;
            turned = false;
            Raise(SoundChanged, false);
        }

        void Hear(byte[] m)
        {
            lastHeard = Now;
            missed = 0;
            if (m.Length > 5 && m[1] == 0x7E && m[3] == 0x06 && m[4] == 0x02)
            {
                id = SysEx.ModelFrom(m);
                stranger = id < 0;
                return;
            }
            var d = SysEx.Read(m);
            if (d == null) { Log.Write("amp: strange message " + SysEx.Hex(m)); return; }

            var block = BlockOf(d);
            if (block != null) silences[Home[block.Start]] = 0;
            bool whole = block != null && d.Bytes.Length == block.Size;
            var question = questions.FirstOrDefault(q => q.Left > 0 &&
                (q.Range ? whole && d.Address >= q.From && d.End <= q.End : d.Address == q.From && d.End == q.End));
            if (question != null)
            {
                question.Left--;
                question.Answer = d.Bytes;
                lastAnswer = lastHeard;
                foreach (var q in questions.Where(q => q.Left > 0 && q.Asked < question.Asked)) q.Passed = true;
                questions.RemoveAll(q => q.Passed);
            }
            if (d.Address == SysEx.CurrentSlot && d.Bytes.Length == 2) OnSlot(d.Bytes[1], question != null);
            else if (d.Address == SysEx.StoreSlot && d.Bytes.Length == 2) OnSaved(d.Bytes[1]);
            else if (block != null) OnPatch(d, block, question);
        }

        void OnPatch(Data d, Block block, Question question)
        {
            int offset = d.Address - SysEx.Patch, area = offset / PatchStep, first = block.Start + offset % Layout.BlockStep;
            for (int n = 0; n < d.Bytes.Length; n++)
            {
                int i = first + n;
                byte value = d.Bytes[n];
                if (area > 0) { memory[area][i] = value; continue; }
                if (question != null && written[i] > question.Asked) continue;      // we changed it while the answer was on its way

                // Nobody asked, or it changed without us: that was a hand on the amp, and the hand is right.
                bool other = there[i] != value, hand = question == null || proven[i] && other;
                if (!hand && !fresh && other && there[i] >= 0) Failed(i, value);
                there[i] = value;
                proven[i] = true;
                confirmed[i] = question == null ? sent : question.Asked;
                if (refused[i] == value) refused[i] = -1;       // so it does take it
                if (!hand || fresh) continue;
                looked &= question != null;
                if (refused[i] != NotOurs && sound.Bytes[i] != value) turned = true;
                lock (gate) sound.Bytes[i] = value;
                madeUp[i] = false;
            }
        }

        void OnSlot(int slot, bool asked)
        {
            bool again = slot == current && (asked || Now - lastReport < Pace.Echo);
            if (!asked) { lastReport = Now; looked = false; }
            lock (gate) current = slot;
            if (slot == going) reports++;
            else if (!again) Moved();
        }

        void OnSaved(int slot)
        {
            saved = slot;
            if (saving || slot + 1 >= memory.Length) return;
            // somebody held a channel button on the amp
            memory[slot + 1] = (int[])there.Clone();
            NameSlots(Slots.Select(s => s.Index));
            if (SlotsChanged != null) SlotsChanged();
        }

        // ---- the amp plays something else ----

        /// <summary>Another channel, another sound: what we knew and what we wanted doesn't count any more.</summary>
        void Moved()
        {
            sent++;     // so that answers still on their way are too old
            for (int i = 0; i < Layout.Size; i++)
            {
                there[i] = -1;
                proven[i] = false;
                madeUp[i] = true;
                written[i] = sent;
                failures[i] = 0;
            }
            fresh = true;
            partial = owed = turned = false;
            rounds = 0;
        }

        /// <summary>Finds out what the new channel sounds like.</summary>
        void Reload(Func<bool> stop)
        {
            int slot = current;
            bool known = Unknown(Kept(slot)).Count == 0;
            if (known)
            {
                // Seen it before, no need to keep anybody waiting.
                memory[slot + 1].CopyTo(there, 0);
                Adopt();
                Raise(SoundChanged, true);
            }
            if (!ReadSound(stop) && (stop() || Setting("AMP", "volume") < 0) || slot != current) return;
            fresh = false;
            if (!Adopt() && known) return;
            if (known) memory[slot + 1] = Enumerable.Repeat(-1, Layout.Size).ToArray();     // so it was out of date
            Raise(SoundChanged, true);
        }

        // On a cable that is the whole patch, over Bluetooth just what can be heard. That one grows as we learn what is in use.
        bool ReadSound(Func<bool> stop)
        {
            return Read(() => Narrow(link.Slow ? Audible() : All, (p, i) => !proven[i] && !absent[i]), stop, Pace.Questions);
        }

        /// <summary>What the amp plays is what should play. True when that is something new.</summary>
        bool Adopt()
        {
            bool news = false;
            var plain = new Patch();
            lock (gate)
                for (int i = 0; i < Layout.Size; i++)
                {
                    madeUp[i] = there[i] < 0;
                    byte value = madeUp[i] ? plain.Bytes[i] : (byte)there[i];
                    news |= sound.Bytes[i] != value;
                    sound.Bytes[i] = value;
                }
            partial = Enumerable.Range(0, Layout.Size).Any(i => madeUp[i] && !absent[i]);
            return news;
        }

        // ---- wishes ----

        void Take(Patch patch)
        {
            // Over Bluetooth we don't read the colours not in use, so a sound we handed out has made up parts. If they come back
            // unchanged, somebody just turned a knob, and the amp should keep what it really has there.
            bool ours = partial && Enumerable.Range(0, Layout.Size).All(i => !madeUp[i] || absent[i] || patch.Bytes[i] == sound.Bytes[i]);
            lock (gate)
            {
                for (int i = 0; i < Layout.Size; i++)
                {
                    madeUp[i] &= ours || absent[i];
                    failures[i] = 0;
                    if (refused[i] != NotOurs) sound.Bytes[i] = patch.Bytes[i];
                }
                // These two always agree in the amp. When they don't in a preset, the switch wins.
                string reverb = "REVERB(" + sound.Slot("reverb") + ")";
                bool second = sound["SW", "delay2"] == 1;
                if (second != (sound[reverb, "layer mode"] != 2)) sound[reverb, "layer mode"] = second ? 1 : 2;
            }
            partial = ours;
            fresh = false;
            owed = true;
            rounds = missed = 0;
        }

        void Switch(int slot)
        {
            if (!GoTo(slot)) Log.Write("amp: it did not go to channel " + slot);
            Moved();
        }

        bool GoTo(int slot)
        {
            going = slot;
            reports = 0;
            for (int i = 0; i < Pace.Tries && reports == 0; i++)
            {
                Send(SysEx.Set(SysEx.SelectSlot, 0, (byte)slot));
                long limit = Now + Pace.Answer;
                while (reports == 0 && Now < limit) Rest(limit);
                // It reports twice, and only the second time the sound is in place.
                limit = Now + Pace.Switching;
                while (reports == 1 && Now < limit) Rest(limit);
            }
            going = -1;
            return reports > 0;
        }

        void Save(Saving job)
        {
            Patch old = null;
            string state = Safe;
            saving = true;
            try
            {
                // Called over and over while we wait, which makes it a good place to tell how far we are. It never says stop.
                double all = ToDo(job.Slot) + 1, told = 0;
                Func<bool> watch = () => {
                    double done = 0.95 * (1 - ToDo(job.Slot) / all);
                    if (job.Progress != null && done >= told + 0.01) job.Progress(told = done);
                    return false;
                };

                if (fresh) Reload(watch);
                int[] before = null;
                for (bool again = false; state != ""; again = true)
                {
                    // The amp keeps whatever it plays, so all of it has to be right first.
                    Finish(Audible, watch);
                    Finish(() => All, watch);
                    if (Doubts(All).Count > 0) throw new AmpException(Text.Say("The amp did not confirm the whole sound.", "Piec nie potwierdzi\u0142 ca\u0142ego brzmienia."));
                    if (!again && !Read(() => Unknown(Kept(job.Slot)), watch, Pace.Questions))
                        throw new AmpException(Text.Say("Could not read what that channel holds now.", "Nie uda\u0142o si\u0119 odczyta\u0107, co jest teraz w tym kanale."));
                    // One last look, because from here on there is no way back.
                    if (AskFor(SysEx.CurrentSlot, 2, Pace.Tries) == null) throw NoAnswer();
                    if (fresh) throw new AmpException(Text.Say("Somebody switched channels on the amp.", "Kto\u015b prze\u0142\u0105czy\u0142 kana\u0142 na piecu."));
                    if (!again)
                    {
                        before = memory[job.Slot + 1];
                        old = Patch.Blank();
                        for (int i = 0; i < Layout.Size; i++) if (before[i] >= 0) old.Bytes[i] = (byte)before[i];
                        state = Text.Say("Check what that channel holds now.", "Sprawd\u017a, co jest teraz w tym kanale.");
                    }

                    var mine = (int[])there.Clone();
                    saved = -1;
                    for (int i = 0; i < Pace.Tries && saved != job.Slot; i++)
                    {
                        Send(SysEx.Set(SysEx.StoreSlot, 0, (byte)job.Slot));
                        for (long limit = Now + Pace.Saving; saved != job.Slot && Now < limit; ) Rest(limit);
                    }

                    // Let's see what it saved: on a cable all of it, over Bluetooth what can be heard, or all of it when it never said it did.
                    var parts = link.Slow && saved == job.Slot ? Audible().Select(p => new Part { Area = job.Slot + 1, From = p.From, End = p.End, Vital = true }).ToList()
                        : Kept(job.Slot).ToList();
                    var after = memory[job.Slot + 1] = (int[])mine.Clone();
                    List<int> wrong = null;
                    for (int look = 1; look <= 3 && (wrong == null || wrong.Count > 0); look++)
                    {
                        // not there yet? It may still be writing
                        for (long limit = Now + (look - 1) * 2 * Pace.Settle; Now < limit; ) Rest(limit);
                        foreach (var p in parts)
                            for (int i = p.From; i < p.End; i++) after[i] = -1;
                        if (!Read(() => Unknown(parts), Never, Pace.Questions)) throw NoAnswer();
                        wrong = Enumerable.Range(0, Layout.Size).Where(i => mine[i] >= 0 && after[i] != mine[i] && refused[i] != NotOurs).ToList();
                    }
                    if (wrong.Count == 0) { state = ""; break; }
                    state = after.SequenceEqual(before) ? Safe : Text.Say("The channel was overwritten.", "Kana\u0142 zosta\u0142 nadpisany.");
                    if (again || fresh || state == Safe) throw new AmpException(Text.Say("The amp did not save this sound.", "Piec nie zapisa\u0142 tego brzmienia."));

                    // It played something else than we thought. Now we know what, so put it right and save it once more.
                    Log.Write("amp: it saved " + wrong.Count + " other bytes, the first in " + Layout.Blocks[Home[wrong[0]]].Name + ", so once more");
                    foreach (int i in wrong) there[i] = after[i];
                }

                NameSlots(Slots.Select(s => s.Index));
                if (current != job.Slot && !GoTo(job.Slot)) Log.Write("amp: saved, but it did not go to channel " + job.Slot);
                if (job.Progress != null) job.Progress(1);
                if (SlotsChanged != null) SlotsChanged();
                job.Done.TrySetResult(old);
            }
            catch (Exception e)
            {
                bool ours = e is AmpException;
                Log.Write("amp: while saving: " + e.Message);
                if (state == "") job.Done.TrySetResult(old);    // it did save, and only then the connection broke
                else job.Done.TrySetException(new AmpException((ours ? e.Message : Broken) + " " + state) { Overwritten = state == Safe ? null : old });
                if (!ours) throw;
            }
            finally { saving = false; }
        }

        // What still has to be sent, checked or read before we can save, in bytes.
        int ToDo(int slot)
        {
            var kept = memory[slot + 1];
            return Enumerable.Range(0, Layout.Size).Where(i => !absent[i]).Sum(i => (Differs(i) ? 2 : !proven[i] && !madeUp[i] ? 1 : 0) + (kept[i] < 0 ? 1 : 0));
        }

        // Delivers these parts without letting anything else in between.
        void Finish(Func<List<Part>> parts, Func<bool> watch)
        {
            rounds = missed = 0;
            while (true)
            {
                alarm = 0;
                if (!TooEarly(clear) && Delivered(parts(), Pace.Questions, watch)) return;
                watch();
                Rest(alarm);
            }
        }

        static void Raise(Action<bool> handler, bool value)
        {
            if (handler != null) handler(value);
        }
    }
}
