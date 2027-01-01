using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Windows.Foundation.Metadata;

namespace KatanaLoader
{
    /// <summary>An amp that is there right now.</summary>
    sealed class FoundAmp
    {
        public string Id;                           // "usb:KATANA3" or "ble:E7478F030DC4". Never changes, so it can be remembered
        public string Name;
        public bool Bluetooth;
        public BluetoothAddressType? AddressType;   // null when Windows is too old to say

        public string Port { get { return Id.Substring(4); } }
        public ulong Address { get { return Convert.ToUInt64(Id.Substring(4), 16); } }
    }

    /// <summary>Keeps looking for amps on USB and Bluetooth, and connects to one.</summary>
    sealed class Finder : IDisposable
    {
        const int EveryMs = 2000;
        const int GoneAfterMs = 6000;       // a Bluetooth amp that says nothing for this long is off, or a phone has it
        const int TakenWithinMs = 3000;     // here for no longer than this: that was a phone, they call at once

        readonly object gate = new object();
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Dictionary<ulong, Sighting> sightings = new Dictionary<ulong, Sighting>();
        readonly Dictionary<ulong, int> hangUps = new Dictionary<ulong, int>();
        readonly SemaphoreSlim wake = new SemaphoreSlim(0);
        List<string> ports = new List<string>();
        BluetoothLEAdvertisementWatcher watcher;
        Radio radio = Radio.Works;
        int withoutDriver;
        bool taken;                         // the last amp we heard went quiet right after it was switched on
        bool broke;                         // the connection broke and nobody has heard the amp since
        volatile bool paused, closed;
        volatile Link current;              // the one we gave out last
        volatile string expected;
        Invitation invitation;
        int connecting;

        IList<FoundAmp> amps = new FoundAmp[0];
        string trouble = "";

        enum Radio { Works, Off, Missing }

        sealed class Sighting
        {
            public string Name = "";
            public bool Midi;
            public bool Up;                 // Windows is connected to it, so it says nothing in the air
            public bool Called;             // we tried to connect, and there is no listening in the meantime
            public long First, Seen;
            public BluetoothAddressType? AddressType;
        }

        /// <summary>Starts looking at once.</summary>
        public Finder()
        {
            Task.Run((Func<Task>)Look);
        }

        /// <summary>USB first, because it's faster. A new list every time something changes.</summary>
        public IList<FoundAmp> Amps { get { lock (gate) return amps; } }

        /// <summary>Why there may be nothing to see, for the user. Empty when all is well.</summary>
        public string Trouble { get { lock (gate) return trouble; } }

        /// <summary>
        /// The Bluetooth amp we wait for, null when somebody else may have it. Windows then connects to it by itself the
        /// moment it's switched on. Phones do the same, and whoever calls only after hearing the amp comes second.
        /// </summary>
        public string Expected
        {
            get { return expected; }
            set
            {
                expected = value != null && value.StartsWith("ble:") ? value : null;
                wake.Release();
            }
        }

        /// <summary>From any thread. The first look may be over before you subscribe, so look at Amps too.</summary>
        public event Action Changed;

        /// <summary>
        /// Bluetooth is bad at doing two things at once, so no looking around while an amp is connected.
        /// It also rests by itself as long as the link it gave out is alive.
        /// </summary>
        public void Pause()
        {
            paused = true;
            wake.Release();
        }

        /// <summary>Starts from nothing, because the amp may have been switched off in the meantime.</summary>
        public void Resume()
        {
            var seen = UsbLink.Ports();
            lock (gate)
            {
                ports = seen;
                sightings.Clear();
            }
            Refresh();
            paused = false;
            wake.Release();
        }

        public void Dispose()
        {
            closed = true;
            wake.Release();
        }

        bool Resting { get { return paused || connecting > 0 || current != null && !current.Over; } }

