using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace KatanaLoader
{
    /// <summary>
    /// Says in plain words and numbers what is in a passage of a song, for an AI that writes a preset but can't hear.
    /// </summary>
    static class Listen
    {
        const int Longest = 12 * 60, WhenNoEnd = 20;

        /// <summary>Times look like "75", "1:15" or "1:15.5". With both empty it is the whole song and where the guitar may be alone.</summary>
        public static string Describe(string file, string from, string to)
        {
            double? start = Seconds(from), end = Seconds(to);
            bool all = start == null && end == null;
            double begin = start ?? 0, stop = end ?? (all ? Longest : begin + WhenNoEnd);
            if (stop <= begin) throw new FormatException("The passage can't end at " + Clock(stop) + " when it starts at " + Clock(begin) + ".");

            var read = new AudioFile(file.Trim(' ', '"'), begin, Math.Min(stop, begin + Longest), Sound.Rate);
            if (read.Samples.Length == 0)
                throw new FormatException("There is nothing at " + Clock(begin) + ", the recording is " + Clock(read.FileLength) + " long.");
            string length = "a recording of " + Clock(read.FileLength);
            string what = all && read.Length > read.FileLength - 1 ? "All of " + length : Clock(begin) + " to " + Clock(begin + read.Length) + " in " + length;
            return Words(Measure(read.Samples), what + ".", begin, all);
        }

        /// <summary>The same for whatever this PC is playing right now.</summary>
        public static string DescribeLive(int seconds) { return Heard(LiveAudio.Record(seconds, Sound.Rate)); }

        internal static string Heard(float[] heard)
        {
            int first = Array.FindIndex(heard, Audible), last = Array.FindLastIndex(heard, Audible);
            if (first < 0) throw new FormatException("Nothing is playing on this PC right now. Start the passage first, then listen again.");
            var sound = heard.Skip(first).Take(last - first + 1).ToArray();
            string what = Say("{0:0} seconds of what this PC is playing. System sounds or a call would be in it as well.", sound.Length / (double)Sound.Rate);
            return Words(Measure(sound), what, 0, false);
        }

        static bool Audible(float sample) { return Math.Abs(sample) > 0.0003f; }       // -70 dB

        static Sound Measure(float[] samples)
        {
            if (samples.Length < 2 * Sound.Rate) throw new FormatException("That is too short to measure, take two seconds or more.");
            if (!samples.Any(Audible)) throw new FormatException("There is only silence in that passage.");
            return new Sound(samples);
        }

        // ---- the words ----

        static string Words(Sound s, string what, double begin, bool all)
        {
            var text = new StringBuilder(what).Append("\n\n");
            text.Append(Tempo(s)).Append('\n');
            text.Append(Bands(s)).Append('\n');
            text.Append(Echo(s)).Append('\n');
            text.Append(RingingOn(s, begin)).Append('\n');
            if (all) text.Append(Alone(s)).Append('\n');
            text.Append("\nThese numbers describe everything that sounds in the passage, not only the guitar.");
            return text.ToString();
        }

        static string Tempo(Sound s)
        {
            if (s.Seconds < 5) return "Tempo: the passage is too short to tell.";
            if (s.BeatClear < 0.15) return "Tempo: no steady beat here.";
            double beat = 60000 / s.Tempo;
            return Say("Tempo: {0}{1:0} beats per minute{2}. A beat is {3:0} ms, a dotted eighth {4:0} ms, a quarter-note triplet {5:0} ms. "
                + "It can also be counted as {6:0} or {7:0}, then the times are twice or half as long.",
                s.BeatClear < 0.3 ? "probably about " : "", s.Tempo, s.Drift < 0.5 ? "" : Say(", give or take {0:0.#}", s.Tempo * s.Drift / 100),
                beat, 0.75 * beat, beat * 2 / 3, s.Tempo / 2, s.Tempo * 2);
        }

        static string Bands(Sound s)
        {
            var bands = "80-125 Hz, 125-200 Hz, 200-315 Hz, 315-500 Hz, 500-800 Hz, 800-1250 Hz, 1.25-2 kHz, 2-3.15 kHz, 3.15-5 kHz, 5-10 kHz".Split(new[] { ", " }, StringSplitOptions.None)
                .Select((name, i) => Say("{0} {1:+0;-0;0}", name, s.Bands[i]));
            string middle = s.Middle > 1.5 ? "stands out" : s.Middle < -1.5 ? "is hollow" : "is level";
            return "Tone, in dB against the average of the ten bands (equal energy in every octave would be 0 everywhere): " + string.Join(", ", bands)
                + Say(". Give or take {0:0} dB, the four quarters of the passage differ that much.\n", Math.Max(1, s.BandsDiffer))
                + Say("Middle: 500 Hz to 2 kHz {0}, {1:+0.0;-0.0;0.0} dB against its neighbours 200-500 Hz and 2-4 kHz.\n", middle, s.Middle)
                + (s.TopEnd == 0 ? "Top end: it goes on up to 10 kHz, higher than a guitar speaker plays. Cymbals, a voice or an acoustic instrument do that."
                    : Say("Top end: it is 10 dB down at {0:0.0} kHz, measured from 1 to 2.5 kHz. A guitar speaker ends around 5 to 6 kHz.", s.TopEnd / 1000));
        }

        static string Echo(Sound s)
        {
            if (s.Echo == 0) return "Echo: no exact repeat found. One that wobbles like tape, or a quiet one, could still be there.";
            string note = "";
            if (s.Seconds >= 5 && s.BeatClear >= 0.15)
                foreach (var n in new Dictionary<string, double> { { "a sixteenth", 0.25 }, { "an eighth triplet", 1 / 3.0 }, { "an eighth", 0.5 },
                    { "a quarter-note triplet", 2 / 3.0 }, { "a dotted eighth", 0.75 }, { "a whole beat", 1 }, { "a dotted quarter", 1.5 } })
                    if (Math.Abs(s.Echo * s.Tempo / 60 / n.Value - 1) < 0.02) note = ", " + n.Key + " at this tempo";
            return Say("Echo: the same sound comes back after {0:0} ms{1}. Programmed drums and loops repeat just as exactly, so make sure it is the guitar.", 1000 * s.Echo, note);
        }

        static string RingingOn(Sound s, double begin)
        {
            if (s.StopAt < 0) return "Ringing on: there is no stop in the passage to measure it at.";
            string at = "Ringing on: after the stop at " + Clock(Math.Round(begin + s.StopAt)) + " ";
            return s.Fade < 0.3 ? at + "the sound is gone at once, so there is hardly any reverb."
                : at + Say("it takes about {0:0.0} s to fade by 60 dB, strings and reverb together.", s.Fade);
        }

        static string Alone(Sound s)
        {
            if (s.NoBand) return "There is hardly any bass or cymbals in the whole recording, so the guitar may be alone all the way.";
            if (s.Alone.Count == 0) return "No passage stands out where the bass and the cymbals are silent. Ask the user where the guitar leads.";
            return "Little bass and hardly any cymbals, so the guitar may be alone there: " + string.Join(", ", s.Alone.Select(a => Clock(a[0]) + " to " + Clock(a[1])))
                + ". These are guesses, a piano or a voice alone looks the same. Measure one of them with from and to.";
        }

        static string Say(string text, params object[] numbers) { return string.Format(CultureInfo.InvariantCulture, text, numbers); }

        // ---- times ----

        static double? Seconds(string time)
        {
            if (string.IsNullOrWhiteSpace(time)) return null;
            var m = Regex.Match(time.Trim(), @"^(?:(\d{1,3}):(?=[0-5]\d))?(\d{1,4}(?:\.\d+)?)$");
            if (!m.Success) throw new FormatException("\"" + time.Trim() + "\" is not a time. Write 75, 1:15 or 1:15.5.");
            return (m.Groups[1].Success ? 60 * int.Parse(m.Groups[1].Value) : 0) + double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        }

        static string Clock(double seconds)
        {
            double tenths = Math.Round(seconds * 10);
            return Say(tenths % 10 == 0 ? "{0}:{1:00}" : "{0}:{1:00.0}", Math.Floor(tenths / 600), tenths % 600 / 10);
        }
    }

    /// <summary>The numbers behind the words.</summary>
    sealed class Sound
    {
        public const int Rate = 22050;
        public static readonly double[] Edges = { 80, 125, 200, 315, 500, 800, 1250, 2000, 3150, 5000, 10000 };
        const int Window = 2048, Step = 256;                        // 93 ms at a time, 86 times a second
        const double PerSecond = Rate / (double)Step;

        public double Seconds { get { return sound.Length / (double)Rate; } }
        /// <summary>Beats per minute, how clearly they come back (0 to 1), and how far the halves of the passage are apart in percent.</summary>
        public readonly double Tempo, BeatClear, Drift;
        /// <summary>In dB: each band against the average of all, how much the quarters of the passage differ in that, 500 Hz to 2 kHz against both sides.</summary>
        public readonly double[] Bands;
        public readonly double BandsDiffer, Middle;
        /// <summary>From where on the top end stays 10 dB down, in Hz. 0 when it doesn't.</summary>
        public readonly double TopEnd;
        /// <summary>In seconds: after what time the sound comes back, 0 for never. Where it stops (-1 for nowhere) and how long it then needs to fade by 60 dB.</summary>
        public readonly double Echo, StopAt = -1, Fade;
        /// <summary>From and to in seconds, where there is little bass and hardly any cymbals. NoBand: that is so all the way.</summary>
        public readonly List<double[]> Alone = new List<double[]>();
        public readonly bool NoBand;

        readonly float[] sound;
        readonly int frames;
        readonly double[] low, middle, high, onsets;                // one number per frame
        readonly double[][] quarters = new double[4][];             // the average spectrum of each quarter

        public Sound(float[] samples)
        {
            sound = samples;
            frames = 1 + (samples.Length - Window) / Step;
            low = new double[frames]; middle = new double[frames]; high = new double[frames]; onsets = new double[frames];
            Look();

            Tempo = Beat(0, frames, 60, 200, out BeatClear);
            if (frames > 12 * PerSecond)
            {
                double clear, first = Beat(0, frames / 2, Tempo * 0.94, Tempo * 1.06, out clear), second = Beat(frames / 2, frames, Tempo * 0.94, Tempo * 1.06, out clear);
                Drift = 50 * Math.Abs(first - second) / Tempo;
            }

            var spectrum = Enumerable.Range(0, Window / 2).Select(k => quarters.Sum(q => q[k])).ToArray();
            Bands = Levels(spectrum);
            BandsDiffer = quarters.Where(q => Between(q, 80, 10000) > 0.003 * Between(spectrum, 80, 10000))
                .Average(q => Levels(q).Zip(Bands, (one, all) => Math.Abs(one - all)).Average());
            Middle = Level(spectrum, 500, 2000) - (Level(spectrum, 200, 500) + Level(spectrum, 2000, 4000)) / 2;
            TopEnd = FallsOff(spectrum);

            Echo = ComesBack();
            StopAt = Stop(out Fade);
            NoBand = !FindBand();
        }

        static double Decibels(double power) { return 10 * Math.Log10(power + 1e-9); }

        static double Share(double[] sorted, double share) { return sorted[(int)(share * (sorted.Length - 1))]; }

        // ---- the spectrum, frame by frame ----

        void Look()
        {
            float peak = sound.Max(v => Math.Abs(v));
            var fourier = new Fourier(Window);
            var window = Fourier.Hann(Window);
            double[] re = new double[Window], im = new double[Window], power = new double[Window / 2], next = new double[Window / 2];
            for (int q = 0; q < 4; q++) quarters[q] = new double[Window / 2];
            // new notes are noticed in narrow groups of bins, each a semitone and a half wide
            var edges = new List<int> { 3 };
            while (edges.Last() < Window / 2) edges.Add(Math.Min(Window / 2, Math.Max(edges.Last() + 1, (int)(edges.Last() * 1.09))));
            var before = new double[3][];
            for (int i = 0; i < 3; i++) before[i] = new double[edges.Count - 1];

            for (int f = 0; f < frames; f += 2)
            {
                int a = f * Step, b = Math.Min(f + 1, frames - 1) * Step;
                for (int i = 0; i < Window; i++) { re[i] = sound[a + i] * window[i] / peak; im[i] = sound[b + i] * window[i] / peak; }
                fourier.Run(re, im);
                Fourier.Split(re, im, power, next);
                Note(f, power, edges, before);
                if (f + 1 < frames) Note(f + 1, next, edges, before);
            }
        }

        void Note(int f, double[] power, List<int> edges, double[][] before)
        {
            var quarter = quarters[(int)(4L * f / frames)];
            for (int k = 1; k < power.Length; k++) quarter[k] += power[k];
            low[f] = Between(power, 30, 60);
            middle[f] = Between(power, 150, 5000);
            high[f] = Between(power, 8000, 10500);

            var old = before[f % 3];
            for (int g = 0; g + 1 < edges.Count; g++)
            {
                double sum = 1;
                for (int k = edges[g]; k < edges[g + 1]; k++) sum += power[k];
                double now = Math.Log(sum);
                if (f >= 3) onsets[f] += Math.Max(0, now - old[g]);
                old[g] = now;
            }
        }

        static double Between(double[] power, double from, double to)
        {
            const double bin = Rate / (double)Window;
            double first = from / bin + 0.5, last = Math.Min(to / bin + 0.5, power.Length), sum = 0;
            for (int k = (int)first; k < last; k++) sum += power[k] * (Math.Min(k + 1, last) - Math.Max(k, first));
            return sum;
        }

        // ---- tone ----

        /// <summary>For the same energy in every octave the same number.</summary>
        static double Level(double[] power, double from, double to) { return Decibels(Between(power, from, to) / Math.Log(to / from, 2)); }

        static double[] Levels(double[] power)
        {
            var levels = Edges.Skip(1).Select((to, i) => Level(power, Edges[i], to)).ToArray();
            double average = levels.Average();
            return levels.Select(l => l - average).ToArray();
        }

        static double FallsOff(double[] power)
        {
            double limit = Level(power, 1000, 2500) - 10, step = Math.Pow(2, 1 / 6.0), at = 10000;
            while (at > 1000 && Level(power, at / step, at) < limit) at /= step;
            return at > 9000 ? 0 : at;
        }

        // ---- tempo ----

        /// <summary>The speed at which new notes come back most regularly.</summary>
        double Beat(int from, int to, double slowest, double fastest, out double clear)
        {
            // what stands out from the half second around it
            int count = to - from, around = (int)(0.4 * PerSecond), longest = Math.Min(count / 2, (int)(8 * PerSecond));
            var o = new double[count];
            for (int i = 0; i < count; i++)
            {
                int a = Math.Max(0, i - around), b = Math.Min(count, i + around);
                double sum = 0;
                for (int j = a; j < b; j++) sum += onsets[from + j];
                o[i] = Math.Max(0, onsets[from + i] - sum / (b - a));
            }
            double mean = o.Average();
            for (int i = 0; i < count; i++) o[i] -= mean;

            var again = new double[longest + 2];
            for (int lag = 0; lag < again.Length; lag++)
            {
                for (int i = 0; i + lag < count; i++) again[lag] += o[i] * o[i + lag];
                again[lag] /= count - lag;
            }
            double all = again[0];
            // rounded off a little, or the best speed would always be a whole number of frames
            again = again.Select((v, i) => i == 0 || i > longest ? v : (again[i - 1] + 2 * v + again[i + 1]) / 4).ToArray();

            double best = slowest, most = 0;
            for (double speed = slowest; speed < fastest; speed *= 1.0005)
            {
                double usual = Math.Log(speed / 115, 2) / 0.9;      // of two speeds that fit, take the one people would tap
                double score = Regular(again, 60 * PerSecond / speed, 4) * Math.Exp(-usual * usual / 2);
                if (score > most) { most = score; best = speed; }
            }
            clear = all == 0 ? 0 : Regular(again, 60 * PerSecond / best, 4) / all;
            // the more beats the finer
            double about = best;
            most = 0;
            for (double speed = about * 0.985; speed < about * 1.015; speed *= 1.0001)
            {
                double score = Regular(again, 60 * PerSecond / speed, 12);
                if (score > most) { most = score; best = speed; }
            }
            return best;
        }

        static double Regular(double[] again, double period, int beats)
        {
            double sum = 0;
            int n = 0;
            for (int k = 1; k <= beats && k * period < again.Length - 2; k++, n++)
            {
                int lag = (int)(k * period);
                double part = k * period - lag;
                sum += again[lag] * (1 - part) + again[lag + 1] * part;
            }
            return n == 0 ? 0 : sum / n;
        }

        // ---- echo ----

        /// <summary>
        /// An echo leaves fine, evenly spaced ripples in the spectrum. The spectrum of the spectrum turns them into a single peak
        /// at the time of the echo, while everything that was played new spreads out.
        /// </summary>
        double ComesBack()
        {
            bool enough = sound.Length >= 65536;                    // three seconds at a time, or half of that
            int size = enough ? 65536 : 32768, from = (int)(0.06 * Rate), to = enough ? Rate : Rate / 2;
            var fourier = new Fourier(size);
            var window = Fourier.Hann(size);
            double[] re = new double[size], im = new double[size], one = new double[size / 2], two = new double[size / 2], sum = new double[size];
            int step = Math.Max(size / 4, (sound.Length - size) / 40);
            for (int at = 0; at + size <= sound.Length; at += 2 * step)
            {
                bool pair = at + step + size <= sound.Length;
                for (int i = 0; i < size; i++) { re[i] = sound[at + i] * window[i]; im[i] = pair ? sound[at + step + i] * window[i] : 0; }
                fourier.Run(re, im);
                Fourier.Split(re, im, one, two);
                Ripples(one, size);
                Ripples(two, size);
                re[0] = im[0] = re[size / 2] = im[size / 2] = 0;
                for (int k = 1; k < size / 2; k++) { re[k] = re[size - k] = one[k]; im[k] = im[size - k] = two[k]; }
                fourier.Run(re, im);
                for (int i = from; i < to; i++) sum[i] += re[i] + im[i];
            }

            // how much each place stands out from the 100 ms around it
            int near = Rate / 20;
            var stands = new double[to];
            for (int i = from; i < to; i += near)
            {
                int a = Math.Max(from, i - near), b = Math.Min(to, i + 2 * near);
                double usual = Share(sum.Skip(a).Take(b - a).Select(v => Math.Abs(v)).OrderBy(v => v).ToArray(), 0.5) * 1.5;
                for (int j = i; j < Math.Min(to, i + near); j++) stands[j] = usual == 0 ? 0 : sum[j] / usual;
            }
            int best = Array.IndexOf(stands, stands.Max());
            double second = 0;
            for (int i = from; i < to; i++)
                if (new[] { 0.5, 1, 2, 3 }.All(n => Math.Abs(i - n * best) > 0.025 * n * best)) second = Math.Max(second, stands[i]);
            return stands[best] > 15 && stands[best] > 2.5 * second ? best / (double)Rate : 0;
        }

        static void Ripples(double[] power, int size)
        {
            int from = (int)(150L * size / Rate), to = (int)(5000L * size / Rate);
            double average = 0, middle = 0;
            for (int k = from; k < to; k++) average += power[k] / (to - from);
            for (int k = 0; k < power.Length; k++) power[k] = k < from || k >= to || average < 1e-9 ? 0 : Math.Log(power[k] + 0.001 * average);
            for (int k = from; k < to; k++) middle += power[k] / (to - from);
            for (int k = from; k < to; k++) power[k] -= middle;
        }

        // ---- the end of a note ----

        /// <summary>Finds the deepest fall without a new note in it, and how fast the sound dies away there.</summary>
        double Stop(out double fade)
        {
            fade = 0;
            double loudest = Decibels(middle.Max()), deepest = 25;
            var levels = middle.Select(m => Math.Max(Decibels(m), loudest - 50)).ToArray();     // silence in a file has no end
            int start = -1, end = 0;
            for (int f = 0; f < frames; f++)
            {
                if (levels[f] < loudest - 20) continue;
                int lowest = f;
                for (int i = f + 1; i < frames && levels[i] < levels[lowest] + 3; i++) if (levels[i] < levels[lowest]) lowest = i;
                if (levels[f] - levels[lowest] <= deepest) continue;
                deepest = levels[f] - levels[lowest];
                start = f;
                end = lowest;
            }
            if (start < 0) return -1;

            // if it stops suddenly while it is still loud, what comes after that is the reverb
            int wide = Window / Step, at = start;
            for (int f = start; f + wide <= end && levels[f] > levels[start] - 15; f++)
                if (levels[f] - levels[f + wide] > Math.Max(8, levels[at] - levels[Math.Min(end, at + wide)])) at = f;
            int first = Math.Min(at + wide, end), last = first;
            while (last < end && levels[last] > Math.Max(levels[first] - 25, levels[end] + 2)) last++;
            double fell = levels[first] - levels[last];
            if (levels[start] - levels[first] < 35 && fell > 6) fade = 60 / fell * (last - first) / PerSecond;
            return at / PerSecond;
        }

        // ---- the guitar alone ----

        /// <summary>Looks for seconds without bass guitar, kick drum and cymbals. False when the whole recording is like that.</summary>
        bool FindBand()
        {
            double[] l = Smooth(low), m = Smooth(middle), h = Smooth(high);
            double usualLow = Share(l.OrderBy(v => v).ToArray(), 0.8), usualMiddle = Share(m.OrderBy(v => v).ToArray(), 0.8), usualHigh = Share(h.OrderBy(v => v).ToArray(), 0.8);
            if (usualLow < usualMiddle - 25 && usualHigh < usualMiddle - 30) return false;
            var found = new List<double[]>();
            for (int f = 0, began = 0; f <= frames; f++)
            {
                if (f < frames && l[f] < usualLow - 12 && h[f] < usualHigh - 10 && m[f] > usualMiddle - 20) continue;
                if (f - began > 4 * PerSecond) found.Add(new[] { began / PerSecond, f / PerSecond });
                began = f + 1;
            }
            Alone.AddRange(found.OrderByDescending(a => a[1] - a[0]).Take(4).OrderBy(a => a[0]));
            return true;
        }

        /// <summary>The average over the second around each frame, in dB.</summary>
        double[] Smooth(double[] power)
        {
            var sums = new double[frames + 1];
            for (int f = 0; f < frames; f++) sums[f + 1] = sums[f] + power[f];
            int half = (int)(PerSecond / 2);
            return Enumerable.Range(0, frames).Select(f => {
                int a = Math.Max(0, f - half), b = Math.Min(frames, f + half);
                return Decibels((sums[b] - sums[a]) / (b - a));
            }).ToArray();
        }
    }

    /// <summary>The fast Fourier transform for one size, a power of two.</summary>
    sealed class Fourier
    {
        readonly int size;
        readonly double[] cos, sin;
        readonly int[] swap;

        public Fourier(int size)
        {
            this.size = size;
            cos = new double[size / 2];
            sin = new double[size / 2];
            for (int i = 0; i < size / 2; i++) { cos[i] = Math.Cos(2 * Math.PI * i / size); sin[i] = -Math.Sin(2 * Math.PI * i / size); }
            swap = new int[size];
            for (int i = 1; i < size; i++) swap[i] = swap[i / 2] / 2 + i % 2 * size / 2;
        }

        public void Run(double[] re, double[] im)
        {
            for (int i = 0; i < size; i++)
            {
                int j = swap[i];
                if (j <= i) continue;
                double t = re[i]; re[i] = re[j]; re[j] = t;
                t = im[i]; im[i] = im[j]; im[j] = t;
            }
            for (int half = 1; half < size; half *= 2)
                for (int start = 0; start < size; start += 2 * half)
                    for (int i = 0, a = start, b = start + half, w = 0; i < half; i++, a++, b++, w += size / 2 / half)
                    {
                        double r = re[b] * cos[w] - im[b] * sin[w], m = re[b] * sin[w] + im[b] * cos[w];
                        re[b] = re[a] - r; im[b] = im[a] - m;
                        re[a] += r; im[a] += m;
                    }
        }

        /// <summary>One run can take two sounds, one as re and one as im. This is the power of each.</summary>
        public static void Split(double[] re, double[] im, double[] first, double[] second)
        {
            int size = re.Length;
            for (int k = 1; k < size / 2; k++)
            {
                double a = re[k] + re[size - k], b = im[k] - im[size - k], c = im[k] + im[size - k], d = re[size - k] - re[k];
                first[k] = (a * a + b * b) / 4;
                second[k] = (c * c + d * d) / 4;
            }
        }

        public static double[] Hann(int size)
        {
            return Enumerable.Range(0, size).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / size)).ToArray();
        }
    }
}
