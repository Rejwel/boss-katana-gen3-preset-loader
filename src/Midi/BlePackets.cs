using System.Collections.Generic;

namespace KatanaLoader
{
    /// <summary>
    /// MIDI over Bluetooth travels in small packets. Each starts with a header byte that holds the top of a clock,
    /// and the bottom of that clock stands in front of every status byte, so also in front of F0 and F7.
    /// The middle of a long message is just the header and the next bytes.
    /// </summary>
    static class BlePackets
    {
        /// <param name="room">how many bytes fit in one packet</param>
        /// <param name="time">milliseconds, only the lowest 13 bits travel</param>
        public static List<byte[]> Split(byte[] message, int room, int time)
        {
            byte header = (byte)(0x80 | time >> 7 & 0x3F), clock = (byte)(0x80 | time & 0x7F);
            var packets = new List<byte[]>();
            var packet = new List<byte> { header, clock };
            foreach (byte b in message)
            {
                bool end = b == 0xF7;
                if (packet.Count + (end ? 2 : 1) > room)
                {
                    packets.Add(packet.ToArray());
                    packet = new List<byte> { header };
                }
                if (end) packet.Add(clock);
                packet.Add(b);
            }
            packets.Add(packet.ToArray());
            return packets;
        }

        /// <summary>The MIDI bytes from a packet, without the header and the clock.</summary>
        public static IEnumerable<byte> Open(byte[] packet)
        {
            for (int i = 1; i < packet.Length; i++)
            {
                byte b = packet[i];
                bool more = i + 1 < packet.Length;
                // The clock takes any value from 80 to FF, so once in a while it looks just like F0 or F7.
                // Two high bytes in a row are always the clock and then the real thing.
                if (b >= 0x80 && more && packet[i + 1] >= 0x80) b = packet[++i];
                else if (b == 0xF7 && more) continue;       // nothing can follow an end, so it's the clock again
                yield return b;
            }
        }
    }

    /// <summary>Puts SysEx messages back together, whatever pieces they come in.</summary>
    sealed class SysExJoiner
    {
        List<byte> message;     // null between messages

        /// <summary>Takes the next piece and gives back the messages that are whole now.</summary>
        public List<byte[]> Add(IEnumerable<byte> piece)
        {
            var whole = new List<byte[]>();
            foreach (byte b in piece)
            {
                // A new start in the middle means that a piece got lost. What we have is useless then.
                if (b == 0xF0) message = new List<byte>();
                if (message == null) continue;
                // Other high bytes are things like "I'm still here", which may come in the middle of a message
                if (b < 0x80 || b == 0xF0 || b == 0xF7) message.Add(b);
                if (b != 0xF7) continue;
                whole.Add(message.ToArray());
                message = null;
            }
            return whole;
        }
    }
}
