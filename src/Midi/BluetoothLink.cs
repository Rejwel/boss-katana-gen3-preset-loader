using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Foundation.Metadata;

namespace KatanaLoader
{
    /// <summary>
    /// The amp with its BT-DUAL adapter, straight from this program and past Windows' own MIDI. Pairing is left for when
    /// the amp insists on it, because a paired adapter is something Windows likes to keep for itself.
    /// </summary>
    sealed class BluetoothLink : Link
    {
        public static readonly Guid MidiService = new Guid("03B80E5A-EDE8-4B33-A751-6CE34EC4C700");
        static readonly Guid MidiPipe = new Guid("7772E5DB-3868-4112-A1A9-F2669D106BF3");

        const int LongestPacket = 64;       // the adapter offers more, but nobody has tried
        const int Patience = 2000;          // ms for one packet to go out

        /// <summary>How many packets go to the log as they are. When something doesn't work, that's what one wants to see.</summary>
        public static int InLog = 40;
        const int Kept = 150;               // and this many of the newest, in case the connection breaks

        readonly object sending = new object();
        readonly Throttle throttle = new Throttle();
        BluetoothLEDevice device;
        GattSession session;
        GattDeviceService service;
        GattCharacteristic pipe;            // no reference, no messages
        IDisposable hurry;
        volatile int room = 20;
        volatile bool wasUp, paired, open;
        int packets;
        readonly Queue<KeyValuePair<DateTime, string>> recent = new Queue<KeyValuePair<DateTime, string>>();

        BluetoothLink(string name) : base(name, true) { }

        public bool Paired { get { return paired; } }

        /// <param name="pair">don't wait for the amp to ask</param>
        /// <exception cref="BluetoothException">didn't work, and why</exception>
        public static async Task<BluetoothLink> Open(FoundAmp amp, bool pair)
        {
            var link = new BluetoothLink(amp.Name);
            try
            {
                await link.Find(amp).ConfigureAwait(false);
                bool ready = false;
                if (!pair)
                {
                    ready = await link.Listen().ConfigureAwait(false) && await Greet(link, 3, 1500).ConfigureAwait(false);
                    pair = !ready && !link.paired;
                }
                if (pair)
                {
                    await link.Pair().ConfigureAwait(false);
                    // Whatever we switched on before doesn't count after pairing
                    ready = await link.Listen().ConfigureAwait(false) && await Greet(link, 3, 1500).ConfigureAwait(false);
                }
                if (!ready) throw new BluetoothException(Refusal.Silent, "connected, but it says nothing");
                link.open = true;
                if (link.device.ConnectionStatus != BluetoothConnectionStatus.Connected) throw link.Refused("hung up");
                return link;
            }
            catch (Exception e)
            {
                link.Dispose();
                if (e is BluetoothException || e is LinkException) throw;
                Log.Write("  " + e.GetType().Name + " " + e.HResult.ToString("X8") + ": " + e.Message);
                throw link.Refused(e.Message);
            }
        }

        async Task Find(FoundAmp amp)
        {
            Log.Write("Bluetooth " + amp.Id + " (" + (amp.AddressType == null ? "address type unknown" : amp.AddressType.ToString()) + ")");
            if (amp.AddressType != null)
                device = await BluetoothLEDevice.FromBluetoothAddressAsync(amp.Address, amp.AddressType.Value).Within(10, "find it").ConfigureAwait(false);
            if (device == null)
                device = await BluetoothLEDevice.FromBluetoothAddressAsync(amp.Address).Within(10, "find it by address alone").ConfigureAwait(false);
            if (device == null) throw new BluetoothException(Refusal.NotThere, "Windows has forgotten this address");

            var pairing = device.DeviceInformation.Pairing;
            paired = pairing.IsPaired;
            wasUp = device.ConnectionStatus == BluetoothConnectionStatus.Connected;
            device.ConnectionStatusChanged += ConnectionChanged;
            Log.Write("  name " + device.Name + ", paired " + paired + ", can pair " + pairing.CanPair + ", " + device.ConnectionStatus);

            session = await GattSession.FromDeviceIdAsync(device.BluetoothDeviceId).Within(10, "session").ConfigureAwait(false);
            session.MaxPduSizeChanged += PacketSizeChanged;
            session.MaintainConnection = session.CanMaintainConnection;
            PacketSizeChanged(session, null);
            try
            {
                if (ApiInformation.IsMethodPresent("Windows.Devices.Bluetooth.BluetoothLEDevice", "RequestPreferredConnectionParameters")) hurry = Hurry(device);
            }
            catch (Exception e) { Log.Write("  asking for a faster connection: " + e.Message); }
        }

