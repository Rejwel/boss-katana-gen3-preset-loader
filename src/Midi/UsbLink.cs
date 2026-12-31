using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace KatanaLoader
{
    /// <summary>The amp on a USB cable, through the oldest MIDI calls in Windows. They work on every version.</summary>
    sealed class UsbLink : Link
    {
        // Asked for its whole sound, the amp sends 80 messages in a row, and what finds no free buffer is lost.
        // The longest message has 238 bytes.
        const int Buffers = 128, BufferSize = 256;
        const int Patience = 2000;      // ms for one message to go out

        readonly object sending = new object(), receiving = new object();
        readonly BlockingCollection<Piece> pieces = new BlockingCollection<Piece>();
        readonly List<IntPtr> buffers = new List<IntPtr>();
        readonly AutoResetEvent sent = new AutoResetEvent(false);
        readonly MidiInProc heard;      // Windows keeps calling it, so it has to stay in memory
        readonly Timer watch;
        IntPtr input, output;
        volatile bool closing;

        /// <summary>Names of the MIDI ports that look like a Katana.</summary>
        public static List<string> Ports()
        {
            var outputs = Outputs();
            return Inputs().FindAll(name => IsKatana(name) && outputs.Exists(IsKatana));
        }

        // On USB it's "KATANA3". A port with CTRL is for remote control of recording software and doesn't know our messages.
        // "KATANA 3 MIDI" is the Bluetooth adapter, in case Windows shows it here, and that one needs a different treatment.
        static bool IsKatana(string port)
        {
            return Has(port, "KATANA") && !Has(port, "CTRL") && !Has(port, "KATANA 3 MIDI") && !Has(port, "Bluetooth");
        }

        static bool Has(string port, string word)
        {
            return port.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public UsbLink(string port) : base(port, false)
        {
            heard = Heard;
            int from = Inputs().IndexOf(port), to = Outputs().IndexOf(port);
            if (to < 0) to = Outputs().FindIndex(IsKatana);
            Log.Write("USB " + port + ": input " + from + ", output " + to);
            try
            {
                if (from < 0 || to < 0) Check(MMSYSERR_NODRIVER, "looking for the port");
                Check(midiOutOpen(out output, to, sent.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CALLBACK_EVENT), "midiOutOpen");
                Check(midiInOpen(out input, from, heard, IntPtr.Zero, CALLBACK_FUNCTION), "midiInOpen");
                for (int i = 0; i < Buffers; i++)
                {
                    IntPtr buffer = NewBuffer(BufferSize);
                    buffers.Add(buffer);
                    Check(midiInPrepareHeader(input, buffer, HeaderSize), "midiInPrepareHeader");
                    Check(midiInAddBuffer(input, buffer, HeaderSize), "midiInAddBuffer");
                }
                Check(midiInStart(input), "midiInStart");
            }
            catch (LinkException) { Dispose(); throw; }
            new Thread(PassOn) { IsBackground = true, Name = "MIDI from the amp" }.Start();
            watch = new Timer(_ => { if (!Ports().Contains(port)) Lose("the port went away"); }, null, 2000, 2000);
        }

        public override void Send(byte[] message)
        {
            lock (sending)
            {
                if (Over) throw Nobody();
                var push = Aside(() => Push(message));
                string trouble = push.Wait(Patience + 500) ? push.Result : "the driver hangs";
                if (trouble == null) return;
                Lose(trouble);
                throw Nobody();
            }
        }

        /// <summary>Null when the message went out, otherwise what went wrong.</summary>
        string Push(byte[] message)
        {
            var clock = Stopwatch.StartNew();
            IntPtr buffer = NewBuffer(message.Length);
            Marshal.Copy(message, 0, buffer + HeaderSize, message.Length);
            string trouble = null;
            int error = midiOutPrepareHeader(output, buffer, HeaderSize);
            if (error == 0)
            {
                while ((error = midiOutLongMsg(output, buffer, HeaderSize)) == MIDIERR_NOTREADY && clock.ElapsedMilliseconds < Patience) Thread.Sleep(5);
                while (error == 0 && (Marshal.ReadInt32(buffer, FlagsAt) & MHDR_DONE) == 0)
                {
                    if (clock.ElapsedMilliseconds < Patience) sent.WaitOne(20);
                    else
                    {
                        trouble = "a message got stuck";
                        midiOutReset(output);
                        break;
                    }
                }
            }
            // If the driver still holds the buffer, better to waste it than to pull it out of its hands
            if (midiOutUnprepareHeader(output, buffer, HeaderSize) == 0) Marshal.FreeHGlobal(buffer);
            return error == 0 ? trouble : "midiOutLongMsg says " + error;
        }

        /// <summary>
        /// Windows calls this from its own thread and allows next to nothing in here, not even handing the buffer back.
        /// So take the bytes and leave the rest to PassOn.
        /// </summary>
        void Heard(IntPtr port, int what, IntPtr unused, IntPtr buffer, IntPtr time)
        {
            try
            {
                if (closing) return;
                if (what == MIM_CLOSE) Lose("Windows closed the port");
                if (what != MIM_LONGDATA && what != MIM_LONGERROR) return;
                var bytes = new byte[Marshal.ReadInt32(buffer, UsedAt)];
                Marshal.Copy(buffer + HeaderSize, bytes, 0, bytes.Length);
                pieces.Add(new Piece { Buffer = buffer, Bytes = bytes });
            }
            catch (InvalidOperationException) { }       // closing right now
        }

        void PassOn()
        {
            foreach (var piece in pieces.GetConsumingEnumerable())
            {
                lock (receiving) if (!closing) midiInAddBuffer(input, piece.Buffer, HeaderSize);
                Hear(piece.Bytes);
            }
        }

        public override void Dispose()
        {
            if (!Finish()) return;
            lock (receiving) closing = true;        // from here on no buffer goes back in
            if (watch != null) watch.Dispose();
            pieces.CompleteAdding();
            Aside(Close).Wait(1000);
        }

        /// <summary>
        /// Pull the cable at the wrong moment and some drivers never come back from a call. So such calls get a thread
        /// that can be left behind.
        /// </summary>
        static Task<string> Aside(Func<string> call)
        {
            return Task.Factory.StartNew(call, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        string Close()
        {
            lock (sending)
            {
                if (input != IntPtr.Zero)
                {
                    midiInReset(input);     // gives all the buffers back
                    foreach (var buffer in buffers)
                        if (midiInUnprepareHeader(input, buffer, HeaderSize) == 0) Marshal.FreeHGlobal(buffer);
                    int error = midiInClose(input);
                    if (error != 0) Log.Write("midiInClose says " + error);
                }
                if (output != IntPtr.Zero)
                {
                    midiOutReset(output);
                    int error = midiOutClose(output);
                    if (error != 0) Log.Write("midiOutClose says " + error);
                }
            }
            GC.KeepAlive(heard);
            return null;
        }

        static void Check(int error, string what)
        {
            if (error == 0) return;
            Log.Write("  " + what + " says " + error);
            // The driver in Windows says "out of memory" when somebody else has the port
            if (error == MMSYSERR_ALLOCATED || error == MMSYSERR_NOMEM) throw new LinkException(Text.Say(
                "Another program is using the amp. Close BOSS Tone Studio and try again.",
                "Piec jest zajęty przez inny program. Zamknij BOSS Tone Studio i spróbuj jeszcze raz."));
            if (error == MMSYSERR_NODRIVER || error == MMSYSERR_BADDEVICEID) throw new LinkException(Text.Say(
                "The amp is not there any more. Check the cable and if it's switched on.",
                "Pieca już nie widać. Sprawdź kabel i czy jest włączony."));
            throw new LinkException(string.Format(Text.Say(
                "Windows didn't open the USB port (error {0}). Unplug the cable, plug it back in and try again.",
                "Windows nie otworzył portu USB (błąd {0}). Odłącz kabel, podłącz go i spróbuj jeszcze raz."), error));
        }

        public static List<string> Inputs()
        {
            var names = new List<string>();
            for (int i = 0; i < midiInGetNumDevs(); i++)
            {
                InCaps caps;
                names.Add(midiInGetDevCaps((IntPtr)i, out caps, Marshal.SizeOf(typeof(InCaps))) == 0 ? caps.Name : "");
            }
            return names;
        }

        public static List<string> Outputs()
        {
            var names = new List<string>();
            for (int i = 0; i < midiOutGetNumDevs(); i++)
            {
                OutCaps caps;
                names.Add(midiOutGetDevCaps((IntPtr)i, out caps, Marshal.SizeOf(typeof(OutCaps))) == 0 ? caps.Name : "");
            }
            return names;
        }

        /// <summary>A header with room for the bytes right behind it.</summary>
        static IntPtr NewBuffer(int size)
        {
            IntPtr buffer = Marshal.AllocHGlobal(HeaderSize + size);
            Marshal.StructureToPtr(new Header { Data = buffer + HeaderSize, Size = size }, buffer, false);
            return buffer;
        }

        struct Piece { public IntPtr Buffer; public byte[] Bytes; }

        // mmsystem.h, names as they are there. Its structures are packed tight, which matters in a 64-bit program.

        const int MMSYSERR_BADDEVICEID = 2, MMSYSERR_ALLOCATED = 4, MMSYSERR_NODRIVER = 6, MMSYSERR_NOMEM = 7, MIDIERR_NOTREADY = 67;
        const int CALLBACK_FUNCTION = 0x30000, CALLBACK_EVENT = 0x50000;
        const int MIM_CLOSE = 0x3C2, MIM_LONGDATA = 0x3C4, MIM_LONGERROR = 0x3C6;
        const int MHDR_DONE = 1;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct Header
        {
            public IntPtr Data;
            public int Size, Used;
            public IntPtr User;
            public int Flags;
            public IntPtr Next, Reserved;
            public int Offset;
            public IntPtr R1, R2, R3, R4, R5, R6, R7, R8;
        }

        static readonly int HeaderSize = Marshal.SizeOf(typeof(Header));
        static readonly int UsedAt = (int)Marshal.OffsetOf(typeof(Header), "Used");
        static readonly int FlagsAt = (int)Marshal.OffsetOf(typeof(Header), "Flags");

        [StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Unicode)]
        struct InCaps
        {
            public short Maker, Product;
            public int Version;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            public int Support;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Unicode)]
        struct OutCaps
        {
            public short Maker, Product;
            public int Version;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            public short Technology, Voices, Notes, Channels;
            public int Support;
        }

        delegate void MidiInProc(IntPtr port, int what, IntPtr unused, IntPtr buffer, IntPtr time);

        [DllImport("winmm.dll")] static extern int midiInGetNumDevs();
        [DllImport("winmm.dll")] static extern int midiOutGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int midiInGetDevCaps(IntPtr id, out InCaps caps, int size);
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int midiOutGetDevCaps(IntPtr id, out OutCaps caps, int size);

        [DllImport("winmm.dll")] static extern int midiInOpen(out IntPtr port, int id, MidiInProc callback, IntPtr instance, int flags);
        [DllImport("winmm.dll")] static extern int midiInPrepareHeader(IntPtr port, IntPtr buffer, int size);
        [DllImport("winmm.dll")] static extern int midiInAddBuffer(IntPtr port, IntPtr buffer, int size);
        [DllImport("winmm.dll")] static extern int midiInStart(IntPtr port);
        [DllImport("winmm.dll")] static extern int midiInReset(IntPtr port);
        [DllImport("winmm.dll")] static extern int midiInUnprepareHeader(IntPtr port, IntPtr buffer, int size);
        [DllImport("winmm.dll")] static extern int midiInClose(IntPtr port);

        [DllImport("winmm.dll")] static extern int midiOutOpen(out IntPtr port, int id, IntPtr callback, IntPtr instance, int flags);
        [DllImport("winmm.dll")] static extern int midiOutPrepareHeader(IntPtr port, IntPtr buffer, int size);
        [DllImport("winmm.dll")] static extern int midiOutLongMsg(IntPtr port, IntPtr buffer, int size);
        [DllImport("winmm.dll")] static extern int midiOutUnprepareHeader(IntPtr port, IntPtr buffer, int size);
        [DllImport("winmm.dll")] static extern int midiOutReset(IntPtr port);
        [DllImport("winmm.dll")] static extern int midiOutClose(IntPtr port);
    }
}
