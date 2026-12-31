using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Midi;

namespace KatanaLoader
{
    /// <summary>
    /// The amp through Windows' own MIDI ports. Once the adapter is paired, Windows may keep it for itself,
    /// and then this is the only way in.
    /// </summary>
    sealed class WindowsMidiLink : Link
    {
        readonly object sending = new object();
        readonly Throttle throttle = new Throttle();
        readonly MidiInPort input;
        readonly IMidiOutPort output;
        readonly BluetoothLEDevice device;      // just to hear when it goes away

        WindowsMidiLink(string name, MidiInPort input, IMidiOutPort output, BluetoothLEDevice device) : base(name, true)
        {
            this.input = input;
            this.output = output;
            this.device = device;
            input.MessageReceived += Arrived;
            if (device != null) device.ConnectionStatusChanged += ConnectionChanged;
        }

        /// <param name="seconds">how long to wait for the ports, because after pairing Windows needs a moment to make them</param>
        /// <returns>null when there are no ports or nobody answers</returns>
        public static async Task<WindowsMidiLink> Open(FoundAmp amp, int seconds)
        {
            MidiInPort input = null;
            IMidiOutPort output = null;
            BluetoothLEDevice device = null;
            for (int i = 0; ; i++)
            {
                var from = await Find("in", MidiInPort.GetDeviceSelector()).ConfigureAwait(false);
                var to = await Find("out", MidiOutPort.GetDeviceSelector()).ConfigureAwait(false);
                if (from != null && to != null)
                {
                    input = await MidiInPort.FromIdAsync(from.Id).Within(10, "open the input").ConfigureAwait(false);
                    output = await MidiOutPort.FromIdAsync(to.Id).Within(10, "open the output").ConfigureAwait(false);
                    break;
                }
                if (i >= seconds) return null;
                await Task.Delay(1000).ConfigureAwait(false);
            }
            // Windows gives null instead of a port that it can't open
            Log.Write("  input " + (input == null ? "no" : "open") + ", output " + (output == null ? "no" : "open"));
            if (input != null && output != null)
            {
                device = await BluetoothLEDevice.FromBluetoothAddressAsync(amp.Address).Within(10, "find it").ConfigureAwait(false);
                var link = new WindowsMidiLink(amp.Name, input, output, device);
                bool ready = false;
                try { ready = await Greet(link, 3, 1500).ConfigureAwait(false); }
                finally { if (!ready) link.Dispose(); }
                return ready ? link : null;
            }
            if (input != null) input.Dispose();
            if (output != null) output.Dispose();
            return null;
        }

        static async Task<DeviceInformation> Find(string way, string selector)
        {
            var all = await DeviceInformation.FindAllAsync(selector).Within(10, null).ConfigureAwait(false);
            Log.Write("  Windows MIDI " + way + ": " + (all.Count == 0 ? "nothing" : string.Join(", ", all.Select(d => d.Name))));
            // The same amp may hang on a cable as well, so Bluetooth first
            return all.Where(d => d.Name.IndexOf("KATANA", StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(d => d.Name.IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) < 0).FirstOrDefault();
        }

        public override void Send(byte[] message)
        {
            lock (sending)
            {
                if (Over) throw Nobody();
                throttle.Wait(message.Length);
                try { output.SendBuffer(WinRt.Buffer(message)); }
                catch (Exception e)
                {
                    Lose("a message didn't go out: " + e.Message);
                    throw Nobody();
                }
            }
        }

        void Arrived(MidiInPort from, MidiMessageReceivedEventArgs e)
        {
            // Long ones may come in parts
            if (e.Message.Type == MidiMessageType.SystemExclusive || e.Message.Type == MidiMessageType.EndSystemExclusive) Hear(e.Message.RawData.Bytes());
        }

        void ConnectionChanged(BluetoothLEDevice d, object unused)
        {
            if (d.ConnectionStatus != BluetoothConnectionStatus.Connected) Lose("Bluetooth disconnected");
        }

        public override void Dispose()
        {
            if (!Finish()) return;
            foreach (var close in new Action[]
            {
                () => input.MessageReceived -= Arrived,
                input.Dispose,
                output.Dispose,
                () => { if (device != null) device.ConnectionStatusChanged -= ConnectionChanged; },
                () => { if (device != null) device.Dispose(); }
            })
            {
                try { close(); }
                catch (Exception e) { Log.Write("  closing: " + e.Message); }
            }
        }
    }
}