        // Windows 11 only. It stands apart so that Windows 10 never gets to see types it doesn't have.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static IDisposable Hurry(BluetoothLEDevice device)
        {
            var request = device.RequestPreferredConnectionParameters(BluetoothLEPreferredConnectionParameters.ThroughputOptimized);
            Log.Write("  asking for a faster connection: " + request.Status);
            return request;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static string Speed(BluetoothLEDevice device)
        {
            try
            {
                var now = device.GetConnectionParameters();
                return "one every " + now.ConnectionInterval * 1.25 + " ms, gives up after " + now.LinkTimeout * 10 + " ms";
            }
            catch (Exception e) { return "speed unknown: " + e.Message; }
        }

        /// <summary>Finds the MIDI pipe and switches on messages from the amp. False when the amp wants to be paired first.</summary>
        async Task<bool> Listen()
        {
            if (pipe == null)
            {
                if (!await FindService().ConfigureAwait(false)) return false;
                var opened = await service.OpenAsync(GattSharingMode.SharedReadAndWrite).Within(10, "open the MIDI service").ConfigureAwait(false);
                Log.Write("  open: " + opened);
                if (opened == GattOpenStatus.AccessDenied && !paired) return false;
                if (opened == GattOpenStatus.SharingViolation || opened == GattOpenStatus.AccessDenied)
                    throw new BluetoothException(Refusal.Taken, "somebody else holds the MIDI service: " + opened);
                if (!await FindPipe().ConfigureAwait(false)) return false;
                pipe.ValueChanged += Arrived;
            }

            var on = await pipe.WriteClientCharacteristicConfigurationDescriptorWithResultAsync(
                GattClientCharacteristicConfigurationDescriptorValue.Notify).Within(15, "switch on messages").ConfigureAwait(false);
            if (!Fine("messages on", on.Status, on.ProtocolError)) return false;

            // Bluetooth MIDI asks for one empty read before the talking starts
            var hello = await pipe.ReadValueAsync(BluetoothCacheMode.Uncached).Within(10, "empty read").ConfigureAwait(false);
            if (hello.Status == GattCommunicationStatus.Success) Log.Write("  read: " + hello.Value.Bytes().Length + " bytes");
            else if (WantsPairing(hello.Status, hello.ProtocolError)) return Fine("read", hello.Status, hello.ProtocolError);
            else Log.Write("  read: " + hello.Status + ", never mind");
            Log.Write("  packets of " + room + " bytes" + (hurry == null ? "" : ", " + Speed(device)));
            return true;
        }

        async Task<bool> FindService()
        {
            GattDeviceServicesResult found = null;
            // This is where the connecting really happens. Windows gives up after 7 seconds, or later when it's busy.
            try { found = await device.GetGattServicesForUuidAsync(MidiService, BluetoothCacheMode.Uncached).Within(20, "ask for the MIDI service").ConfigureAwait(false); }
            catch (TimeoutException) { throw; }
            catch (Exception e) { Log.Write("  the MIDI service: " + e.HResult.ToString("X8") + " " + e.Message); }
            if (found != null && !Fine("the MIDI service", found.Status, found.ProtocolError)) return false;
            if (found == null || found.Services.Count == 0)
            {
                // Some adapters say no when asked by number, and then it's on the full list
                found = await device.GetGattServicesAsync(BluetoothCacheMode.Uncached).Within(20, "list all services").ConfigureAwait(false);
                if (!Fine("all services", found.Status, found.ProtocolError)) return false;
                Log.Write("  it has " + string.Join(", ", found.Services.Select(s => s.Uuid)));
            }
            foreach (var s in found.Services)
            {
                if (service == null && s.Uuid == MidiService) service = s;
                else s.Dispose();
            }
            if (service == null) throw new BluetoothException(Refusal.Silent, "there is no MIDI service in it");
            return true;
        }

        async Task<bool> FindPipe()
        {
            GattCharacteristicsResult found = null;
            try { found = await service.GetCharacteristicsForUuidAsync(MidiPipe, BluetoothCacheMode.Uncached).Within(15, "ask for the pipe").ConfigureAwait(false); }
            catch (TimeoutException) { throw; }
            catch (Exception e) { Log.Write("  the pipe: " + e.HResult.ToString("X8") + " " + e.Message); }
            if (found != null && !Fine("the pipe", found.Status, found.ProtocolError)) return false;
            if (found == null || found.Characteristics.Count == 0)
            {
                found = await service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached).Within(15, "list all pipes").ConfigureAwait(false);
                if (!Fine("all pipes", found.Status, found.ProtocolError)) return false;
                Log.Write("  it has " + string.Join(", ", found.Characteristics.Select(c => c.Uuid)));
            }
            pipe = found.Characteristics.FirstOrDefault(c => c.Uuid == MidiPipe);
            if (pipe == null) throw new BluetoothException(Refusal.Silent, "the MIDI service has no pipe in it");
            Log.Write("  the pipe can: " + pipe.CharacteristicProperties);
            return true;
        }

