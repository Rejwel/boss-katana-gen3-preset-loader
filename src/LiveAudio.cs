using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace KatanaLoader
{
    /// <summary>
    /// What this PC is playing right now, whatever program it comes from: one channel of numbers between -1 and 1.
    /// It stays in memory and is never written to disk.
    /// </summary>
    static class LiveAudio
    {
        const int Output = 0, ForMusic = 1, AnyServer = 23, Shared = 0, Loopback = 0x20000;
        const int SilentPiece = 2, NoClock = 4;
        const int NoDevice = unchecked((int)0x80070490), DeviceGone = unchecked((int)0x88890004), DeviceTaken = unchecked((int)0x8889000A);

        /// <summary>Listens for that long. All zeros when nothing plays.</summary>
        public static float[] Record(int seconds, int rate)
        {
            IDevices devices = null;
            IDevice device = null;
            IClient client = null;
            ICapture capture = null;
            IntPtr format = IntPtr.Zero;
            try
            {
                devices = (IDevices)new Devices();
                devices.GetDefaultAudioEndpoint(Output, ForMusic, out device);
                object made;
                device.Activate(ref clientId, AnyServer, IntPtr.Zero, out made);
                client = (IClient)made;
                client.GetMixFormat(out format);
                client.Initialize(Shared, Loopback, 10000000, 0, format, IntPtr.Zero);
                client.GetService(ref captureId, out made);
                capture = (ICapture)made;
                return Resample(Capture(client, capture, new Format(format), seconds), Marshal.ReadInt32(format, 4), rate);
            }
            catch (COMException e)
            {
                if (e.ErrorCode == NoDevice) throw new FormatException("This PC has no speakers or headphones to listen to.");
                if (e.ErrorCode == DeviceGone) throw new FormatException("The speakers or headphones changed while I was listening. Try again.");
                if (e.ErrorCode == DeviceTaken) throw new FormatException("Another program keeps the sound device to itself. Switch off its exclusive mode (or ASIO) and try again.");
                throw new FormatException(string.Format("Windows doesn't let me listen to what it plays (error {0:X8}).", e.ErrorCode));
            }
            finally
            {
                if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format);
                foreach (var o in new object[] { capture, client, device, devices })
                    if (o != null) Marshal.ReleaseComObject(o);
            }
        }

        static float[] Capture(IClient client, ICapture capture, Format format, int seconds)
        {
            var sound = new float[seconds * format.Rate];
            double began = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            long next = 0;
            client.Start();
            try
            {
                while (Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency < began + seconds)
                {
                    Thread.Sleep(20);
                    int count;
                    for (capture.GetNextPacketSize(out count); count > 0; capture.GetNextPacketSize(out count))
                    {
                        IntPtr data;
                        int flags;
                        long place, time;
                        capture.GetBuffer(out data, out count, out flags, out place, out time);
                        // Nothing comes while nothing plays, so the clock says where a piece belongs.
                        long at = (long)((time / 1e7 - began) * format.Rate);
                        if ((flags & NoClock) != 0 || Math.Abs(at - next) < format.Rate / 20) at = next;
                        if ((flags & SilentPiece) == 0) format.Mix(data, count, sound, at);
                        next = at + count;
                        capture.ReleaseBuffer(count);
                    }
                }
            }
            finally { client.Stop(); }
            return sound;
        }

        /// <summary>How the device wants its samples: usually 32-bit floats, two channels, 48000 a second.</summary>
        internal struct Format
        {
            public readonly int Rate;
            readonly int channels;
            readonly bool floats;

            public Format(IntPtr wave)
            {
                int kind = (ushort)Marshal.ReadInt16(wave), bits = Marshal.ReadInt16(wave, 14);
                if (kind == 0xFFFE) kind = Marshal.ReadInt32(wave, 24);     // the long form says it further on
                channels = Marshal.ReadInt16(wave, 2);
                Rate = Marshal.ReadInt32(wave, 4);
                floats = kind == 3 && bits == 32;
                if (!floats && !(kind == 1 && bits == 16))
                    throw new FormatException(string.Format("The sound device uses {0}-bit samples of kind {1}, and I only know 32-bit floats and 16-bit numbers.", bits, kind));
            }

            /// <summary>Averages the channels of one piece into the sound.</summary>
            public void Mix(IntPtr data, int count, float[] sound, long at)
            {
                var small = new short[floats ? 0 : count * channels];
                var all = new float[count * channels];
                if (floats) Marshal.Copy(data, all, 0, all.Length);
                else
                {
                    Marshal.Copy(data, small, 0, small.Length);
                    for (int i = 0; i < all.Length; i++) all[i] = small[i] / 32768f;
                }
                for (int i = 0; i < count; i++)
                {
                    if (at + i < 0 || at + i >= sound.Length) continue;
                    float sum = 0;
                    for (int c = 0; c < channels; c++) sum += all[i * channels + c];
                    sound[at + i] = sum / channels;
                }
            }
        }

        /// <summary>The same sound with another number of samples a second. What wouldn't fit is filtered out first.</summary>
        internal static float[] Resample(float[] sound, int from, int to)
        {
            int common = from, rest = to;
            while (rest != 0) { int left = common % rest; common = rest; rest = left; }
            int up = to / common, down = from / common;
            if (up == down) return sound;

            // the new samples fall on 'up' different places between two old ones, each place has its own weights
            double cut = 0.95 * Math.Min(1, to / (double)from);
            int reach = (int)Math.Ceiling(24 / cut);
            var weights = new float[up][];
            for (int p = 0; p < up; p++)
            {
                weights[p] = new float[2 * reach];
                for (int k = 0; k < 2 * reach; k++)
                {
                    double d = k - reach + 1 - p / (double)up, x = Math.PI * d * cut;
                    weights[p][k] = (float)((x == 0 ? 1 : Math.Sin(x) / x) * cut * (0.5 + 0.5 * Math.Cos(Math.PI * d / reach)));
                }
            }

            var result = new float[(int)((long)sound.Length * up / down)];
            for (int n = 0; n < result.Length; n++)
            {
                long place = (long)n * down;
                var w = weights[(int)(place % up)];
                int first = (int)(place / up) - reach + 1;
                double sum = 0;
                for (int k = Math.Max(0, -first); k < w.Length && first + k < sound.Length; k++) sum += sound[first + k] * w[k];
                result[n] = (float)sum;
            }
            return result;
        }

        // ---- WASAPI ----

        static Guid clientId = new Guid("1cb9ad4c-dbfa-4c32-b178-c2f568a703b2"), captureId = new Guid("c8adbd64-e71e-48a0-a4de-185c395cd317");

        // Only the methods we call have their real names. The others keep the places in the table right.

        [ComImport, Guid("bcde0395-e52f-467c-8e3d-c4579291692e")]
        class Devices { }

        [ComImport, Guid("a95664d2-9614-4f35-a746-de8db63617e6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevices
        {
            void a1();
            void GetDefaultAudioEndpoint(int direction, int role, out IDevice device);
        }

        [ComImport, Guid("d666063f-1587-4e43-81f1-b948e807363f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice
        {
            void Activate([In] ref Guid what, int server, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object made);
        }

        [ComImport, Guid("1cb9ad4c-dbfa-4c32-b178-c2f568a703b2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IClient
        {
            void Initialize(int mode, int flags, long buffer, long period, IntPtr format, IntPtr session);
            void a2(); void a3(); void a4(); void a5();
            void GetMixFormat(out IntPtr format);
            void a7();
            void Start();
            void Stop();
            void a10(); void a11();
            void GetService([In] ref Guid what, [MarshalAs(UnmanagedType.IUnknown)] out object made);
        }

        [ComImport, Guid("c8adbd64-e71e-48a0-a4de-185c395cd317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICapture
        {
            void GetBuffer(out IntPtr data, out int count, out int flags, out long place, out long time);
            void ReleaseBuffer(int count);
            void GetNextPacketSize(out int count);
        }
    }
}
