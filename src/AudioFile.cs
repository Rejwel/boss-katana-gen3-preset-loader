using System;
using System.IO;
using System.Runtime.InteropServices;

namespace KatanaLoader
{
    /// <summary>
    /// The sound of any file Windows can play, as one channel of numbers between -1 and 1.
    /// Media Foundation, the part of Windows behind its own players, does the decoding.
    /// </summary>
    sealed class AudioFile
    {
        const uint AudioStream = 0xFFFFFFFD, AllStreams = 0xFFFFFFFE, WholeFile = 0xFFFFFFFF;
        const uint Failed = 1, Ended = 2;
        const int Version = 0x20070, WithoutNetwork = 1;
        const double Ticks = 1e7;       // Media Foundation counts time in tenths of a microsecond

        public readonly int Rate;
        /// <summary>Where the samples start and how long the whole file is, in seconds.</summary>
        public readonly double Start, FileLength;
        public readonly float[] Samples;

        public double Length { get { return Samples.Length / (double)Rate; } }

        /// <summary>Reads from one second to another. Stops at the end of the file.</summary>
        public AudioFile(string path, double from, double to, int rate)
        {
            if (!File.Exists(path)) throw new FormatException("there is no file " + path);
            Rate = rate;
            Start = from;
            ISourceReader reader = null;
            IMediaType wanted = null;
            bool started = false;
            try
            {
                Check(MFStartup(Version, WithoutNetwork));
                started = true;
                Check(MFCreateSourceReaderFromURL(Path.GetFullPath(path), IntPtr.Zero, out reader));
                reader.SetStreamSelection(AllStreams, false);       // no need to decode the picture of a film
                reader.SetStreamSelection(AudioStream, true);
                Check(MFCreateMediaType(out wanted));
                Describe(wanted, rate);
                reader.SetCurrentMediaType(AudioStream, IntPtr.Zero, wanted);

                PropVariant length;
                reader.GetPresentationAttribute(WholeFile, ref Duration, out length);
                FileLength = length.Value / Ticks;
                Samples = new float[(int)Math.Max(0, Math.Ceiling((Math.Min(to, FileLength) - from) * rate))];
                if (Samples.Length == 0) return;
                int filled = Fill(reader);
                if (filled < Samples.Length) Array.Resize(ref Samples, filled);
            }
            catch (DllNotFoundException)
            {
                throw new FormatException("This Windows can't play music files. The N editions need the Media Feature Pack, a free optional feature in Settings.");
            }
            catch (Exception e)
            {
                throw new FormatException(string.Format("Windows can't read the sound in {0} (error {1:X8}). Try an mp3, m4a, flac or wav file.",
                    Path.GetFileName(path), Marshal.GetHRForException(e)));
            }
            finally
            {
                if (wanted != null) Marshal.ReleaseComObject(wanted);
                if (reader != null) Marshal.ReleaseComObject(reader);
                if (started) MFShutdown();
            }
        }

        int Fill(ISourceReader reader)
        {
            if (Start > 0)
            {
                // lands a little before the place we want, the time of each piece says how much
                var format = Guid.Empty;
                var position = new PropVariant { Type = 20, Value = (long)(Start * Ticks) };
                reader.SetCurrentPosition(ref format, ref position);
            }
            long next = 0;
            while (next < Samples.Length)
            {
                uint stream, flags;
                long time;
                ISample sample;
                reader.ReadSample(AudioStream, 0, out stream, out flags, out time, out sample);
                if (sample != null)
                    try
                    {
                        long at = (long)Math.Round((time / Ticks - Start) * Rate);
                        // the times are rounded, so a piece that nearly fits belongs right after the last one
                        next = Copy(sample, Math.Abs(at - next) < Rate / 50 ? next : at);
                    }
                    finally { Marshal.ReleaseComObject(sample); }
                if ((flags & Ended) != 0) break;
                if ((flags & Failed) != 0) throw new COMException("the decoder gave up");
            }
            return (int)Math.Max(0, Math.Min(next, Samples.Length));
        }

