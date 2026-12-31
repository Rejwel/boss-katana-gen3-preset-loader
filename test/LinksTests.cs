using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace KatanaLoader
{
    static partial class Tests
    {
        static readonly byte[] KatanaSays = Bytes("F0 7E 10 06 02 41 07 05 00 00 05 00 00 00 F7");

        static void Links()
        {
            Messages();
            DamagedMessages();
            Packets();
            LostPackets();
            WhoIsAnAmp();
            Greeting();
            LogFile();
        }

        static void Messages()
        {
            Same(SysEx.Hex(SysEx.Set(SysEx.EditorMode, 1)), "F0 41 10 01 05 07 12 7F 00 00 01 01 7F F7", "editor mode on");
            Same(SysEx.Hex(SysEx.Ask(SysEx.CurrentSlot, 2)), "F0 41 10 01 05 07 11 00 00 00 00 00 00 00 02 7E F7", "which slot");
            Same(SysEx.Hex(SysEx.Set(SysEx.SelectSlot, 0, 5)), "F0 41 10 01 05 07 12 7F 00 01 00 00 05 7B F7", "go to slot 5");
            Same(SysEx.Hex(SysEx.Ask(SysEx.Patch, SysEx.At(0, 2, 0, 0))), "F0 41 10 01 05 07 11 20 00 00 00 00 02 00 00 5E F7", "the whole sound");

            // The wire has only 7 bits in a byte, so 7F is followed by 01 00
            Same(SysEx.At(0x20, 0, 0, 0x7F) + 1, SysEx.At(0x20, 0, 1, 0), "after 7F");
            Same(SysEx.Hex(SysEx.Set(SysEx.At(0x20, 0, 0x1C, 0) + 200, 1)).Substring(21, 11), "20 00 1D 48", "200 bytes further");
            Same(SysEx.Hex(SysEx.Ask(SysEx.StoredPatch(5), 16)).Substring(21, 11), "20 60 00 00", "slot 5");
            Same(SysEx.Hex(SysEx.Ask(SysEx.StoredPatch(8), 16)).Substring(21, 11), "21 10 00 00", "slot 8");

            var data = SysEx.Read(SysEx.Set(SysEx.At(0x20, 0, 6, 0), 1, 2, 127));
            Same(data.Address, SysEx.At(0x20, 0, 6, 0), "address there and back");
            Same(SysEx.Hex(data.Bytes), "01 02 7F", "bytes there and back");
            Same(data.End, data.Address + 3, "where they end");
            Same(SysEx.ModelFrom(KatanaSays), 5, "a KATANA-50 Gen 3");
        }

        static void DamagedMessages()
        {
            byte[] good = SysEx.Set(SysEx.At(0x20, 0, 6, 0), 10, 20, 30);
            for (int i = 7; i < good.Length - 1; i++)
            {
                var bad = (byte[])good.Clone();
                bad[i] ^= 1;
                Check(SysEx.Read(bad) == null, "byte " + i + " changed on the way and nobody noticed");
            }
            Check(SysEx.Read(good.Take(good.Length - 1).ToArray()) == null, "no end");
            Check(SysEx.Read(good.Where((b, i) => i != 12).ToArray()) == null, "a byte missing");
            Check(SysEx.Read(Bytes("F0 F7")) == null && SysEx.Read(new byte[0]) == null, "hardly anything");
            Check(SysEx.Read(SysEx.Ask(SysEx.Patch, 1)) == null, "a question is not an answer");
            Check(SysEx.Read(KatanaSays) == null, "neither is hello");
            Same(SysEx.ModelFrom(good), -1, "a set is not hello");
            Same(SysEx.ModelFrom(Bytes("F0 7E 00 06 02 41 33 00 00 00 00 00 00 00 F7")), -1, "an older Katana");
        }

        static void Packets()
        {
            // The first byte has the top of the clock, and the bottom stands in front of F0 and F7
            Same(Show(BlePackets.Split(Bytes("F0 01 02 F7"), 20, 0x1234)), "A4 B4 F0 01 02 B4 F7", "a short message");
            Same(Show(BlePackets.Split(Bytes("F0 01 02 03 04 05 F7"), 6, 0)), "80 80 F0 01 02 03 | 80 04 05 80 F7", "in two packets");
            Same(Show(BlePackets.Split(Bytes("F0 01 02 03 F7"), 6, 0)), "80 80 F0 01 02 03 | 80 80 F7", "the end alone");

            foreach (int room in new[] { 20, 64 })
            {
                bool alone = false;
                for (int length = 2; length < 260; length++)
                {
                    var message = Message(length);
                    var packets = BlePackets.Split(message, room, length * 37);
                    alone |= packets.Last().Length == 3;
                    bool fits = packets.All(p => p.Length <= room && (p[0] & 0xC0) == 0x80);
                    if (!fits || !Join(packets).SequenceEqual(message)) Check(false, length + " bytes in packets of " + room);
                }
                Check(alone, "the end never came alone in packets of " + room);
            }

            // The clock takes every value, F0 and F7 as well
            var longest = Message(238);
            for (int time = 0; time < 256; time++)
                if (!Join(BlePackets.Split(longest, 20, time)).SequenceEqual(longest)) Check(false, "the clock at " + time);
            Same(SysEx.Hex(Join(new[] { Bytes("80 F0 F0 01 02"), Bytes("80 03 F7 F7") })), "F0 01 02 03 F7", "a clock that looks like a start and an end");

            Same(SysEx.Hex(Join(new[] { Bytes("80 81 F0 01 82 FE 02"), Bytes("80 F7 FE"), Bytes("80 03 83 F7") })), "F0 01 02 03 F7", "a heartbeat in the middle");
            Same(SysEx.Hex(Join(new[] { Bytes("80 81 F0 01"), Bytes("80 F7 02"), Bytes("80 F7") })), "F0 01 02 F7", "a clock where it isn't needed, none where it is");
            Same(new SysExJoiner().Add(BlePackets.Open(Bytes("80 81 B0 01 40 82 F0 01 82 F7 83 F0 02 83 F7"))).Count, 2, "two messages and a pedal in one packet");
            Same(new SysExJoiner().Add(BlePackets.Open(new byte[0])).Count + new SysExJoiner().Add(BlePackets.Open(Bytes("80"))).Count, 0, "an empty packet");
        }

        static void LostPackets()
        {
            byte[] first = SysEx.Set(SysEx.At(0x20, 0, 0x1C, 0), Enumerable.Range(0, 100).Select(i => (byte)i).ToArray());
            byte[] second = SysEx.Set(SysEx.At(0x20, 0, 6, 0), 1, 2, 3);
            int count = BlePackets.Split(first, 20, 0).Count;
            for (int lost = 0; lost < count; lost++)
            {
                var packets = BlePackets.Split(first, 20, 0);
                packets.RemoveAt(lost);
                var joiner = new SysExJoiner();
                var heard = packets.Concat(BlePackets.Split(second, 20, 0)).SelectMany(p => joiner.Add(BlePackets.Open(p))).Select(SysEx.Read).Where(d => d != null).ToList();
                Check(heard.Count == 1 && heard[0].Bytes.Length == 3, "without packet " + lost + " only the second message is good");
            }

            // On a cable the pieces are plain MIDI, cut anywhere
            var cable = new SysExJoiner();
            var whole = first.Concat(second).Select((b, i) => new { b, i }).GroupBy(x => x.i / 7, x => x.b).SelectMany(g => cable.Add(g)).ToList();
            Check(whole.Count == 2 && whole[0].SequenceEqual(first) && whole[1].SequenceEqual(second), "pieces of 7 bytes from a cable");
        }

        static void WhoIsAnAmp()
        {
            Check(Finder.IsAmp("KATANA 3 MIDI", true) && Finder.IsAmp("KATANA 3 MIDI", false), "the adapter");
            Check(Finder.IsAmp("Katana", true), "a Katana with MIDI under another name");
            Check(!Finder.IsAmp("KATANA 3 Audio", false) && !Finder.IsAmp("KATANA 3 Audio", true), "the music part is not the amp");
            Check(!Finder.IsAmp("KATANA", false) && !Finder.IsAmp("", true) && !Finder.IsAmp("WIDI Master", true), "strangers");
            Same(new FoundAmp { Id = "ble:E7478F030DC4" }.Address, 0xE7478F030DC4ul, "Bluetooth address");
            Same(new FoundAmp { Id = "usb:KATANA3" }.Port, "KATANA3", "USB port");
        }

        static void Greeting()
        {
            Check(Link.Greet(new Echo(KatanaSays), 1, 1000).Result, "a Gen 3 says hello");
            Check(!Link.Greet(new Echo(SysEx.Set(0, 0, 1)), 2, 20).Result, "that was not hello");
            Throws(() => Link.Greet(new Echo(Bytes("F0 7E 00 06 02 41 33 00 00 00 00 00 00 00 F7")), 1, 1000).GetAwaiter().GetResult(), "older Katana");
        }

        /// <summary>Has one answer to everything.</summary>
        sealed class Echo : ILink
        {
            readonly byte[] answer;
            public Echo(byte[] answer) { this.answer = answer; }
            public string Name { get { return "echo"; } }
            public bool Slow { get { return false; } }
            public event Action<byte[]> Received;
            public event Action<string> Lost { add { } remove { } }
            public void Send(byte[] message) { Received(answer); }
            public void Dispose() { }
        }

        static void LogFile()
        {
            string before = Log.File, file = Path.Combine(Path.GetTempPath(), "katana-log-" + Guid.NewGuid().ToString("N"), "log.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            try
            {
                Log.File = null;
                Log.Write("said early");
                Log.File = file;
                Check(File.ReadAllText(file).Contains("said early"), "lines from before the file was known");

                File.WriteAllLines(file, Enumerable.Range(1, 2998).Select(i => "old " + i));
                Log.File = file;
                for (int i = 1; i <= 5; i++) Log.Write("new " + i);
                var lines = File.ReadAllLines(file);
                Check(lines.Length <= 2005 && lines.Last().EndsWith("new 5") && !lines.Contains("old 1"), "the log stays short: " + lines.Length + " lines");

                Log.File = Path.Combine(Path.GetDirectoryName(file), "no such folder", "log.txt");
                Log.Write("nowhere to go, but no harm done");
            }
            finally
            {
                Log.File = before;
                Directory.Delete(Path.GetDirectoryName(file), true);
            }
        }

        static byte[] Bytes(string hex)
        {
            return hex.Split(' ').Select(h => Convert.ToByte(h, 16)).ToArray();
        }

        static string Show(IEnumerable<byte[]> packets)
        {
            return string.Join(" | ", packets.Select(SysEx.Hex));
        }

        static byte[] Message(int length)
        {
            var m = Enumerable.Range(0, length).Select(i => (byte)(i % 128)).ToArray();
            m[0] = 0xF0;
            m[length - 1] = 0xF7;
            return m;
        }

        /// <summary>The one message in these packets, or nothing when there isn't exactly one.</summary>
        static byte[] Join(IEnumerable<byte[]> packets)
        {
            var joiner = new SysExJoiner();
            var whole = packets.SelectMany(p => joiner.Add(BlePackets.Open(p))).ToList();
            return whole.Count == 1 ? whole[0] : new byte[0];
        }
    }
}