        /// <summary>Nothing to confirm on the amp, so nobody gets asked.</summary>
        async Task Pair()
        {
            if (paired) return;
            var custom = device.DeviceInformation.Pairing.Custom;
            Windows.Foundation.TypedEventHandler<DeviceInformationCustomPairing, DevicePairingRequestedEventArgs> agree = (s, e) =>
            {
                Log.Write("  the amp asks: " + e.PairingKind);
                e.Accept();
            };
            custom.PairingRequested += agree;
            try
            {
                var result = await custom.PairAsync(DevicePairingKinds.ConfirmOnly, DevicePairingProtectionLevel.Encryption).Within(40, "pair").ConfigureAwait(false);
                Log.Write("  pairing: " + result.Status + ", " + result.ProtectionLevelUsed);
                if (result.Status == DevicePairingResultStatus.ProtectionLevelCouldNotBeMet)
                {
                    result = await custom.PairAsync(DevicePairingKinds.ConfirmOnly, DevicePairingProtectionLevel.None).Within(40, "pair without encryption").ConfigureAwait(false);
                    Log.Write("  pairing: " + result.Status + ", " + result.ProtectionLevelUsed);
                }
                if (result.Status != DevicePairingResultStatus.Paired && result.Status != DevicePairingResultStatus.AlreadyPaired)
                    throw new BluetoothException(Refusal.NoPairing, "pairing: " + result.Status);
                paired = true;
            }
            finally { custom.PairingRequested -= agree; }
        }

        /// <summary>Undoes the pairing and waits until the connection is really over. Windows takes its time with that.</summary>
        public static async Task Forget(FoundAmp amp)
        {
            using (var device = await BluetoothLEDevice.FromBluetoothAddressAsync(amp.Address).Within(10, null).ConfigureAwait(false))
            {
                if (device == null) return;
                var result = await device.DeviceInformation.Pairing.UnpairAsync().Within(20, "forget the pairing").ConfigureAwait(false);
                Log.Write("  pairing: " + result.Status);
                var clock = Stopwatch.StartNew();
                while (device.ConnectionStatus == BluetoothConnectionStatus.Connected && clock.ElapsedMilliseconds < 8000)
                {
                    GC.Collect();
                    await Task.Delay(200).ConfigureAwait(false);
                }
                Log.Write("  " + (device.ConnectionStatus == BluetoothConnectionStatus.Connected ? "still connected" : "hung up") + " after " + clock.ElapsedMilliseconds + " ms");
            }
            await Task.Delay(1000).ConfigureAwait(false);
        }

        public override void Send(byte[] message)
        {
            lock (sending)
            {
                if (Over) throw Nobody();
                throttle.Wait(message.Length);
                foreach (var packet in BlePackets.Split(message, room, Environment.TickCount))
                {
                    Show("> ", packet);
                    string trouble = Write(packet);
                    if (trouble == null) continue;
                    if (!open) throw Refused(trouble);      // still connecting, so there may be another try
                    Lose(trouble);
                    throw Nobody();
                }
            }
        }

