using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Enumeration;
using Windows.Devices.Midi;

namespace KatanaLoader
{
    /// <summary>
    /// Finds the amp, reads from it and writes down everything on the way, for the day a connection doesn't work.
    /// Nothing in the amp gets changed or saved. The only thing it sends besides questions is "tell me about your knobs",
    /// and at the end it puts that back.
    ///
    ///   build.ps1 -Tool tools\Probe.cs
    ///   out\probe.exe [seconds to look] [usb | bluetooth]
    /// </summary>
    static class Probe
    {
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static readonly List<string> summary = new List<string>();
        static readonly List<Heard> heard = new List<Heard>();      // since the last question
        static ILink link;

        sealed class Heard
        {
            public double Ms;
            public byte[] Message;
            public Data Data;       // null when it's broken or something else
        }

        static int Main(string[] arguments)
        {
            Console.OutputEncoding = Encoding.UTF8;
            Text.Polish = false;
            string file = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "probe.txt");
            File.Delete(file);
            Log.File = file;
            Log.Written += line => Console.WriteLine(line.Substring(11));       // everybody knows what day it is
            BluetoothLink.InLog = 400;

            int seconds = arguments.Select(a => { int n; return int.TryParse(a, out n) ? n : 0; }).FirstOrDefault(n => n > 0);
            var amps = new List<FoundAmp>();
            Step("this computer", Computer);
            using (var finder = new Finder())
            {
                Step("looking for an amp", () => amps = Look(finder, seconds > 0 ? seconds : 10, arguments));
                foreach (var amp in amps)
                {
                    string way = amp.Bluetooth ? "Bluetooth: " : "USB: ";
                    Step(way + "connecting", () => Connect(finder, amp));
                    if (link == null) continue;
                    Talk(way);
                    Close();
                    Step(way + "connecting again", () => Connect(finder, amp));
                    Close();
                }
            }

            Log.Write("");
            Log.Write("---- in short");
            foreach (var line in summary) Log.Write(line);
            Console.WriteLine("\nAll of it is also in " + file);
            return summary.Any(s => s.StartsWith("NO")) ? 1 : 0;
        }

        /// <summary>One thing at a time. When it fails, the rest still gets its chance.</summary>
        static void Step(string name, Action action)
        {
            Log.Write("");
            Log.Write("---- " + name);
            var time = Stopwatch.StartNew();
            string trouble = "";
            try { action(); }
            catch (Exception e)
            {
                trouble = ": " + e.Message;
                Log.Write(e is LinkException ? "NO: " + e.Message : e.ToString());
            }
            summary.Add((trouble == "" ? "ok  " : "NO  ") + name + ", " + time.ElapsedMilliseconds + " ms" + trouble);
        }

        // ---- before there is an amp ----

        static void Computer()
        {
            using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                Log.Write("Windows " + key.GetValue("DisplayVersion") + ", build " + key.GetValue("CurrentBuildNumber") + "." + key.GetValue("UBR") + ", " + IntPtr.Size * 8 + "-bit");

            Log.Write("MIDI inputs: " + List(UsbLink.Inputs()));
            Log.Write("MIDI outputs: " + List(UsbLink.Outputs()));
            Log.Write("newer MIDI inputs: " + List(Names(MidiInPort.GetDeviceSelector())));
            Log.Write("newer MIDI outputs: " + List(Names(MidiOutPort.GetDeviceSelector())));

            var adapter = BluetoothAdapter.GetDefaultAsync().Within(10, null).Result;
            if (adapter == null) Log.Write("Bluetooth: none");
            else
            {
                var radio = adapter.GetRadioAsync().Within(10, null).Result;
                Log.Write("Bluetooth: " + (radio == null ? "no radio" : radio.State.ToString()) + ", low energy " + adapter.IsLowEnergySupported + ", can call others " + adapter.IsCentralRoleSupported);
            }
            Log.Write("paired: " + List(Names(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)).Concat(Names(BluetoothDevice.GetDeviceSelectorFromPairingState(true))).Where(IsOurs)));

