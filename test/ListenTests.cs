using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace KatanaLoader
{
    static partial class Tests
    {
        // Sounds with a known answer, made here and measured by the program.
        static void Listening()
        {
            // tempo: a click on every beat
            var clicks = new Sound(Made.Of(12, s => { for (double t = 0.2; t < 11.9; t += 60 / 126.0) Made.Knock(s, t, 0.5, 0.03); }));
            Near(clicks.Tempo, 126, 0.3, "beats per minute");
            Check(clicks.BeatClear > 0.5, "clicks are a clear beat");

            // echo: knocks at uneven times, once with a copy 380 ms later and once without
            var times = new[] { 0.1, 0.83, 1.31, 2.27, 2.9, 3.44, 4.6, 5.05, 5.98, 6.4, 7.2, 7.77 };
            Action<float[]> play = s => { foreach (var t in times) Made.Knock(s, t, 0.5, 0.15); };
            var dry = Made.Of(9, play);
            var wet = dry.Select((v, i) => i < 380 * Sound.Rate / 1000 ? v : v + 0.4f * dry[i - 380 * Sound.Rate / 1000]).ToArray();
            Near(new Sound(wet).Echo, 0.380, 0.001, "the echo");
            Same(new Sound(dry).Echo, 0.0, "no echo where there is none");
            Check(new Sound(dry).BeatClear < 0.15, "uneven knocks have no tempo");

            // tone: twelve sines an octave, each octave 6 dB quieter than the one below
            var tilted = new Sound(Made.Of(3, s => { for (double f = 60; f < 10700; f *= Math.Pow(2, 1 / 12.0)) Made.Sine(s, 0, 3, f, 0.03 * 100 / f); }));
            Near(tilted.Bands[3] - tilted.Bands[6], 12, 1, "315-500 Hz against two octaves higher");
            Near(tilted.Middle, 0, 1.5, "a straight slope has no hollow middle");
            Near(tilted.TopEnd, 5000, 1000, "10 dB down after an octave and two thirds");
            Same(new Sound(Made.Of(3, s => Made.Hiss(s, 0, 3, 0.2))).TopEnd, 0.0, "hiss doesn't fall off");

            // the guitar alone: bass and hiss leave from 4 to 10 seconds
            Action<float[]> guitar = s => { foreach (var f in new[] { 196.0, 588, 1176 }) Made.Sine(s, 0, 14, f, 0.1); };
            var song = new Sound(Made.Of(14, s => {
                guitar(s);
                foreach (var t in new[] { 0, 10 }) { Made.Sine(s, t, 4, 50, 0.3); Made.Hiss(s, t, 4, 0.1); }
            }));
            Same(song.Alone.Count, 1, "one passage without the band");
            Near(song.Alone[0][0], 4, 1, "where it starts");
            Near(song.Alone[0][1], 10, 1, "where it ends");
            Check(!song.NoBand && new Sound(Made.Of(14, guitar)).NoBand, "a guitar without any band is noticed");

            // the end of a chord: a tail of 1.5 seconds, and none
            Action<float[]> chord = s => { foreach (var f in new[] { 220.0, 330, 440, 660 }) Made.Sine(s, 0, 1, f, 0.1); };
            var hall = new Sound(Made.Of(4, s => { chord(s); Made.Knock(s, 1, 0.05, 1.5); }));
            Near(hall.Fade, 1.5, 0.3, "the reverb");
            Near(hall.StopAt, 1, 0.1, "where the chord ends");
            var dead = new Sound(Made.Of(4, chord));
            Check(dead.StopAt > 0 && dead.Fade == 0, "a chord that ends without a tail");

            // what the PC plays
            Throws(() => Listen.Heard(new float[5 * Sound.Rate]), "Nothing is playing");
            Check(Listen.Heard(wet).Contains("comes back after 380 ms"), "the live version says the same");
            var fast = new float[48000];
            Made.Sine(fast, 0, 1, 1000 * Sound.Rate / 48000.0, 0.5);
            var slow = LiveAudio.Resample(fast, 48000, Sound.Rate);
            Same(slow.Length, Sound.Rate, "a second stays a second");
            Near(slow.Skip(5000).Take(9000).Max(), 0.5, 0.01, "as loud as before");
            Stereo16();

            string folder = Path.Combine(Path.GetTempPath(), "katana-listen-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try { WaveFile(Path.Combine(folder, "song.wav"), Path.Combine(folder, "text.mp3")); }
            finally { Directory.Delete(folder, true); }
        }

        static void WaveFile(string song, string text)
        {
            var sound = Made.Of(8, s => { for (double t = 0; t < 7.9; t += 0.5) Made.Knock(s, t, 0.5, 0.05); });
            Array.Clear(sound, 3 * Sound.Rate, Sound.Rate);
            Made.Save(song, sound);
            var part = new AudioFile(song, 2.75, 4.25, Sound.Rate);
            Near(part.FileLength, 8, 0.01, "length of the file");
            Near(part.Length, 1.5, 0.01, "length of the passage");
            Near(Array.FindIndex(part.Samples, v => Math.Abs(v) > 0.1) / (double)Sound.Rate, 1.25, 0.005, "the passage starts where it should");

            Check(Listen.Describe(song, "0:02", "5.5").StartsWith("0:02 to 0:05.5 in a recording of 0:08."), "a passage says where it is");
            string all = Listen.Describe("\"" + song + "\"", "", "");
            Check(all.StartsWith("All of a recording of 0:08.") && all.Contains("120 beats") && all.Contains("dotted eighth 37"), "the whole song: " + all);
            Check(all.EndsWith("not only the guitar."), "it says what the numbers are worth");
            Throws(() => Listen.Describe(song, "1:75", ""), "is not a time");
            Throws(() => Listen.Describe(song, "soon", ""), "is not a time");
            Throws(() => Listen.Describe(song, "0:05", "0:02"), "can't end at 0:02");
            Throws(() => Listen.Describe(song, "1:00", "1:20"), "the recording is 0:08 long");
            Throws(() => Listen.Describe(song, "0:03", "0:04"), "too short");
            Throws(() => Listen.Describe(song + "x", "", ""), "there is no file");
            File.WriteAllText(text, "this is no music");
            Throws(() => Listen.Describe(text, "", ""), "can't read the sound in text.mp3");
        }

        // Most devices use floats, some use 16-bit numbers.
        static void Stereo16()
        {
            IntPtr wave = Marshal.AllocHGlobal(18), data = Marshal.AllocHGlobal(8);
            try
            {
                Marshal.Copy(new short[] { 1, 2, unchecked((short)44100), 0, 0, 0, 4, 16, 0 }, 0, wave, 9);
                Marshal.Copy(new short[] { 16384, 0, -16384, -16384 }, 0, data, 4);
                var format = new LiveAudio.Format(wave);
                var sound = new float[4];
                format.Mix(data, 2, sound, 1);
                Same(format.Rate + ": " + string.Join(" ", sound.Select(v => (int)(100 * v))), "44100: 0 25 -50 0", "16-bit stereo becomes one channel");
            }
            finally { Marshal.FreeHGlobal(wave); Marshal.FreeHGlobal(data); }
        }

        static void Near(double got, double expected, double within, string what)
        {
            Check(Math.Abs(got - expected) <= within, string.Format("{0}: got {1:0.###}, expected {2:0.###}", what, got, expected));
        }

        static class Made
        {
            static Random random;

            public static float[] Of(double seconds, Action<float[]> fill)
            {
                random = new Random(1);
                var sound = new float[(int)(seconds * Sound.Rate)];
                fill(sound);
                return sound;
            }

            /// <summary>Noise that falls by 60 dB in that many seconds.</summary>
            public static void Knock(float[] sound, double at, double loud, double fade)
            {
                int start = (int)(at * Sound.Rate);
                for (int i = 0; i < 1.3 * fade * Sound.Rate && start + i < sound.Length; i++)
                    sound[start + i] += (float)(loud * (2 * random.NextDouble() - 1) * Math.Pow(10, -3 * i / (fade * Sound.Rate)));
            }

            public static void Hiss(float[] sound, double at, double seconds, double loud)
            {
                for (int i = (int)(at * Sound.Rate); i < (at + seconds) * Sound.Rate && i < sound.Length; i++) sound[i] += (float)(loud * (2 * random.NextDouble() - 1));
            }

            public static void Sine(float[] sound, double at, double seconds, double hertz, double loud)
            {
                double phase = random == null ? 0 : 6.28 * random.NextDouble();
                for (int i = (int)(at * Sound.Rate); i < (at + seconds) * Sound.Rate && i < sound.Length; i++)
                    sound[i] += (float)(loud * Math.Sin(phase + 2 * Math.PI * hertz * i / Sound.Rate));
            }

            /// <summary>As a stereo file with 44100 samples a second, like most music.</summary>
            public static void Save(string path, float[] sound)
            {
                using (var w = new BinaryWriter(File.Create(path)))
                {
                    int bytes = sound.Length * 8;
                    w.Write("RIFF".ToCharArray()); w.Write(36 + bytes); w.Write("WAVEfmt ".ToCharArray()); w.Write(16);
                    w.Write((short)1); w.Write((short)2); w.Write(2 * Sound.Rate); w.Write(8 * Sound.Rate); w.Write((short)4); w.Write((short)16);
                    w.Write("data".ToCharArray()); w.Write(bytes);
                    foreach (var v in sound) for (int i = 0; i < 4; i++) w.Write((short)(32767 * Math.Max(-1, Math.Min(1, v))));
                }
            }
        }
    }
}
