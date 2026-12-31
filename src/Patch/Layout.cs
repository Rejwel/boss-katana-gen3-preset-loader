using System;
using System.Collections.Generic;
using System.Linq;

namespace KatanaLoader
{
    /// <summary>One setting: where it sits in its block and what it can hold.</summary>
    sealed class Field
    {
        public string Name;
        public int Offset;      // from the start of the block
        public int Size;        // 1 byte, or 4 for times (one hex digit per byte)
        public int Min, Max, Default;

        int Shift { get { return Size == 4 ? 0 : -Min; } }  // the amp has no negative numbers

        public int Read(byte[] bytes, int blockStart)
        {
            int at = blockStart + Offset;
            if (Size == 4) return bytes[at] << 12 | bytes[at + 1] << 8 | bytes[at + 2] << 4 | bytes[at + 3];
            return bytes[at] - Shift;
        }

        public void Write(byte[] bytes, int blockStart, int value)
        {
            if (value < Min || value > Max)
                throw new FormatException(string.Format("{0} goes from {1} to {2}, not {3}", Name, Min, Max, value));
            int at = blockStart + Offset, raw = value + Shift;
            if (Size == 4)
                for (int i = 0; i < 4; i++) bytes[at + i] = (byte)(raw >> (12 - 4 * i) & 15);
            else
                bytes[at] = (byte)raw;
        }

        /// <summary>The real numbers behind a setting that is only a place on a list: hertz or widths. Null for all others.</summary>
        public double[] Scale
        {
            get
            {
                var scale = Name.EndsWith("low cut") ? Layout.LowCut : Name.EndsWith("high cut") ? Layout.HighCut
                    : Name.EndsWith("freq") ? Layout.Frequencies : Name.EndsWith(" q") ? Layout.Widths : null;
                return scale != null && scale.Length == Max + 1 ? scale : null;
            }
        }

        /// <summary>A value the way a person would read it: "BOSS COMP", "400 Hz", "420 ms", "+5".</summary>
        public string Say(int value)
        {
            string[] names;
            if (Layout.Choices.TryGetValue(Name, out names)) return names[value];
            var scale = Scale;
            if (scale != null)
                return scale == Layout.Widths ? Text.Decimal(scale[value], "0.#") : scale[value] == 0 ? "flat"
                    : scale[value] >= 1000 ? Text.Decimal(scale[value] / 1000, "0.##") + " kHz" : Text.Decimal(scale[value], "0.#") + " Hz";
            if (Size == 4) return value + " ms";
            if (Name == "time") return Text.Decimal(value / 10.0) + " s";
            return Min < 0 && value > 0 ? "+" + value : value.ToString();
        }
    }

    /// <summary>A piece of the patch the amp reads and writes in one go, like AMP or BOOSTER(2).</summary>
    sealed class Block
    {
        public string Name;     // as in .tsl files
        public int Start;       // in Patch.Bytes
        public int Size;
        public int Address;     // from the start of a patch in the amp's memory
        public byte[] Defaults;
        public Field[] Fields;  // empty for the pedal assigns, which we pass through untouched

        public Field Find(string field)
        {
            var found = Fields.FirstOrDefault(f => f.Name == field);
            if (found == null) throw new FormatException(string.Format("{0} has no \"{1}\"", Name, field));
            return found;
        }
    }

    /// <summary>One of the 31 effects that fit in MOD and FX.</summary>
    sealed class Effect
    {
        public string Name;
        public Field[] Fields;  // offsets from the start of an FX_DETAIL block
        public string[] Knobs;  // the ones worth showing first
    }

    /// <summary>
    /// How a Katana Gen 3 patch is laid out: 80 blocks, 2649 bytes. Every range and default comes from
    /// Tone Studio's own map; docs/protocol.md says where it was checked.
    /// </summary>
    static class Layout
    {
        public const int Size = 2649;
        public const int BlockStep = 256;   // blocks sit this far apart in the amp's memory