        async Task Look()
        {
            string last = null;
            for (int round = 0; !closed; round++)
            {
                try
                {
                    if (Resting)
                    {
                        StopScan();
                        if (connecting == 0) Uninvite();    // the link holds on to the amp by itself
                    }
                    else
                    {
                        var seen = UsbLink.Ports();
                        lock (gate) ports = seen;
                        Refresh();      // whatever happens with Bluetooth, the cable is known
                        withoutDriver = seen.Count == 0 && await DriverIsMissing().ConfigureAwait(false) ? withoutDriver + 1 : 0;
                        if (round % 3 == 0 || watcher == null) await LookAtRadio().ConfigureAwait(false);
                        if (round % 3 == 0 && radio == Radio.Works) await LookAtPaired().ConfigureAwait(false);
                        if (radio == Radio.Works && !Resting) StartScan();
                        else StopScan();
                        if (radio == Radio.Works) await Invite().ConfigureAwait(false);
                        else
                        {
                            Uninvite();
                            lock (gate) sightings.Clear();
                        }
                        Refresh();
                    }
                }
                catch (Exception e)
                {
                    // The same trouble comes back every two seconds. Once in the log is enough.
                    if (e.Message != last) Log.Write("Looking for the amp: " + e.GetType().Name + " " + e.Message);
                    last = e.Message;
                }
                await wake.WaitAsync(EveryMs).ConfigureAwait(false);
            }
            StopScan();
            Uninvite();
        }

        async Task Invite()
        {
            string id = expected;
            var old = invitation;
            if (old == null ? id == null : old.Id == id) return;
            Uninvite();
            if (id == null) return;
            var fresh = new Invitation(id, d => { Up(d); Refresh(); });
            invitation = fresh;
            await fresh.Send().ConfigureAwait(false);
            if (Resting || expected != id) Uninvite();
        }

        void Uninvite()
        {
            var old = Interlocked.Exchange(ref invitation, null);
            if (old != null) old.Dispose();
        }

        /// <summary>Windows is connected to this one.</summary>
        void Up(BluetoothLEDevice device)
        {
            var s = new Sighting { Name = device.Name, Midi = true, Up = true, Seen = clock.ElapsedMilliseconds, AddressType = device.BluetoothAddressType };
            lock (gate) sightings[device.BluetoothAddress] = s;
        }

        void StartScan()
        {
            if (watcher != null) return;
            var w = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
            w.Received += Heard;
            w.Stopped += (s, e) =>
            {
                if (e.Error != BluetoothError.Success) Log.Write("Bluetooth scan stopped: " + e.Error);
                Interlocked.CompareExchange(ref watcher, null, w);
            };
            watcher = w;
            w.Start();
        }

        void StopScan()
        {
            var w = Interlocked.Exchange(ref watcher, null);
            if (w == null) return;
            w.Received -= Heard;
            w.Stop();
        }

        /// <summary>
        /// Somebody around said something over Bluetooth. The name and the MIDI service often come in two separate
        /// packets, so remember both for each address.
        /// </summary>
        void Heard(BluetoothLEAdvertisementWatcher from, BluetoothLEAdvertisementReceivedEventArgs e)
        {
            string name = e.Advertisement.LocalName ?? "";
            bool midi = e.Advertisement.ServiceUuids.Contains(BluetoothLink.MidiService);
            lock (gate)
            {
                Sighting s;
                if (!sightings.TryGetValue(e.BluetoothAddress, out s))
                {
                    if (!midi && !IsKatana(name)) return;       // headphones, watches, fridges
                    sightings[e.BluetoothAddress] = s = new Sighting { First = clock.ElapsedMilliseconds };
                    Log.Write("Bluetooth: " + e.BluetoothAddress.ToString("X12") + " \"" + name + "\"" + (midi ? ", MIDI" : "") + ", " + e.RawSignalStrengthInDBm + " dBm");
                }
                if (name != "") s.Name = name;
                s.Midi |= midi;
                s.Seen = clock.ElapsedMilliseconds;
                if (s.AddressType == null && KnowsAddressType) s.AddressType = AddressType(e);
            }
            Refresh();
        }

