using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace KatanaLoader
{
    enum Stage { Looking, Connecting, Connected }

    /// <summary>
    /// What happens when you click things. The library is on one side, the amp on the other, and in between lies one sound:
    /// the one you see and hear. All of it lives on the window's thread, news from elsewhere is brought over to it.
    /// </summary>
    sealed class Desk : IDisposable
    {
        const int RetryAfter = 8000;    // ms before trying a remembered amp again

        readonly Home home;
        readonly Finder finder;         // null when we only pretend
        readonly SynchronizationContext window = SynchronizationContext.Current;

        public readonly Library Library;

        /// <summary>Something on the screen is out of date.</summary>
        public event Action Changed;
        /// <summary>The list of presets is out of date.</summary>
        public event Action Listed;
        /// <summary>Something to tell. True: it went wrong.</summary>
        public event Action<string, bool> Told;

        public Desk(Home home, Library library, Finder finder)
        {
            this.home = home;
            this.finder = finder;
            Library = library;
            Sound = new Patch();
            Guitar = new Guitar();
            library.Changed += () => Later(LibraryChanged);
            if (library.Presets.Count > 0) Lay(library.Presets[0]);
            if (finder == null) return;
            finder.Changed += () => Later(AmpsChanged);
            finder.Expected = home["amp"];
            AmpsChanged();
        }

        // ---- the sound ----

        /// <summary>What you see and, with an amp connected, hear.</summary>
        public Patch Sound { get; private set; }
        /// <summary>The preset it came from. Null when it came out of the amp.</summary>
        public Preset Picked { get; private set; }
        /// <summary>What the guitar should be set to for it.</summary>
        public Guitar Guitar { get; private set; }
        /// <summary>Different from the preset it came from.</summary>
        public bool Touched { get { return Picked != null && (!SameSound(Sound, Picked.Patch) || !Guitar.Same(Picked.Guitar)); } }
        /// <summary>On its way to the amp.</summary>
        public bool Sending { get; private set; }
        /// <summary>The slot of the amp that holds exactly this sound, 0 when none does.</summary>
        public int KeptIn { get; private set; }

        bool asked;     // somebody clicked, so it should play as soon as there is an amp

        // Knobs turned and not saved wait with their preset while you listen to another one.
        sealed class Draft { public Patch Before, Sound; public Guitar Guitar; }
        readonly Dictionary<string, Draft> drafts = new Dictionary<string, Draft>();

        /// <summary>Plays a preset. The amp keeps nothing: switch its channel or turn it off and the sound is gone.</summary>
        public void Pick(Preset preset)
        {
            SetAside();
            Lay(preset);
            asked = true;
            Send();
        }

        public void Turn(string block, string field, int value)
        {
            Sound[block, field] = value;
            asked = true;
            Send();
        }

        public void Turn(Guitar guitar)
        {
            Guitar = guitar;
            Raise();
        }

        void Lay(Preset preset)
        {
            var draft = DraftOf(preset);
            Picked = preset;
            Sound = (draft != null ? draft.Sound : preset.Patch).Clone();
            Guitar = (draft != null ? draft.Guitar : preset.Guitar).Clone();
        }

        // Another sound took over, out of the amp. It may still be one of ours.
        void Lay(Patch sound)
        {
            SetAside();
            Sound = sound;
            Picked = Library.Presets.FirstOrDefault(p => SameSound(p.Patch, sound));
            Guitar = Picked != null ? Picked.Guitar.Clone() : new Guitar();
        }

        /// <summary>Has it been changed here without saving?</summary>
        public bool Unsaved(Preset preset) { return preset == Picked ? Touched : DraftOf(preset) != null; }

        void SetAside()
        {
            if (Touched) drafts[Key(Picked)] = new Draft { Before = Picked.Patch, Sound = Sound, Guitar = Guitar };
        }

        // Somebody may have edited the file since. Then the file is right and the draft is out of date.
        Draft DraftOf(Preset preset)
        {
            Draft draft;
            return drafts.TryGetValue(Key(preset), out draft) && SameSound(draft.Before, preset.Patch) ? draft : null;
        }

        static string Key(Preset preset) { return preset.File + "\n" + preset.Name; }

        public void Rename(string name)
        {
            Sound.Name = name;
            Send();
        }

        public void Undo()
        {
            if (Picked == null) return;
            drafts.Remove(Key(Picked));
            Lay(Picked);
            Send();
        }

        void Send()
        {
            KeptIn = 0;
            if (Amp != null) { Sending = true; Amp.Play(Sound); }
            Raise();
        }

        // ---- the library ----

        public void Save()
        {
            if (Picked == null) { SaveAsNew(); return; }
            Try(() => {
                drafts.Remove(Key(Picked));
                Picked.Guitar = Guitar.Clone();
                Take(Library.Save(Picked, Sound));
            });
            Relist();
        }

        // As text a preset only has the settings in use, and those come back under the green colour of each button.
        void Take(Preset saved)
        {
            Picked = saved;
            if (SameSound(Sound, saved.Patch)) return;
            Lay(saved);
            Send();
        }

        public void SaveAsNew()
        {
            Try(() => {
                var fresh = new Preset { Patch = Sound.Clone(), Guitar = Guitar.Clone() };
                if (Picked != null)
                {
                    fresh.AboutEnglish = Picked.AboutEnglish;
                    fresh.AboutPolish = Picked.AboutPolish;
                    fresh.Notes = Picked.Notes;
                    drafts.Remove(Key(Picked));
                }
                Take(Library.Add(fresh));
            });
            Relist();
        }

        public void Remove(Preset preset)
        {
            Try(() => { Library.Remove(preset); drafts.Remove(Key(preset)); });
            if (Picked == preset) Picked = null;
            Relist();
        }

        /// <summary>A preset as text or the inside of a .tsl file. It starts playing at once.</summary>
        public bool Paste(string text)
        {
            return Take(() => Library.Paste(text));
        }

        public bool Import(IEnumerable<string> files)
        {
            return Take(() => files.SelectMany(f => Library.Import(f)).ToList());
        }

        bool Take(Func<IList<Preset>> bring)
        {
            IList<Preset> came = null;
            if (!Try(() => { came = bring(); }) || came.Count == 0) return false;
            Relist();
            Pick(came[0]);
            Tell(came.Count == 1 ? Text.Say("Added: ", "Dodane: ") + came[0].Name
                : Text.Say("Added presets: ", "Dodane presety: ") + came.Count, false);
            return true;
        }

        // Somebody edited a file, maybe in Notepad. If that preset is on, play the new version straight away.
        void LibraryChanged()
        {
            foreach (var problem in Library.Problems) Tell(problem, true);
            if (Picked != null)
            {
                var old = Picked;
                var same = Library.Presets.Where(p => p.File == old.File).ToList();
                var now = same.FirstOrDefault(p => p.Name == old.Name && p.Place == old.Place)
                    ?? same.FirstOrDefault(p => p.Name == old.Name) ?? same.FirstOrDefault(p => p.Place == old.Place);
                bool touched = Touched;
                Picked = now;
                if (now != null && !touched)
                {
                    bool other = !SameSound(now.Patch, old.Patch);
                    Lay(now);
                    if (other && asked) Send();
                }
            }
            Relist();
        }

        void Relist()
        {
            if (Listed != null) Listed();
            Raise();
        }

        // ---- the amp ----

        public Amp Amp { get; private set; }
        public Stage Stage { get; private set; }
        /// <summary>An amp that is there but not connected.</summary>
        public FoundAmp Found { get; private set; }
        /// <summary>Why there is no amp, in words for the window. "" when there is nothing to add.</summary>
        public string Trouble { get { return finder != null && finder.Trouble != "" ? finder.Trouble : failure; } }
        /// <summary>The slot being written now, 0 when none, and how far it got.</summary>
        public int Keeping { get; private set; }
        public double Progress { get; private set; }
        /// <summary>The slot written last. What it held before can still go back.</summary>
        public int CanRestore { get; private set; }

        string failure = "";
        DateTime notBefore;     // after a failure we wait a moment before trying on our own
        bool leaveAlone;        // disconnected by hand, so that the phone can have it
        Patch replaced;

        void AmpsChanged()
        {
            if (Stage != Stage.Looking) return;
            var amps = finder.Amps;
            bool away = Found == null;
            Found = amps.FirstOrDefault(a => a.Id == home["amp"]) ?? amps.FirstOrDefault();
            if (away && Found != null) failure = "";    // it's back, so whatever went wrong is over
            Raise();
            // a cable is a clear enough sign; over the air only the amp we already know
            bool ours = Found != null && (!Found.Bluetooth || Found.Id == home["amp"]);
            if (ours && !leaveAlone && DateTime.UtcNow >= notBefore) Connect();
        }

        public async void Connect()
        {
            if (Stage != Stage.Looking || Found == null) return;
            var amp = Found;
            Stage = Stage.Connecting;
            failure = "";
            leaveAlone = false;
            Raise();
            try
            {
                await Open(await finder.Connect(amp));
                finder.Expected = home["amp"] = amp.Id;
                finder.Pause();
                return;
            }
            catch (Exception e)
            {
                Log.Write("no connection: " + e);
                failure = e is LinkException || e is AmpException ? e.Message : Text.Say("That did not work: ", "Nie wysz\u0142o: ") + e.Message;
            }
            notBefore = DateTime.UtcNow.AddMilliseconds(RetryAfter - 100);
            Stage = Stage.Looking;
            Raise();
            await Task.Delay(RetryAfter);
            AmpsChanged();
        }

        /// <summary>Takes over a connection and learns what the amp has.</summary>
        public async Task Open(ILink link)
        {
            Stage = Stage.Connecting;
            var amp = new Amp(link);
            try { await amp.Open(); }
            catch { amp.Dispose(); throw; }

            amp.SoundChanged += other => Later(() => { if (amp == Amp) AmpPlays(other); });
            amp.SlotsChanged += () => Later(Raise);
            amp.Arrived += sure => Later(() => { if (amp != Amp) return; Sending = false; Raise(); });
            amp.Lost += why => Later(() => { if (amp == Amp) AmpGone(why); });
            Amp = amp;
            Stage = Stage.Connected;
            if (asked) Send();
            else AmpPlays(true);
        }

        // Somebody touched the amp itself: a knob, or a channel button.
        void AmpPlays(bool otherSlot)
        {
            if (otherSlot) Lay(Amp.Sound); else Sound = Amp.Sound;
            Sending = false;
            KeptIn = otherSlot ? Amp.CurrentSlot : 0;
            Raise();
        }

        void AmpGone(string why)
        {
            Log.Write("lost: " + why);
            Drop();
            Tell(Text.Say("The amp went away. Still looking for it.", "Piec znikn\u0105\u0142. Szukam dalej."), true);
            Raise();
            if (finder != null) { finder.Resume(); AmpsChanged(); }
        }

        public void Disconnect()
        {
            Drop();
            leaveAlone = true;
            if (finder != null) { finder.Expected = null; finder.Resume(); AmpsChanged(); }
            Raise();
        }

        void Drop()
        {
            var amp = Amp;
            Amp = null;
            Stage = Stage.Looking;
            Sending = false;
            KeptIn = Keeping = CanRestore = 0;
            if (amp != null) amp.Dispose();
        }

        /// <summary>Like pressing CH1 on the amp.</summary>
        public void Press(int slot)
        {
            if (Amp != null && Keeping == 0) Amp.Select(slot);
        }

        /// <summary>Puts the sound in a channel of the amp for good. What was there goes to the library first.</summary>
        public async Task Keep(int slot, Preset preset = null)
        {
            if (Amp == null || Keeping != 0) return;
            if (preset != null && preset != Picked) Pick(preset);
            var amp = Amp;
            Keeping = slot;
            Progress = 0;
            CanRestore = 0;
            Raise();
            try
            {
                var old = await amp.Store(slot, part => Later(() => { Progress = part; Raise(); }));
                if (old != null) Try(() => Library.Keep(old, Where(slot)));
                replaced = old;
                CanRestore = old == null ? 0 : slot;
                KeptIn = slot;
                Sending = false;
            }
            catch (AmpException e)
            {
                if (e.Overwritten != null) Try(() => Library.Keep(e.Overwritten, Where(slot)));
                Tell(e.Message, true);
            }
            finally
            {
                Keeping = 0;
                Relist();
            }
        }

        /// <summary>Changed your mind: the channel gets back what it had.</summary>
        public async Task Restore()
        {
            int slot = CanRestore;
            if (slot == 0 || Amp == null) return;
            Lay(replaced.Clone());
            Send();
            await Keep(slot);
            CanRestore = 0;
            Raise();
        }

        public string Where(int slot)
        {
            var found = Amp == null ? null : Amp.Slots.FirstOrDefault(s => s.Index == slot);
            return found == null ? "PANEL" : found.Bank + " CH" + found.Channel;
        }

        // ---- small things ----

        /// <summary>Do two patches sound the same? Leaves out what cannot be heard, like the colours not in use.</summary>
        public static bool SameSound(Patch a, Patch b)
        {
            var names = new List<string> { "COM", "OTHER", "AMP", "SW", "EQ_EACH(1)", "EQ_EACH(2)", "EQ_PEQ(1)", "EQ_PEQ(2)", "EQ_GE10(1)", "EQ_GE10(2)", "NS" };
            foreach (var part in new[] { "booster", "delay", "reverb" })
            {
                names.Add(part.ToUpper() + "(" + a.Slot(part) + ")");
                if (a.Slot(part) != b.Slot(part)) return false;
            }
            foreach (var part in new[] { "mod", "fx" })
            {
                if (a.Slot(part) != b.Slot(part) || a.EffectIn(part) != b.EffectIn(part)) return false;
                var detail = Layout.Find("FX_DETAIL(" + a.Slot(part) + ")");
                if (a.EffectIn(part).Fields.Any(f => f.Read(a.Bytes, detail.Start) != f.Read(b.Bytes, detail.Start))) return false;
            }
            return names.Select(Layout.Find).All(block =>
                Enumerable.Range(block.Start, block.Size).All(i => a.Bytes[i] == b.Bytes[i]));
        }

        bool Try(Action action)
        {
            try { action(); return true; }
            catch (Exception e)
            {
                if (!(e is FormatException)) Log.Write(e.ToString());
                Tell(e.Message, true);
                return false;
            }
        }

        public void Tell(string text, bool wrong)
        {
            if (Told != null) Told(text, wrong);
        }

        void Later(Action action)
        {
            window.Post(_ => action(), null);
        }

        void Raise()
        {
            if (Changed != null) Changed();
        }

        public void Dispose()
        {
            if (Amp != null) Amp.Dispose();
            if (finder != null) finder.Dispose();
            Library.Dispose();
        }
    }
}