        public static readonly string[] Amps = { "Acoustic", "Clean", "Pushed", "Crunch", "Lead", "Brown" };
        public static readonly string[] Boosters = {
            "MID BOOST", "CLEAN BOOST", "TREBLE BOOST", "CRUNCH OD", "NATURAL OD", "WARM OD", "FAT DS", "METAL DS",
            "OCT FUZZ", "BLUES DRIVE", "OVERDRIVE", "T-SCREAM", "TURBO OD", "DISTORTION", "RAT", "GUV DS", "DST+",
            "METAL ZONE", "'60S FUZZ", "MUFF FUZZ", "HM-2", "METAL CORE", "CENTA OD" };
        public static readonly string[] Delays = {
            "DIGITAL", "PAN", "STEREO", "ANALOG", "TAPE ECHO", "REVERSE", "MODULATE", "SDE-3000" };
        public static readonly string[] Reverbs = { "PLATE", "ROOM", "HALL", "SPRING", "MODULATE" };

        /// <summary>What stands before the amp, by the value of OTHER / chain. The rest comes after it.</summary>
        public static readonly string[] Chains = {
            "booster, amp, mod, fx", "booster, mod, amp, fx", "booster, mod, fx, amp", "booster, mod, fx, delay, amp",
            "mod, booster, amp, fx", "mod, booster, fx, amp", "mod, booster, fx, delay, amp",
            "mod, fx, booster, amp", "mod, fx, booster, delay, amp" };

        // 0 stands for "flat", the filter is off
        public static readonly double[] LowCut = { 0, 20, 25, 31.5, 40, 50, 63, 80, 100, 125, 160, 200, 250, 315, 400, 500, 630, 800 };
        public static readonly double[] HighCut = { 630, 800, 1000, 1250, 1600, 2000, 2500, 3150, 4000, 5000, 6300, 8000, 10000, 12500, 0 };
        public static readonly double[] Frequencies = {
            20, 25, 31.5, 40, 50, 63, 80, 100, 125, 160, 200, 250, 315, 400, 500, 630, 800,
            1000, 1250, 1600, 2000, 2500, 3150, 4000, 5000, 6300, 8000, 10000 };
        public static readonly double[] Widths = { 0.5, 1, 2, 4, 8, 16 };

        // "name default" goes from 0 to 100, "name default min max" says otherwise.
        // A star marks a time in milliseconds, kept as four hex digits.
        const string Notes = "c db d eb e f fs g ab a bb b";
        const string Bands = "31hz 62hz 125hz 250hz 500hz 1khz 2khz 4khz 8khz 16khz";
        const string Eq =
            "low cut 0 0 17; low gain 0 -20 20; lowmid freq {0} 0 27; lowmid q 1 0 5; lowmid gain 0 -20 20; " +
            "highmid freq 23 0 27; highmid q 1 0 5; highmid gain 0 -20 20; high gain 0 -20 20; high cut 14 0 14; level 0 -20 20";

