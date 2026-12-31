using System;
using System.Linq;
using System.Text;

namespace KatanaLoader
{
    /// <summary>One sound: all 2649 bytes of it, exactly as the amp keeps them.</summary>
    sealed class Patch
    {
        public readonly byte[] Bytes = new byte[Layout.Size];

        public Patch()
        {
            foreach (var b in Layout.Blocks) Buffer.BlockCopy(b.Defaults, 0, Bytes, b.Start, b.Size);
        }

        public Patch Clone()
        {
            var copy = new Patch();
            Buffer.BlockCopy(Bytes, 0, copy.Bytes, 0, Bytes.Length);
            return copy;
        }

        public bool Same(Patch other)
        {
            return other != null && Bytes.SequenceEqual(other.Bytes);
        }

        public string Name
        {
            get
            {
                var com = Layout.Find("COM");
                return Encoding.ASCII.GetString(Bytes, com.Start, com.Size).TrimEnd();
            }
            set
            {
                if (value.Length > 16 || value.Any(c => c < 32 || c > 125))
                    throw new FormatException("\"" + value + "\": the amp takes up to 16 plain letters");
                var com = Layout.Find("COM");
                Encoding.ASCII.GetBytes(value.PadRight(16), 0, 16, Bytes, com.Start);
            }
        }

        public int this[string block, string field]
        {
            get { var b = Layout.Find(block); return b.Find(field).Read(Bytes, b.Start); }
            set { var b = Layout.Find(block); b.Find(field).Write(Bytes, b.Start, value); }
        }

        // MOD keeps its three colours in blocks 1-3 and FX in 4-6. "part" is booster, mod, fx, delay or reverb.
        public int Slot(string part)
        {
            return this["COLOR", part] + (part == "fx" ? 4 : 1);
        }

        public Effect EffectIn(string part)
        {
            return Layout.Effects[this["FX(" + Slot(part) + ")", "type"]];
        }

        /// <summary>An empty preset the way Tone Studio starts one: everything off, nothing odd left behind.</summary>
        public static Patch Blank()
        {
            var p = new Patch();
            p["OTHER", "cabinet resonance"] = 0;
            p["COLOR", "booster"] = 1;
            p["BOOSTER(1)", "type"] = 9; p["BOOSTER(1)", "drive"] = 69; p["BOOSTER(1)", "bottom"] = 2; p["BOOSTER(1)", "effect level"] = 56;
            p["BOOSTER(2)", "type"] = 10; p["BOOSTER(2)", "bottom"] = 23;
            p["BOOSTER(3)", "type"] = 13; p["BOOSTER(3)", "bottom"] = 18; p["BOOSTER(3)", "drive"] = 37; p["BOOSTER(3)", "effect level"] = 50;
            int[] effects = { 23, 25, 26, 16, 0, 29 }, delays = { 0, 3, 4, 0, 3, 4 }, reverbs = { 0, 3, 2 };
            for (int i = 0; i < 6; i++) p["FX(" + (i + 1) + ")", "type"] = effects[i];
            for (int i = 0; i < 6; i++) p["DELAY(" + (i + 1) + ")", "type"] = delays[i];
            for (int i = 0; i < 3; i++) p["REVERB(" + (i + 1) + ")", "type"] = reverbs[i];
            for (int i = 0; i < 3; i++) p["CONTOUR(" + (i + 1) + ")", "type"] = i;
            p["EQ_EACH(2)", "position"] = 1;
            p["NS", "on"] = 1; p["NS", "threshold"] = 15;
            p["SENDRETURN", "on"] = 0;
            return p;
        }
    }
}