        // Windows 10 before 2004 doesn't say. The property stands apart so that it isn't even looked up there.
        static readonly bool KnowsAddressType = ApiInformation.IsPropertyPresent(
            "Windows.Devices.Bluetooth.Advertisement.BluetoothLEAdvertisementReceivedEventArgs", "BluetoothAddressType");

        [MethodImpl(MethodImplOptions.NoInlining)]
        static BluetoothAddressType AddressType(BluetoothLEAdvertisementReceivedEventArgs e)
        {
            return e.BluetoothAddressType;
        }

        /// <summary>A paired amp that Windows is already connected to doesn't show up in the air any more.</summary>
        async Task LookAtPaired()
        {
            var all = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)).Within(10, null).ConfigureAwait(false);
            foreach (var one in all.Where(d => IsKatana(d.Name)))
            {
                using (var device = await BluetoothLEDevice.FromIdAsync(one.Id).Within(10, null).ConfigureAwait(false))
                {
                    if (device == null) continue;
                    if (device.ConnectionStatus == BluetoothConnectionStatus.Connected) { Up(device); continue; }
                    Sighting s;
                    lock (gate) if (sightings.TryGetValue(device.BluetoothAddress, out s)) s.Up = false;
                }
            }
        }

        async Task LookAtRadio()
        {
            var now = Radio.Missing;
            var adapter = await BluetoothAdapter.GetDefaultAsync().Within(10, null).ConfigureAwait(false);
            if (adapter != null && adapter.IsLowEnergySupported && adapter.IsCentralRoleSupported)
            {
                var r = await adapter.GetRadioAsync().Within(10, null).ConfigureAwait(false);
                now = r == null || r.State == RadioState.On ? Radio.Works : Radio.Off;
            }
            if (now != radio) Log.Write("Bluetooth in this computer: " + now);
            radio = now;
        }

        /// <summary>The amp is on a cable and Windows doesn't know what to do with it.</summary>
        static async Task<bool> DriverIsMissing()
        {
            const string rolandWithTrouble = "System.Devices.DeviceInstanceId:~<\"USB\\VID_0582\""
                + " AND System.Devices.Present:=System.StructuredQueryType.Boolean#True"
                + " AND System.Devices.DeviceHasProblem:=System.StructuredQueryType.Boolean#True";
            var all = await DeviceInformation.FindAllAsync(rolandWithTrouble, null, DeviceInformationKind.Device).Within(10, null).ConfigureAwait(false);
            return all.Any(d => IsKatana(d.Name));
        }

        static bool IsKatana(string name)
        {
            return name.IndexOf("KATANA", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// The adapter is there twice: "KATANA 3 MIDI" is the one we want, "KATANA 3 Audio" only plays music from a phone.
        /// </summary>
        public static bool IsAmp(string name, bool midi)
        {
            return IsKatana(name) && !IsAudio(name) && (midi || name.IndexOf("MIDI", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        static bool IsAudio(string name)
        {
            return name.IndexOf("AUDIO", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void Refresh()
        {
            lock (gate)
            {
                foreach (var old in sightings.Where(s => !s.Value.Up && clock.ElapsedMilliseconds - s.Value.Seen > GoneAfterMs).ToList())
                {
                    sightings.Remove(old.Key);
                    if (IsAmp(old.Value.Name, old.Value.Midi)) taken = !old.Value.Called && old.Value.Seen - old.Value.First < TakenWithinMs;
                }

                var found = ports.Distinct().Select(p => new FoundAmp { Id = "usb:" + p, Name = p })
                    .Concat(sightings.Where(s => IsAmp(s.Value.Name, s.Value.Midi)).OrderBy(s => s.Key).Select(s => new FoundAmp
                    {
                        Id = "ble:" + s.Key.ToString("X12"), Name = s.Value.Name, Bluetooth = true, AddressType = s.Value.AddressType
                    })).ToArray();

                string why = "";
                if (found.Length > 0) taken = broke = false;
                else if (withoutDriver > 1) why = Text.Say(     // the first time may be Windows still at work
                    "The amp is on the cable, but Windows has no driver for it. Install KATANA3 Driver from the BOSS website, or connect over Bluetooth.",
                    "Piec jest na kablu, ale Windows nie ma do niego sterownika. Zainstaluj KATANA3 Driver ze strony BOSS albo połącz się przez Bluetooth.");
                else if (radio == Radio.Missing) why = Text.Say(
                    "This computer has no Bluetooth, so connect the amp with a USB cable.",
                    "Ten komputer nie ma Bluetootha, więc podłącz piec kablem USB.");
                else if (radio == Radio.Off) why = Text.Say(
                    "Bluetooth is off in this computer. Switch it on, or connect the amp with a USB cable.",
                    "Bluetooth w komputerze jest wyłączony. Włącz go albo podłącz piec kablem USB.");
                else if (sightings.Values.Any(s => IsKatana(s.Name) && IsAudio(s.Name))) why = Text.Say(
                    "The amp only offers its music connection now. That's what the button on the BT-DUAL does. Switch the amp off and on, and leave the button alone.",
                    "Piec wystawia teraz tylko połączenie do muzyki, bo to właśnie robi przycisk na BT-DUAL. Wyłącz piec, włącz i nie ruszaj przycisku.");
                else if (broke) why = Text.Say(
                    "The amp went quiet. If it is on, switch it off and on again, because its Bluetooth adapter hangs now and then.",
                    "Piec zamilkł. Jeśli jest włączony, wyłącz go i włącz jeszcze raz, bo jego adapter Bluetooth czasem się zawiesza.");
                else if (taken) why = Text.Say(
                    "The amp was here for a second and went quiet. Your phone probably took it. Switch Bluetooth off on the phone and the amp will be back.",
                    "Piec odezwał się na chwilę i zamilkł, pewnie złapał go telefon. Wyłącz w telefonie Bluetooth, a piec wróci.");

                bool same = why == trouble && found.Select(a => a.Id + a.Name).SequenceEqual(amps.Select(a => a.Id + a.Name));
                if (same) return;
                amps = found;
                trouble = why;
                Log.Write("Amps around: " + (found.Length == 0 ? "none" : string.Join(", ", found.Select(a => a.Id + " \"" + a.Name + "\""))));
            }
            var changed = Changed;
            if (changed != null) changed();
        }

        /// <summary>Comes back only when the amp has answered.</summary>
        /// <exception cref="LinkException">didn't work, and the message says it in the user's words</exception>
        public Task<ILink> Connect(FoundAmp amp)
        {
            return Task.Run(() => Open(amp));
        }

        async Task<ILink> Open(FoundAmp amp)
        {
            Log.Write("Connecting to " + amp.Id + " \"" + amp.Name + "\"");
            Interlocked.Increment(ref connecting);
            wake.Release();
            Link link = null;
            try
            {
                link = amp.Bluetooth ? await OverBluetooth(amp).ConfigureAwait(false) : await OverUsb(amp).ConfigureAwait(false);
                current = link;
                Log.Write("Connected: " + link.GetType().Name);
                return link;
            }
            catch (LinkException e)
            {
                Log.Write("Not connected: " + e.Message);
                throw;
            }
            catch (Exception e)
            {
                Log.Write("Not connected: " + e);
                throw new LinkException(Text.Say(
                    "Something went wrong on the way to the amp. The details are in log.txt.",
                    "Coś poszło nie tak po drodze do pieca. Szczegóły są w log.txt."));
            }
            finally
            {
                Interlocked.Decrement(ref connecting);
                if (link == null) wake.Release();
            }
        }

        /// <summary>Waits until this address says something. Also, Windows only calls addresses it has heard lately.</summary>
        static async Task<bool> Hear(ulong address, int seconds)
        {
            var heard = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var w = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
            w.Received += (s, e) => { if (e.BluetoothAddress == address) heard.TrySetResult(true); };
            w.Start();
            bool there = await Task.WhenAny(heard.Task, Task.Delay(seconds * 1000)).ConfigureAwait(false) == heard.Task;
            w.Stop();
            Log.Write("  " + (there ? "heard it again" : "it says nothing for " + seconds + " s"));
            return there;
        }

        static async Task<Link> OverUsb(FoundAmp amp)
        {
            var link = new UsbLink(amp.Port);
            bool ready = false;
            // Right after it's switched on, the amp is on USB well before it starts to answer
            try { ready = await Link.Greet(link, 6, 1000).ConfigureAwait(false); }
            finally { if (!ready) link.Dispose(); }
            if (ready) return link;
            throw new LinkException(Text.Say(
                "The amp is on the cable but doesn't answer. Switch it off and on, then try again.",
                "Piec jest podłączony, ale nie odpowiada. Wyłącz go, włącz i spróbuj jeszcze raz."));
        }

        async Task<Link> OverBluetooth(FoundAmp amp)
        {
            Refusal why;
            int hungUp;
            lock (gate)
            {
                hangUps.TryGetValue(amp.Address, out hungUp);
                Sighting s;
                if (sightings.TryGetValue(amp.Address, out s)) s.Called = true;
            }
            bool pair = hungUp > 1, again = false;
            for (int misses = 0; ; )
            {
                try
                {
                    var link = await BluetoothLink.Open(amp, pair).ConfigureAwait(false);
                    long since = clock.ElapsedMilliseconds;
                    link.Lost += _ =>
                    {
                        lock (gate) broke = true;
                        bool soon = clock.ElapsedMilliseconds - since < 10000;
                        lock (gate) hangUps[amp.Address] = soon && !link.Paired ? hungUp + 1 : 0;
                    };
                    return link;
                }
                catch (BluetoothException e)
                {
                    why = e.Why;
                    Log.Write("  " + why + ": " + e.Message);
                }
                // The first call often gets lost even when all is well. An amp that can take one keeps saying so, wait for that.
                if ((why == Refusal.NotThere || why == Refusal.HungUp) && ++misses < 2)
                {
                    if (await Hear(amp.Address, 8).ConfigureAwait(false) || why == Refusal.HungUp) continue;
                }
                // The two no longer agree that they are paired, so start all over.
                if (why == Refusal.Forgotten && !again)
                {
                    again = true;
                    Uninvite();
                    await BluetoothLink.Forget(amp).ConfigureAwait(false);
                    continue;
                }
                // Hanging up twice within seconds is how some devices say that they want to be paired
                if (why != Refusal.HungUp || pair) break;
                pair = true;
            }

            if (why == Refusal.NotThere) throw new LinkException(Text.Say(
                "The amp doesn't pick up. It talks to one device at a time, and your phone probably has it. Switch Bluetooth off on the phone, closing the app is not enough.",
                "Piec nie odbiera. Gada tylko z jednym urządzeniem naraz, a trzyma go pewnie telefon. Wyłącz w telefonie Bluetooth, samo zamknięcie apki nie wystarczy."));
            if (why == Refusal.NoPairing) throw new LinkException(Text.Say(
                "Windows didn't manage to pair with the amp. Switch the amp off and on, then try again.",
                "Windows nie dał rady sparować się z piecem. Wyłącz piec, włącz i spróbuj jeszcze raz."));

            var windows = await WindowsMidiLink.Open(amp, 6).ConfigureAwait(false);
            if (windows != null) return windows;
            throw new LinkException(why == Refusal.Taken
                ? Text.Say(
                    "Another program on this computer is using the amp. Close it and try again.",
                    "Piec jest zajęty przez inny program na tym komputerze. Zamknij go i spróbuj jeszcze raz.")
                : Text.Say(
                    "Bluetooth is connected, but the amp doesn't answer. Switch the amp off and on.",
                    "Bluetooth jest połączony, ale piec nie odpowiada. Wyłącz piec i włącz go jeszcze raz."));
        }
    }
}