        // In the order of the numbers the amp gives them; their settings follow each other in memory.
        static readonly string[,] EffectTable = {
            { "T.WAH", "mode 1 0 1; polarity 1 0 1; sens 50; freq 35; peak 35; direct mix 0; effect level 50", "sens freq peak" },
            { "AUTO WAH", "mode 1 0 1; freq 35; peak 50; rate 50; depth 60; direct mix 0; effect level 50", "rate depth freq" },
            { "PEDAL WAH", "wah type 0 0 5; pedal position 100; pedal min 0; pedal max 100; effect level 100; direct mix 0", "pedal position|effect level" },
            { "COMP", "type 0 0 6; sustain 50; attack 50; tone 0 -50 50; level 50", "sustain attack level" },
            { "LIMITER", "type 0 0 2; attack 0; threshold 30; ratio 11 0 17; release 10; level 30", "threshold release level" },
            { "GRAPHIC EQ", Each(Bands, "{0} 0 -20 20") + "; level 0 -20 20", "125hz 1khz 4khz" },
            { "PARAMETRIC EQ", string.Format(Eq, 13), "low gain|lowmid gain|high gain" },
            { "GUITAR SIM", "type 0 0 7; low 0 -50 50; high 0 -50 50; level 50; body 50", "low high level" },
            { "SLOW GEAR", "sens 45; rise time 50; level 60", "sens|rise time|level" },
            { "WAVE SYNTH", "wave 0 0 1; cutoff 40; resonance 30; filter sens 40; filter decay 50; filter depth 50; synth level 25; direct mix 0", "cutoff|resonance|synth level" },
            { "OCTAVE", "range 0 0 3; effect level 62; direct mix 100", "effect level|direct mix" },
            { "PITCH SHIFTER", "voice 0 0 1; mode1 1 0 3; pitch1 0 -24 24; fine1 10 -50 50; *pre delay1 0 0 300; level1 70; " +
                "mode2 1 0 3; pitch2 0 -24 24; fine2 -10 -50 50; *pre delay2 0 0 300; level2 70; feedback1 0; direct mix 100", "pitch1|level1|direct mix" },
            { "HARMONIST", "voice 1 0 1; harmony1 12 0 29; *pre delay1 0 0 300; level1 70; harmony2 7 0 29; *pre delay2 0 0 300; level2 80; " +
                "feedback1 0; direct mix 100; " + Each(Notes, "{0}1 0 -24 24") + "; " + Each(Notes, "{0}2 0 -24 24"), "level1|level2|direct mix" },
            { "AC.PROCESSOR", "type 1 0 3; bass 0 -50 50; middle 0 -50 50; middle freq 16 0 27; treble 0 -50 50; presence 0 -50 50; level 50", "bass treble level" },
            { "PHASER", "type 0 0 3; rate 70; depth 40; manual 55; resonance 0; step rate -1 -1 100; effect level 100; direct mix 0", "rate|depth|effect level" },
            { "FLANGER", "rate 31; depth 40; manual 82; resonance 50; low cut 0 0 10; effect level 60; direct mix 0", "rate|depth|effect level" },
            { "TREMOLO", "wave shape 70; rate 85; depth 65; level 50", "rate depth level" },
            { "ROTARY", "rate 85; depth 60; level 50", "rate depth level" },
            { "UNI-V", "rate 70; depth 60; level 100", "rate depth level" },
            { "SLICER", "pattern 0 0 19; rate 50; trigger sens 50; effect level 50; direct mix 0", "pattern|rate|effect level" },
            { "VIBRATO", "rate 80; depth 45; level 50", "rate depth level" },
            { "RING MOD", "mode 0 0 1; frequency 50; effect level 100; direct mix 100", "frequency|effect level|direct mix" },
            { "HUMANIZER", "mode 1 0 1; vowel1 0 0 4; vowel2 2 0 4; sens 50; rate 80; depth 100; manual 50; level 100", "rate depth level" },
            { "CHORUS", "xover freq 4 0 16; low rate 43; low depth 46; low pre delay 3 0 80; low level 75; " +
                "high rate 33; high depth 48; high pre delay 3 0 80; high level 65; direct mix 80", "high rate|high depth|high level" },
            { "AC.GUITAR SIM", "high 0 -50 50; body 50; low 0 -50 50; level 50", "body high level" },
            { "PHASER 90E", "script 1 0 1; speed 50", "speed" },
            { "FLANGER 117E", "manual 45; width 50; speed 50; regen 80", "speed width regen" },
            { "WAH 95E", "pedal position 100; pedal min 0; pedal max 100; effect level 100; direct mix 0", "pedal position|effect level" },
            { "DC-30", "select 0 0 1; input volume 50; chorus intensity 50; *echo repeat rate 400 40 600; echo intensity 50; echo volume 100; tone 50; output 0 0 1",
                "chorus intensity|echo volume|tone" },
            { "HEAVY OCTAVE", "1oct level 50; 2oct level 0; direct mix 100", "1oct level|2oct level|direct mix" },
            { "PEDAL BEND", "pitch 12 -24 24; pedal position 50; effect level 100; direct mix 0", "pitch|pedal position|effect level" },
        };