        long Copy(ISample sample, long at)
        {
            IMediaBuffer buffer;
            sample.ConvertToContiguousBuffer(out buffer);
            try
            {
                IntPtr data;
                int most, bytes;
                buffer.Lock(out data, out most, out bytes);
                int count = bytes / 4, skip = (int)Math.Max(0, Math.Min(count, -at));
                long to = at + skip;
                int take = (int)Math.Max(0, Math.Min(count - skip, Samples.Length - to));
                if (take > 0) Marshal.Copy(data + 4 * skip, Samples, (int)to, take);
                buffer.Unlock();
                return at + count;
            }
            finally { Marshal.ReleaseComObject(buffer); }
        }

        // ---- Media Foundation ----

        static void Describe(IMediaType type, int rate)
        {
            type.SetGUID(ref MajorType, ref Audio);
            type.SetGUID(ref SubType, ref Float);
            type.SetUINT32(ref Channels, 1);
            type.SetUINT32(ref SamplesPerSecond, rate);
            type.SetUINT32(ref BitsPerSample, 32);
            type.SetUINT32(ref BlockAlignment, 4);
            type.SetUINT32(ref BytesPerSecond, 4 * rate);
        }

        static Guid MajorType = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), SubType = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
            Audio = new Guid("73647561-0000-0010-8000-00aa00389b71"), Float = new Guid("00000003-0000-0010-8000-00aa00389b71"),
            Channels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a"), SamplesPerSecond = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba"),
            BitsPerSample = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"), BlockAlignment = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d"),
            BytesPerSecond = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731"), Duration = new Guid("6c990d33-bb8e-477a-8598-0d5d96fcd88a");

        static void Check(int result) { Marshal.ThrowExceptionForHR(result); }

        [DllImport("mfplat.dll")]
        static extern int MFStartup(int version, int flags);
        [DllImport("mfplat.dll")]
        static extern int MFShutdown();
        [DllImport("mfplat.dll")]
        static extern int MFCreateMediaType(out IMediaType type);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
        static extern int MFCreateSourceReaderFromURL(string file, IntPtr attributes, out ISourceReader reader);

        [StructLayout(LayoutKind.Sequential)]
        struct PropVariant
        {
            public ushort Type;
            ushort a, b, c;
            public long Value;
            IntPtr d;
        }

        // Only the methods we call have their real names. The others keep the places in the table right.

        [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMediaType
        {
            void a1(); void a2(); void a3(); void a4(); void a5(); void a6(); void a7(); void a8(); void a9();
            void a10(); void a11(); void a12(); void a13(); void a14(); void a15(); void a16(); void a17(); void a18();
            void SetUINT32([In] ref Guid key, int value);
            void a20(); void a21();
            void SetGUID([In] ref Guid key, [In] ref Guid value);
        }

        [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISourceReader
        {
            void a1();
            void SetStreamSelection(uint stream, [MarshalAs(UnmanagedType.Bool)] bool selected);
            void a3(); void a4();
            void SetCurrentMediaType(uint stream, IntPtr reserved, IMediaType type);
            void SetCurrentPosition([In] ref Guid format, [In] ref PropVariant position);
            void ReadSample(uint stream, uint control, out uint actual, out uint flags, out long time, out ISample sample);
            void a8(); void a9();
            void GetPresentationAttribute(uint stream, [In] ref Guid key, out PropVariant value);
        }

        [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISample
        {
            void a1(); void a2(); void a3(); void a4(); void a5(); void a6(); void a7(); void a8(); void a9(); void a10();
            void a11(); void a12(); void a13(); void a14(); void a15(); void a16(); void a17(); void a18(); void a19(); void a20();
            void a21(); void a22(); void a23(); void a24(); void a25(); void a26(); void a27(); void a28(); void a29(); void a30();
            void a31(); void a32(); void a33(); void a34(); void a35(); void a36(); void a37(); void a38();
            void ConvertToContiguousBuffer(out IMediaBuffer buffer);
        }

        [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMediaBuffer
        {
            void Lock(out IntPtr data, out int most, out int length);
            void Unlock();
        }
    }
}
