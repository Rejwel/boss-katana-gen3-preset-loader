using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace KatanaLoader
{
    /// <summary>
    /// A KATANA-50 that isn't there. It keeps a sound and its channels in memory and answers like the real one, odd habits
    /// included (docs/protocol.md). The tests talk to it, and so does the program when you start it with --demo.
    /// </summary>
    sealed class DemoLink : ILink
    {
        const int Model = 5;
        const int Switching = 60;       // ms the amp needs to change channels

        readonly object gate = new object();
        readonly Queue<Action> work = new Queue<Action>();
        readonly Thread life;
        readonly Patch playing;
        readonly Patch[] kept;
        int slot = 1;
        bool editor, cut, closed;

        /// <summary>Milliseconds for every 20 bytes, there or back.</summary>
        public int Lag { get; set; }
        /// <summary>Picks the messages that never reach the amp.</summary>
        public Func<byte[], bool> LoseMessage { get; set; }
        /// <summary>The same for what it says.</summary>
        public Func<byte[], bool> LoseAnswer { get; set; }
        /// <summary>Blocks this one doesn't have. It never says a word about them.</summary>
        public readonly HashSet<string> Without = new HashSet<string>();

        /// <summary>Everything that reached the amp.</summary>
        public event Action<byte[]> Heard;
        public event Action<byte[]> Received;
        public event Action<string> Lost;

        public DemoLink(bool slow)
        {
            Slow = slow;
            Lag = slow ? 12 : 0;
            Patch panel = Sound("PANEL", "AMP/gain 40, AMP/type 1"),
                clean = Sound("CLEAN", "AMP/type 1, AMP/gain 32, AMP/volume 62, AMP/bass 55, AMP/treble 58, SW/reverb 1, REVERB(1)/effect level 38"),
                crunch = Sound("CRUNCH", "AMP/type 3, AMP/gain 56, AMP/middle 62, SW/booster 1, BOOSTER(2)/drive 24, SW/reverb 1, NS/threshold 25"),
                lead = Sound("LEAD", "AMP/type 4, AMP/gain 68, AMP/middle 66, AMP/volume 55, SW/booster 1, SW/delay 1, DELAY(1)/time 430, " +
                    "DELAY(1)/effect level 34, SW/reverb 1, NS/threshold 35"),
                high = Sound("HI-GAIN", "AMP/type 5, AMP/gain 78, AMP/bass 60, AMP/middle 42, AMP/treble 61, AMP/volume 48, NS/threshold 55");
            // the KATANA-50 has 1, 2, 5 and 6; the others are there as well, just out of reach
            kept = new[] { panel, clean, crunch, clean.Clone(), crunch.Clone(), lead, high, lead.Clone(), high.Clone(), panel.Clone() };
            playing = clean.Clone();
            life = new Thread(Live) { IsBackground = true, Name = "demo amp" };
            life.Start();
        }

        static Patch Sound(string name, string settings)
        {
            var p = Patch.Blank();
            p.Name = name;
            foreach (var setting in settings.Split(new[] { ", " }, StringSplitOptions.None))
            {
                int slash = setting.IndexOf('/'), space = setting.LastIndexOf(' ');
                p[setting.Substring(0, slash), setting.Substring(slash + 1, space - slash - 1)] = int.Parse(setting.Substring(space + 1));
            }
            return p;
        }

        public string Name { get { return "KATANA-50 (demo)"; } }
        public bool Slow { get; private set; }

        /// <summary>What the amp plays now.</summary>
        public Patch Playing { get { lock (gate) return playing.Clone(); } }
        /// <summary>What it keeps in a slot.</summary>
        public Patch Kept(int index) { lock (gate) return kept[index].Clone(); }
        public int Slot { get { lock (gate) return slot; } }
        /// <summary>It tells about its knobs only as long as an editor asks for it.</summary>
        public bool Editor { get { lock (gate) return editor; } }

        // ---- a hand on the amp ----

        public void TurnKnob(string block, string field, int value)
        {
            Do(() => {
                var b = Layout.Find(block);
                var f = b.Find(field);
                lock (gate) playing[block, field] = value;
                Report(SysEx.Patch + b.Address + f.Offset, playing.Bytes.Skip(b.Start + f.Offset).Take(f.Size).ToArray());
            });
        }

        public void PressChannel(int index)
        {
            Do(() => {
                Load(index);
                Lamps();
                Thread.Sleep(Switching);
                Report(SysEx.CurrentSlot, 0, (byte)index);
            });
        }

        /// <summary>Holding a channel button keeps the sound there.</summary>
        public void HoldChannel(int index)
        {
            Do(() => {
                Keep(index);
                if (index == slot) return;
                lock (gate) slot = index;
                Report(SysEx.CurrentSlot, 0, (byte)index);
            });
        }

        /// <summary>Somebody trips over the cable.</summary>
        public void Cut()
        {
            lock (gate) { cut = true; work.Clear(); }
            if (Lost != null) Lost("the cable is out");
        }

        // ---- messages ----

        public void Send(byte[] message)
        {
            lock (gate) if (cut || closed) throw new InvalidOperationException("nobody there");
            if (LoseMessage != null && LoseMessage(message)) return;
            Do(() => {
                Travel(message);
                if (Heard != null) Heard(message);
                Obey(message);
            });
        }

        void Obey(byte[] m)
        {
            if (m.SequenceEqual(SysEx.WhoAreYou))
            {
                Say(new byte[] { 0xF0, 0x7E, 0x10, 0x06, 0x02, 0x41, 0x07, 0x05, 0, 0, Model, 0, 0, 0, 0xF7 });
                return;
            }
            var set = SysEx.Read(m);
            if (set != null) Write(set);
            else if (m.Length == 17 && m[6] == 0x11) Answer(SysEx.At(m[7], m[8], m[9], m[10]), SysEx.At(m[11], m[12], m[13], m[14]));
        }

        void Answer(int address, int size)
        {
            if (address == SysEx.CurrentSlot) Say(SysEx.Set(address, 0, (byte)slot));
            if (address == SysEx.EditorLevel && size == 1) Say(SysEx.Set(address, 1));
            if (address == SysEx.EditorMode && size == 1) Say(SysEx.Set(address, (byte)(editor ? 1 : 0)));

            // One question can cover many blocks. Each comes in a message of its own, the holes between them are skipped.
            for (int i = -1; i < kept.Length; i++)
                foreach (var b in Layout.Blocks)
                {
                    int start = (i < 0 ? SysEx.Patch : SysEx.StoredPatch(i)) + b.Address;
                    int from = Math.Max(start, address), end = Math.Min(start + b.Size, address + size);
                    if (from < end && !Without.Contains(b.Name)) Say(SysEx.Set(from, (i < 0 ? playing : kept[i]).Bytes.Skip(b.Start + from - start).Take(end - from).ToArray()));
                }
        }

        void Write(Data d)
        {
            if (d.Address == SysEx.EditorMode) lock (gate) editor = d.Bytes[0] == 1;
            else if (d.Address == SysEx.SelectSlot) Select(d.Bytes[1]);
            else if (d.Address == SysEx.StoreSlot) Keep(d.Bytes[1]);

            // Writing straight into a slot does nothing, and nobody tells you.
            int block = (d.Address - SysEx.Patch) / Layout.BlockStep, offset = (d.Address - SysEx.Patch) % Layout.BlockStep;
            if (d.Address < SysEx.Patch || block >= Layout.Blocks.Length) return;
            var b = Layout.Blocks[block];
            if (b.Name.StartsWith("PATCH_KNOB") || b.Name == "SOLO_DELAY" || Without.Contains(b.Name)) return;     // only the Artist has a solo delay
            lock (gate)
                for (int n = 0; n < d.Bytes.Length && offset + n < b.Size; n++) Put(b, offset + n, d.Bytes[n]);
        }

        void Put(Block b, int offset, byte value)
        {
            if (b.Name == "COM" && (value < 32 || value > 125)) value = 32;
            bool changed = playing.Bytes[b.Start + offset] != value;
            playing.Bytes[b.Start + offset] = value;
            if (!changed) return;
            // Delay 2 and the layer mode of the reverb drag each other along.
            string reverb = "REVERB(" + playing.Slot("reverb") + ")";
            if (b.Name == "SW" && offset == b.Find("delay2").Offset)
            {
                if (value == 0) playing[reverb, "layer mode"] = 2;
                else if (playing[reverb, "layer mode"] == 2) playing[reverb, "layer mode"] = 1;
            }
            if (b.Name == reverb && offset == b.Find("layer mode").Offset) playing["SW", "delay2"] = value == 2 ? 0 : 1;
        }

        void Select(int index)
        {
            bool other = index != slot;
            Report(SysEx.SelectSlot, 0, (byte)index);
            Report(SysEx.CurrentSlot, 0, (byte)index);
            Thread.Sleep(Switching);
            Load(index);
            Lamps();
            if (other) Report(SysEx.CurrentSlot, 0, (byte)index);
        }

        void Load(int index)
        {
            lock (gate)
            {
                slot = index;
                Buffer.BlockCopy(kept[index].Bytes, 0, playing.Bytes, 0, Layout.Size);
            }
        }

        void Keep(int index)
        {
            lock (gate) kept[index] = playing.Clone();
            Report(SysEx.StoreSlot, 0, (byte)index);
            Report(SysEx.StoreSlot, 0, (byte)index);
            Lamps();
        }

        // The colours of the five effect buttons, 3 when dark.
        void Lamps()
        {
            var parts = new[] { "booster", "mod", "fx", "delay", "reverb" };
            for (int i = 0; i < parts.Length; i++)
                Report(SysEx.At(0x7F, 1, 1, i + 1), (byte)(playing["SW", parts[i]] == 0 ? 3 : playing["COLOR", parts[i]]));
        }

        void Report(int address, params byte[] data)
        {
            if (editor) Say(SysEx.Set(address, data));
        }

        void Say(byte[] message)
        {
            Travel(message);
            lock (gate) if (cut || closed) return;
            if (LoseAnswer != null && LoseAnswer(message)) return;
            if (Received != null) Received(message);
        }

        void Travel(byte[] message)
        {
            if (Lag > 0) Thread.Sleep(Lag * (1 + message.Length / 20));
        }

        // ---- one thing after another, like in the real one ----

        void Do(Action action)
        {
            if (Thread.CurrentThread == life) action();
            else lock (gate) { work.Enqueue(action); Monitor.PulseAll(gate); }
        }

        void Live()
        {
            while (true)
            {
                Action next;
                lock (gate)
                {
                    while (work.Count == 0 && !closed) Monitor.Wait(gate);
                    if (closed && work.Count == 0) return;
                    next = work.Dequeue();
                }
                next();
            }
        }

        public void Dispose()
        {
            lock (gate) { closed = true; Monitor.PulseAll(gate); }
        }
    }
}