        /// <summary>Names of the choices, where a number would say nothing. Key: effect / setting.</summary>
        public static readonly Dictionary<string, string[]> Choices = new Dictionary<string, string[]> {
            { "COMP/type", new[] { "BOSS COMP", "HI-BAND", "LIGHT", "D-COMP", "ORANGE", "FAT", "MILD" } },
            { "LIMITER/type", new[] { "BOSS LIMITER", "RACK 160D", "VTG RACK U" } },
            { "GUITAR SIM/type", new[] { "S->H", "H->S", "H->HF", "S->HOLLOW", "H->HOLLOW", "S->AC", "H->AC", "P->AC" } },
            { "PEDAL WAH/wah type", new[] { "CRY WAH", "VO WAH", "FAT WAH", "LIGHT WAH", "7STRING WAH", "RESO WAH" } },
            { "PHASER/type", new[] { "4STAGE", "8STAGE", "12STAGE", "BiPHASE" } },
            { "T.WAH/mode", new[] { "LPF", "BPF" } },
            { "T.WAH/polarity", new[] { "DOWN", "UP" } },
            { "AUTO WAH/mode", new[] { "LPF", "BPF" } },
            { "DC-30/select", new[] { "CHORUS", "ECHO" } },
            { "PITCH SHIFTER/voice", new[] { "1VOICE", "2VOICE" } },
        };

        // Kinds of blocks we understand, in no particular order.
        static readonly Dictionary<string, string> Kinds = new Dictionary<string, string> {
            { "OTHER", "chain 2 0 8; cabinet resonance 1 0 2; master key 0 0 11" },
            { "COLOR", "booster 0 0 2; mod 0 0 2; fx 0 0 2; delay 0 0 2; reverb 0 0 2" },
            { "AMP", "gain 50; volume 50; bass 50; middle 50; treble 50; presence 50; poweramp variation 0 0 1; type 1 0 5; resonance 50; variation 0 0 1" },
            { "SW", "booster 0 0 1; mod 0 0 1; fx 0 0 1; delay 0 0 1; delay2 0 0 1; reverb 0 0 1" },
            { "BOOSTER", "type 9 0 22; drive 50 0 120; bottom 10 -50 50; tone 0 -50 50; solo 0 0 1; solo level 50; effect level 40; direct mix 0" },
            { "FX", "type 23 0 30" },
            { "DELAY", "type 0 0 7; *time 400 1 2000; feedback 22; high cut 10 0 14; effect level 50 0 120; direct level 100; tap time 50; " +
                "mod rate 40; mod depth 55; lpf 1 0 1; filter 0 0 1; feedback phase 0 0 1; delay phase 0 0 1; mod 0 0 1" },
            { "REVERB", "type 1 0 4; layer mode 2 0 2; time 30 1 100; *pre delay 10 0 500; low cut 14 0 17; high cut 8 0 14; density 8 0 10; " +
                "effect level 35; direct level 100; spring color 100" },
            { "SOLO_COM", "on 0 0 1; effect level 50" },
            { "SOLO_EQ", "position 0 0 1; on 0 0 1; low cut 0 0 17; low gain 0 -24 24; mid freq 13 0 27; mid q 1 0 5; mid gain 0 -24 24; " +
                "high gain 0 -24 24; high cut 14 0 14; level 0 -24 24" },
            { "SOLO_DELAY", "on 0 0 1; carryover 1 0 1; *time 400 1 2000; feedback 22; effect level 50 0 120; direct level 100; filter 0 0 2; " +
                "high cut 10 0 14; mod 0 0 1; mod rate 40; mod depth 55" },
            { "CONTOUR_COM", "select 0 0 3" },
            { "CONTOUR", "type 0 0 3; freq shift 0 -50 50" },
            { "PEDALFX_COM", "position 0 0 1; on 0 0 1; type 0 0 2" },
            { "PEDALFX", "wah type 0 0 5; wah position 100; wah min 0; wah max 100; wah level 100; wah direct mix 0; bend pitch 12 -24 24; " +
                "bend position 50; bend level 100; bend direct mix 0; ewah position 100; ewah min 0; ewah max 100; ewah level 100; ewah direct mix 0" },
            { "EQ_EACH", "position 0 0 1; on 0 0 1; type 0 0 1" },
            { "EQ_PEQ", string.Format(Eq, 14) },
            { "EQ_GE10", Each(Bands, "{0} 0 -24 24") + "; level 0 -24 24" },
            { "NS", "on 0 0 1; threshold 5; release 50" },
            { "SENDRETURN", "on 1 0 1; position 0 0 2; mode 0 0 1; send level 50; return level 50" },
            { "PATCH_KNOB_READONLY", "booster -1 -1 100; mod -1 -1 100; fx -1 -1 100; delay -1 -1 100; reverb -1 -1 100" },
            { "PATCH_KNOB_SOLO_DELAY_READONLY", "solo delay -1 -1 100" },
        };

