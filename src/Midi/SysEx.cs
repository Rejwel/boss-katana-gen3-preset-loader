using System;
using System.Linq;

namespace KatanaLoader
{
    /// <summary>A way to reach the amp: USB, Bluetooth or the pretend amp.</summary>
    interface ILink : IDisposable
    {
        string Name { get; }
        /// <summary>Bluetooth. Send as little as possible and read in small pieces.</summary>
        bool Slow { get; }
        /// <summary>One whole SysEx message, F0 to F7. Comes on whatever thread the driver likes.</summary>
        event Action<byte[]> Received;
        /// <summary>The amp went away. The text says how, for the log.</summary>
        event Action<string> Lost;
        /// <summary>Returns when the message is on its way. Throws if there is nobody to send it to.</summary>
        void Send(byte[] message);
    }

    /// <summary>What the amp said: some bytes and where they belong.</summary>
    sealed class Data
    {
        public int Address;
        public byte[] Bytes;
        public int End { get { return Address + Bytes.Length; } }
    }

    /// <summary>
    /// Roland's messages. "Set" puts bytes at an address, "ask" requests them, and the amp answers with a "set".
    /// Addresses go over the wire as four 7-bit bytes; here they are plain numbers, so adding just works.
    /// </summary>
    static class SysEx
    {
        public static readonly int CurrentSlot = At(0, 0, 0, 0);    // two bytes, the second is the slot
        public static readonly int Patch = At(0x20, 0, 0, 0);       // the sound that plays now
        public static readonly int EditorLevel = At(0x7F, 0, 0, 0);
        public static readonly int EditorMode = At(0x7F, 0, 0, 1);  // 1: the amp tells us about its knobs
        public static readonly int SelectSlot = At(0x7F, 0, 1, 0);
        public static readonly int StoreSlot = At(0x7F, 0, 1, 4);   // keeps the current sound in a slot

        /// <summary>Where a slot is kept. 0 is the panel, 1-4 are bank A, 5-8 bank B.</summary>
        public static int StoredPatch(int slot)
        {
            return At(0x20, 0x10, 0, 0) + slot * At(0, 0x10, 0, 0);
        }

        public static int At(int a, int b, int c, int d)
        {
            return a << 21 | b << 14 | c << 7 | d;
        }

        public static readonly byte[] WhoAreYou = { 0xF0, 0x7E, 0x7F, 0x06, 0x01, 0xF7 };

        /// <summary>The model number from the answer to WhoAreYou, or -1 when the message is something else.</summary>
        public static int ModelFrom(byte[] m)
        {
            bool answer = m.Length >= 15 && m[1] == 0x7E && m[3] == 0x06 && m[4] == 0x02 && m[5] == 0x41 && m[6] == 0x07 && m[7] == 0x05;
            return answer ? m[10] : -1;
        }

        public static byte[] Set(int address, params byte[] data)
        {
            return Message(0x12, address, data);
        }

        public static byte[] Ask(int address, int size)
        {
            return Message(0x11, address, Split(size));
        }

        /// <summary>Null when the message is not a "set" from a Katana Gen 3 or got damaged on the way.</summary>
        public static Data Read(byte[] m)
        {
            if (m.Length < 14 || m[0] != 0xF0 || m[1] != 0x41 || m[3] != 0x01 || m[4] != 0x05 || m[5] != 0x07 || m[6] != 0x12) return null;
            if (m[m.Length - 1] != 0xF7 || m.Skip(7).Take(m.Length - 8).Sum(b => b) % 128 != 0) return null;
            return new Data { Address = At(m[7], m[8], m[9], m[10]), Bytes = m.Skip(11).Take(m.Length - 13).ToArray() };
        }

        static byte[] Message(byte command, int address, byte[] body)
        {
            var m = new byte[13 + body.Length];
            new byte[] { 0xF0, 0x41, 0x10, 0x01, 0x05, 0x07, command }.CopyTo(m, 0);
            Split(address).CopyTo(m, 7);
            body.CopyTo(m, 11);
            int sum = m.Skip(7).Sum(b => b);
            m[m.Length - 2] = (byte)((128 - sum % 128) % 128);
            m[m.Length - 1] = 0xF7;
            return m;
        }

        static byte[] Split(int n)
        {
            return new[] { (byte)(n >> 21 & 127), (byte)(n >> 14 & 127), (byte)(n >> 7 & 127), (byte)(n & 127) };
        }

        public static string Hex(byte[] m)
        {
            return BitConverter.ToString(m).Replace('-', ' ');
        }
    }
}