        /// <summary>Null when the packet went out, otherwise what went wrong.</summary>
        string Write(byte[] packet)
        {
            try
            {
                var way = pipe.CharacteristicProperties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse)
                    ? GattWriteOption.WriteWithoutResponse : GattWriteOption.WriteWithResponse;
                var result = pipe.WriteValueWithResultAsync(WinRt.Buffer(packet), way).Wait(Patience);
                return result.Status == GattCommunicationStatus.Success ? null : "a packet didn't go out: " + result.Status + " " + result.ProtocolError;
            }
            catch (Exception e) { return "a packet didn't go out: " + e.Message; }
        }

        void Arrived(GattCharacteristic from, GattValueChangedEventArgs e)
        {
            var packet = e.CharacteristicValue.Bytes();
            Show("< ", packet);
            Hear(BlePackets.Open(packet));
        }

        void Show(string way, byte[] packet)
        {
            string line = "  " + way + SysEx.Hex(packet);
            if (Interlocked.Increment(ref packets) <= InLog) Log.Write(line);
            lock (recent)
            {
                recent.Enqueue(new KeyValuePair<DateTime, string>(DateTime.Now, line));
                if (recent.Count > Kept) recent.Dequeue();
            }
        }

        /// <summary>The connection broke. What went on just before is the best hint why.</summary>
        void LastWords()
        {
            lock (recent)
            {
                foreach (var one in recent) Log.Write("  " + one.Key.ToString("HH:mm:ss.fff") + one.Value);
                recent.Clear();
            }
        }

        void PacketSizeChanged(GattSession s, object unused)
        {
            room = Math.Max(20, Math.Min(LongestPacket, s.MaxPduSize - 3));
            Log.Write("  the largest packet is " + s.MaxPduSize + ", so " + room + " bytes for us");
        }

        void ConnectionChanged(BluetoothLEDevice d, object unused)
        {
            bool up = d.ConnectionStatus == BluetoothConnectionStatus.Connected;
            Log.Write("  Bluetooth " + (up ? "connected" : "disconnected"));
            if (up) wasUp = true;
            else if (open)
            {
                LastWords();
                Lose("Bluetooth disconnected");
            }
        }

        /// <summary>
        /// True when the amp agreed, false when it wants to be paired first. Anything else is the end of this try.
        /// </summary>
        bool Fine(string what, GattCommunicationStatus status, byte? error)
        {
            Log.Write("  " + what + ": " + status + (error == null ? "" : ", error " + error.Value.ToString("X2")));
            if (status == GattCommunicationStatus.Success) return true;
            if (!WantsPairing(status, error)) throw Refused(what + ": " + status + " " + error);
            if (paired) throw new BluetoothException(Refusal.Forgotten, what + ": " + status + " " + error + ", though it is paired");
            return false;
        }

        static bool WantsPairing(GattCommunicationStatus status, byte? error)
        {
            // 5 not authenticated, 8 not authorized, C the key is too short, F not encrypted
            return status == GattCommunicationStatus.AccessDenied
                || status == GattCommunicationStatus.ProtocolError && (error == 0x05 || error == 0x08 || error == 0x0C || error == 0x0F);
        }

        /// <summary>It didn't pick up, or it did and then hung up.</summary>
        BluetoothException Refused(string why)
        {
            return new BluetoothException(wasUp ? Refusal.HungUp : Refusal.NotThere, why);
        }

        public override void Dispose()
        {
            if (!Finish()) return;
            // Let a message that is on its way finish first
            bool mine = Monitor.TryEnter(sending, 500);
            try
            {
                Quietly(() => { if (pipe != null) pipe.ValueChanged -= Arrived; });
                Quietly(() => { if (device != null) device.ConnectionStatusChanged -= ConnectionChanged; });
                Quietly(() => { if (session != null) { session.MaxPduSizeChanged -= PacketSizeChanged; session.MaintainConnection = false; session.Dispose(); } });
                Quietly(() => { if (service != null) service.Dispose(); });
                Quietly(() => { if (hurry != null) hurry.Dispose(); });
                Quietly(() => { if (device != null) device.Dispose(); });
                pipe = null;
                service = null;
                session = null;
                device = null;
            }
            finally { if (mine) Monitor.Exit(sending); }
            // Windows hangs up when the last of these objects is really gone. The amp talks to one device at a time,
            // so until then a phone wouldn't get through.
            ThreadPool.QueueUserWorkItem(_ => GC.Collect());
            Log.Write("  Bluetooth closed after " + packets + " packets there and back");
        }