        /// <summary>Blocks in the order of the amp's memory.</summary>
        public static readonly Block[] Blocks;
        /// <summary>The same blocks in the order Tone Studio writes them to a file.</summary>
        public static readonly Block[] FileOrder;
        public static readonly Effect[] Effects;

        static readonly Dictionary<string, Block> ByName = new Dictionary<string, Block>();

        static Layout()
        {
            Effects = new Effect[EffectTable.GetLength(0)];
            int offset = 0;
            var detail = new List<Field>();
            for (int i = 0; i < Effects.Length; i++)
            {
                var fields = Parse(EffectTable[i, 1], ref offset);
                string knobs = EffectTable[i, 2];
                Effects[i] = new Effect {
                    Name = EffectTable[i, 0], Fields = fields, Knobs = knobs.Split(knobs.Contains("|") ? '|' : ' ') };
                detail.AddRange(fields.Select(f => new Field {
                    Name = EffectTable[i, 0] + "/" + f.Name, Offset = f.Offset, Size = f.Size, Min = f.Min, Max = f.Max, Default = f.Default }));
            }

            var names = new List<string> { "COM", "OTHER", "COLOR", "AMP", "SW" };
            names.AddRange(Numbered("BOOSTER", 3)); names.AddRange(Numbered("FX", 6)); names.AddRange(Numbered("FX_DETAIL", 6));
            names.AddRange(Numbered("DELAY", 6)); names.AddRange(Numbered("REVERB", 3));
            names.AddRange(new[] { "SOLO_COM", "SOLO_EQ", "SOLO_DELAY", "CONTOUR_COM" });
            names.AddRange(Numbered("CONTOUR", 3)); names.AddRange(new[] { "PEDALFX_COM", "PEDALFX" });
            names.AddRange(Numbered("EQ_EACH", 2)); names.AddRange(Numbered("EQ_PEQ", 2)); names.AddRange(Numbered("EQ_GE10", 2));
            names.AddRange(new[] { "NS", "SENDRETURN" });

            // What expression pedals and footswitches do. Nobody without a pedal cares, so: factory state.
            byte[] none = new byte[34], low = new byte[49], full = PedalMaximums();
            var assigns = new List<KeyValuePair<string, byte[]>>();
            Action<string, byte[]> assign = (n, b) => assigns.Add(new KeyValuePair<string, byte[]>("ASSIGN_" + n, b));
            assign("KNOBS", none); assign("EXPPDL_FUNC", new byte[] { 3 }); assign("EXPPDL_DETAIL", none);
            assign("EXPPDL_MIN", low); assign("EXPPDL_MAX", full); assign("FS", new byte[] { 0, 2 });
            assign("GAFCFS(1)", new byte[] { 0, 4, 1 }); assign("GAFCFS(2)", new byte[] { 2, 6, 5 });
            byte[] functions = { 0, 3, 1 };
            for (int pedal = 1; pedal <= 3; pedal++)
                foreach (var part in new[] { "FUNC", "DETAIL", "MIN", "MAX" })
                    for (int set = 1; set <= 2; set++)
                        assign(string.Format("GAFCEXPPDL{0}_{1}({2})", pedal, part, set),
                            part == "FUNC" ? new[] { functions[pedal - 1] } : part == "DETAIL" ? none : part == "MIN" ? low : full);
            names.AddRange(assigns.Select(a => a.Key));
            names.AddRange(new[] { "PATCH_KNOB_READONLY", "PATCH_KNOB_SOLO_DELAY_READONLY" });

            var blocks = new List<Block>();
            int start = 0;
            foreach (var name in names)
            {
                var block = new Block { Name = name, Start = start, Address = blocks.Count * BlockStep, Fields = new Field[0] };
                string kind = name.Split('(')[0], text;
                var assigned = assigns.FirstOrDefault(a => a.Key == name).Value;
                if (name == "COM") block.Defaults = Enumerable.Repeat((byte)' ', 16).ToArray();
                else if (assigned != null) block.Defaults = assigned;
                else
                {
                    int size = 0;
                    if (kind == "FX_DETAIL") { block.Fields = detail.ToArray(); size = offset; }
                    else if (Kinds.TryGetValue(kind, out text)) block.Fields = Parse(text, ref size);
                    block.Defaults = new byte[size];
                    foreach (var f in block.Fields) f.Write(block.Defaults, 0, f.Default);
                }
                block.Size = block.Defaults.Length;
                start += block.Size;
                blocks.Add(block);
                ByName.Add(name, block);
            }
            if (start != Size) throw new InvalidOperationException("The patch table is broken: " + start + " bytes");
            Blocks = blocks.ToArray();

            var last = Blocks.Skip(Blocks.Length - 2).ToArray();
            FileOrder = Blocks.Take(3).Concat(last).Concat(Blocks.Skip(3).Take(Blocks.Length - 5)).ToArray();
        }