            var devices = DeviceInformation.FindAllAsync("System.Devices.Present:=System.StructuredQueryType.Boolean#True",
                new[] { "System.Devices.DeviceInstanceId", "System.Devices.DeviceHasProblem" }, DeviceInformationKind.Device).Within(20, null).Result;
            Log.Write("BOSS and Roland devices: " + List(devices.Where(d => IsOurs(d.Name) || Property(d, "DeviceInstanceId").Contains("VID_0582"))
                .Select(d => d.Name + " [" + Property(d, "DeviceInstanceId") + "]" + (Property(d, "DeviceHasProblem") == "True" ? " HAS A PROBLEM, maybe no driver" : ""))));
        }

        static List<string> Names(string selector)
        {
            return DeviceInformation.FindAllAsync(selector).Within(10, null).Result.Select(d => d.Name).ToList();
        }

        static bool IsOurs(string name)
        {
            return new[] { "KATANA", "BOSS", "Roland" }.Any(w => name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        static string Property(DeviceInformation d, string name)
        {
            object value;
            return d.Properties.TryGetValue("System.Devices." + name, out value) && value != null ? value.ToString() : "";
        }

        static string List(IEnumerable<string> names)
        {
            string all = string.Join(", ", names);
            return all == "" ? "none" : all;
        }

        static List<FoundAmp> Look(Finder finder, int seconds, string[] ways)
        {
            // All the names in the air, in case the amp goes by one that we don't expect
            var names = new SortedSet<string>();
            var ears = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
            ears.Received += (s, e) => { lock (names) names.Add(e.Advertisement.LocalName); };
            try { ears.Start(); }
            catch (Exception e) { Log.Write("no Bluetooth scan: " + e.Message); }

            Log.Write("for " + seconds + " s at most");
            // five seconds even when it's here at once, there may be a cable as well
            for (var time = Stopwatch.StartNew(); time.Elapsed.TotalSeconds < (finder.Amps.Count > 0 ? 5 : seconds); ) Thread.Sleep(100);
            if (ears.Status == BluetoothLEAdvertisementWatcherStatus.Started) ears.Stop();

            var amps = finder.Amps.Where(a => !ways.Contains(a.Bluetooth ? "usb" : "bluetooth")).ToList();
            if (amps.Count > 0) return amps;
            lock (names) Log.Write("names in the air: " + List(names.Where(n => n != "")));
            throw new LinkException("no amp around." + (finder.Trouble == "" ? "" : " " + finder.Trouble));
        }

        // ---- with an amp ----

        static void Connect(Finder finder, FoundAmp amp)
        {
            link = finder.Connect(amp).GetAwaiter().GetResult();
            link.Lost += why => Log.Write("!!! LOST: " + why);
            link.Received += m => { lock (heard) heard.Add(new Heard { Ms = clock.Elapsed.TotalMilliseconds, Message = m, Data = SysEx.Read(m) }); };
        }

        static void Close()
        {
            if (link != null) link.Dispose();
            link = null;
        }

        static void Talk(string way)
        {
            byte mode = 0;
            Step(way + "model", () =>
            {
                Clear();
                link.Send(SysEx.WhoAreYou);
                Wait(h => SysEx.ModelFrom(h.Message) >= 0, all => all.Count > 0);
                lock (heard) foreach (var h in heard) Log.Write("model " + SysEx.ModelFrom(h.Message) + ", and a KATANA-50 is 5");
            });
            Step(way + "news from the amp on", () =>
            {
                Log.Write("level " + Whole(SysEx.EditorLevel, 1)[0]);
                mode = Whole(SysEx.EditorMode, 1)[0];
                link.Send(SysEx.Set(SysEx.EditorMode, 1));
                Log.Write("it was " + mode + ", now it's " + Whole(SysEx.EditorMode, 1)[0]);
            });
            Step(way + "current slot", () => Log.Write("slot " + SysEx.Hex(Whole(SysEx.CurrentSlot, 2))));
            Step(way + "names", () =>
            {
                Log.Write("now: " + Name(SysEx.Patch));
                // A KATANA-50 has 1, 2, 5 and 6, so for the others silence is fine. 0 is the panel.
                for (int slot = 0; slot <= 8; slot++) Log.Write(slot + ": " + Name(SysEx.StoredPatch(slot)));
            });
            foreach (string name in new[] { "AMP", "FX_DETAIL(1)" })
            {
                var block = Layout.Find(name);
                Step(way + "block " + name + ", " + block.Size + " bytes", () => Log.Write(SysEx.Hex(Whole(SysEx.Patch + block.Address, block.Size))));
            }
            // The BT-DUAL hangs on long answers and on whole channels, so those only on a cable
            if (!link.Slow) Step(way + "the whole sound in one go", () => InOneGo(SysEx.Patch));
            Step(way + "the whole sound block by block", () => BlockByBlock(SysEx.Patch));
            // Saving looks at a channel first, so it has to show everything it keeps
            if (!link.Slow) Step(way + "all that channel 1 keeps", () => InOneGo(SysEx.StoredPatch(1)));

            // How fast does the adapter take it? Questions only, so the amp stays as it is. Each one lost is an answer missing.
            double speed = Throttle.BytesPerMs;
            int rest = Throttle.Rest;
            // The first one is what the program does, the rest is to see how much room there is
            foreach (var pace in link.Slow ? new[] { new[] { speed, 20 }, new[] { speed, rest }, new[] { speed, 0 }, new[] { speed * 2, 0 } } : new[] { new[] { speed, rest } })
            {
                Throttle.BytesPerMs = pace[0];
                Throttle.Rest = (int)pace[1];
                Step(way + "60 questions" + (link.Slow ? ", " + pace[0].ToString(CultureInfo.InvariantCulture) + " bytes a ms and " + pace[1] + " ms of rest" : ""), Burst);
            }
            Throttle.BytesPerMs = speed;
            Throttle.Rest = rest;

            Step(way + "what the amp says by itself", () =>
            {
                Log.Write(">>>> Turn a knob on the amp, then press a channel button. You have 10 seconds. <<<<");
                Clear();
                Thread.Sleep(10000);
                lock (heard) foreach (var h in heard) Log.Write("  " + SysEx.Hex(h.Message));
                Log.Write(heard.Count + " messages");
            });
            Step(way + "news from the amp as before", () =>
            {
                link.Send(SysEx.Set(SysEx.EditorMode, mode));
                Log.Write("now it's " + Whole(SysEx.EditorMode, 1)[0]);
            });
        }

        /// <summary>Asks and waits until all of it is here, or until nothing more comes.</summary>
        static List<Data> Ask(int address, int size)
        {
            Clear();
            link.Send(SysEx.Ask(address, size));
            Func<Heard, bool> answer = h => h.Data != null && h.Data.Address >= address && h.Data.End <= address + size;
            Wait(answer, all => all.Sum(h => h.Data.Bytes.Length) >= size);
            lock (heard) return heard.Where(answer).Select(h => h.Data).ToList();
        }

        /// <summary>The same, and says how it went.</summary>
        static byte[] Whole(int address, int size)
        {
            double start = clock.Elapsed.TotalMilliseconds;
            var answers = Ask(address, size);
            var bytes = answers.OrderBy(d => d.Address).SelectMany(d => d.Bytes).ToArray();
            lock (heard)
            {
                Log.Write("  " + address.ToString("X7") + ": " + bytes.Length + " of " + size + " bytes in " + answers.Count + " messages"
                    + (heard.Count == 0 ? "" : ", from " + (int)(heard[0].Ms - start) + " to " + (int)(Last() - start) + " ms"));
                foreach (var other in heard.Where(h => !answers.Contains(h.Data))) Log.Write("  and " + SysEx.Hex(other.Message));
            }
            if (bytes.Length != size) throw new LinkException(bytes.Length + " of " + size + " bytes");
            return bytes;
        }

        static string Name(int address)
        {
            var bytes = Ask(address, 16).SelectMany(d => d.Bytes).ToArray();
            return bytes.Length == 0 ? "silence" : "\"" + Encoding.ASCII.GetString(bytes) + "\"";
        }

        static void InOneGo(int start) { Sound(start, () => link.Send(SysEx.Ask(start, SysEx.At(0, 2, 0, 0)))); }

        static void BlockByBlock(int start) { Sound(start, () => { foreach (var block in Layout.Blocks) Ask(start + block.Address, block.Size); }); }

        /// <summary>A sound comes as one message for each block. Tells which ones are missing.</summary>
        static void Sound(int from, Action ask)
        {
            var all = new List<Heard>();
            Action<byte[]> keep = m => { lock (all) all.Add(new Heard { Ms = clock.Elapsed.TotalMilliseconds, Message = m, Data = SysEx.Read(m) }); };
            double start = Clear();
            link.Received += keep;
            ask();
            Wait(h => h.Data != null, _ => false);
            link.Received -= keep;

            var got = new HashSet<int>(all.Where(h => h.Data != null).SelectMany(h => Enumerable.Range(h.Data.Address, h.Data.Bytes.Length)));
            Log.Write(all.Count + " messages, " + got.Count + " of " + Layout.Size + " bytes" + (all.Count == 0 ? "" : ", from " + (int)(all[0].Ms - start) + " to " + (int)(all.Last().Ms - start) + " ms"));
            foreach (var h in all.Where(h => h.Data == null)) Log.Write("  broken: " + SysEx.Hex(h.Message));
            var missing = Layout.Blocks.Where(b => Enumerable.Range(from + b.Address, b.Size).Any(a => !got.Contains(a))).Select(b => b.Name).ToList();
            if (missing.Count > 0) throw new LinkException(missing.Count + " blocks are missing: " + List(missing));
        }

        static void Burst()
        {
            const int count = 60;
            int address = SysEx.Patch + Layout.Find("AMP").Address;
            double start = Clear();
            for (int i = 0; i < count; i++) link.Send(SysEx.Ask(address + i % 10, 1));
            double sent = clock.Elapsed.TotalMilliseconds;
            Wait(h => h.Data != null, all => all.Count >= count);
            lock (heard)
            {
                int good = heard.Count(h => h.Data != null);
                Log.Write(good + " answers, all questions out after " + (int)(sent - start) + " ms, the last answer after " + (int)(Last() - start) + " ms");
                if (good < count) throw new LinkException(count - good + " got lost");
            }
        }

        static double Clear()
        {
            lock (heard) heard.Clear();
            return clock.Elapsed.TotalMilliseconds;
        }

        static double Last()
        {
            lock (heard) return heard.Count == 0 ? 0 : heard[heard.Count - 1].Ms;
        }

        /// <summary>Until enough of the right messages are here, or none has come for a while, so none will.</summary>
        static void Wait(Func<Heard, bool> right, Func<List<Heard>, bool> enough)
        {
            for (double start = clock.Elapsed.TotalMilliseconds; ; Thread.Sleep(1))
            {
                List<Heard> all;
                lock (heard) all = heard.Where(right).ToList();
                double now = clock.Elapsed.TotalMilliseconds, last = all.Count == 0 ? start : Math.Max(start, all[all.Count - 1].Ms);
                // Somebody who keeps turning a knob could make this last forever
                if (enough(all) || now - last > (link.Slow ? 1000 : 400) || now - start > 15000) return;
            }
        }
    }
}