        static void Quietly(Action action)
        {
            try { action(); }
            catch (Exception e) { Log.Write("  closing: " + e.Message); }
        }
    }

    /// <summary>
    /// Windows connects to this amp by itself as soon as it's there, and holds on to it until this is disposed.
    /// </summary>
    sealed class Invitation : IDisposable
    {
        public readonly string Id;
        readonly Action<BluetoothLEDevice> came;
        readonly object gate = new object();
        BluetoothLEDevice device;
        GattSession session;
        bool over;

        /// <param name="came">it's connected now. From any thread</param>
        public Invitation(string id, Action<BluetoothLEDevice> came)
        {
            Id = id;
            this.came = came;
        }

        /// <summary>When it doesn't work, the amp still gets found the usual way. So that only goes to the log.</summary>
        public async Task Send()
        {
            try
            {
                var d = await BluetoothLEDevice.FromBluetoothAddressAsync(Convert.ToUInt64(Id.Substring(4), 16)).Within(10, null).ConfigureAwait(false);
                if (d == null) { Log.Write("Waiting for " + Id + ": Windows doesn't know it"); return; }
                lock (gate)
                {
                    if (over) { d.Dispose(); return; }
                    device = d;
                }
                d.ConnectionStatusChanged += Changed;
                var s = await GattSession.FromDeviceIdAsync(d.BluetoothDeviceId).Within(10, null).ConfigureAwait(false);
                lock (gate)
                {
                    if (over) { s.Dispose(); return; }
                    session = s;
                    s.MaintainConnection = s.CanMaintainConnection;
                }
                Log.Write("Waiting for " + Id + ", now " + d.ConnectionStatus);
                Changed(d, null);
            }
            catch (Exception e) { Log.Write("Waiting for " + Id + ": " + e.GetType().Name + " " + e.Message); }
        }

        void Changed(BluetoothLEDevice d, object unused)
        {
            lock (gate) if (over || d.ConnectionStatus != BluetoothConnectionStatus.Connected) return;
            Log.Write(Id + " came by itself");
            came(d);
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (over) return;
                over = true;
            }
            try
            {
                if (device != null) device.ConnectionStatusChanged -= Changed;
                if (session != null) { session.MaintainConnection = false; session.Dispose(); }
                if (device != null) device.Dispose();
            }
            catch (Exception e) { Log.Write("Waiting for " + Id + ", the end: " + e.Message); }
            session = null;
            device = null;
        }
    }

    enum Refusal
    {
        NotThere,       // nobody picks up
        HungUp,         // picked up and hung up
        NoPairing,      // wants to be paired, and that didn't work
        Taken,          // another program has it, or Windows itself
        Forgotten,      // Windows thinks they are paired, the amp doesn't
        Silent          // connected, but doesn't talk like an amp
    }

    /// <summary>One try over Bluetooth didn't work. For the log and for deciding what to try next, not for the user.</summary>
    sealed class BluetoothException : Exception
    {
        public readonly Refusal Why;

        public BluetoothException(Refusal why, string message) : base(message)
        {
            Why = why;
        }
    }

    /// <summary>
    /// Bluetooth can bring messages faster than the amp takes them, and nobody tells us when some get lost.
    /// So nothing goes faster than on a MIDI cable, 3125 bytes a second, with a short rest after every message.
    /// Amp leaves longer gaps than that by itself, and then nobody waits here.
    /// </summary>
    sealed class Throttle
    {
        public static double BytesPerMs = 3.125;
        public static int Rest = 8;     // ms

        readonly Stopwatch clock = Stopwatch.StartNew();
        double free;                    // when the next message may go

        /// <summary>Waits until the messages before this one are through.</summary>
        public void Wait(int bytes)
        {
            double now = clock.Elapsed.TotalMilliseconds;
            if (free > now) Thread.Sleep((int)Math.Ceiling(free - now));
            free = Math.Max(free, now) + bytes / BytesPerMs + Rest;
        }
    }
}