        public static Block Find(string name)
        {
            Block block;
            if (!ByName.TryGetValue(name, out block)) throw new FormatException("There is no block called " + name);
            return block;
        }

        static Field[] Parse(string text, ref int offset)
        {
            var fields = new List<Field>();
            foreach (var item in text.Split(';'))
            {
                var words = item.Trim().Split(' ').ToList();
                var numbers = new List<int>();
                int n;
                while (words.Count > 1 && numbers.Count < 3 && int.TryParse(words[words.Count - 1], out n))
                {
                    numbers.Insert(0, n);
                    words.RemoveAt(words.Count - 1);
                }
                string name = string.Join(" ", words);
                bool time = name[0] == '*';
                var field = new Field { Name = name.TrimStart('*'), Offset = offset, Size = time ? 4 : 1, Default = numbers[0], Max = 100 };
                if (numbers.Count == 3) { field.Min = numbers[1]; field.Max = numbers[2]; }
                fields.Add(field);
                offset += field.Size;
            }
            return fields.ToArray();
        }

        static byte[] PedalMaximums()
        {
            var bytes = new List<byte> { 0x7F, 0, 7, 13, 0, 0, 1, 15, 4 };
            bytes.AddRange(Enumerable.Repeat((byte)0x7F, 22));
            bytes.AddRange(new byte[] { 0, 1, 2, 12, 0, 1, 2, 12, 0x7F, 0x7F, 0x7F, 0x7F, 0, 2, 5, 8, 0x7F, 0x7F });
            return bytes.ToArray();
        }

        static IEnumerable<string> Numbered(string name, int count)
        {
            return Enumerable.Range(1, count).Select(i => name + "(" + i + ")");
        }

        static string Each(string names, string format)
        {
            return string.Join("; ", names.Split(' ').Select(n => string.Format(format, n)));
        }
    }
}
