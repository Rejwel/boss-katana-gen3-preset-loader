using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace KatanaLoader
{
    static partial class Tests
    {
        /// <summary>Stands in for the window's thread: keeps what others post to it until we let it run.</summary>
        sealed class WindowThread : SynchronizationContext
        {
            readonly BlockingCollection<Action> work = new BlockingCollection<Action>();

            public override void Post(SendOrPostCallback d, object state) { work.Add(() => d(state)); }

            public bool Until(Func<bool> done)
            {
                var clock = Stopwatch.StartNew();
                while (!done())
                {
                    Action next;
                    if (work.TryTake(out next, 20)) next();
                    else if (clock.ElapsedMilliseconds > 10000) return false;
                }
                return true;
            }
        }

        const string TwoPresets =
            "[Quiet]\namp Clean, gain 20, volume 60\nguitar both, tone 6\n\n[Loud]\n# keep me\namp Brown, gain 70, volume 30\nbooster T-SCREAM, drive 10\n";

        // The whole way from a click to the amp's memory, without a window.
        static void DeskWork()
        {
            var thread = new WindowThread();
            var before = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(thread);
            string folder = Path.Combine(Path.GetTempPath(), "katana-desk-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "Two.txt");
            File.WriteAllText(file, TwoPresets);
            try
            {
                var amp = new DemoLink(false);
                using (var desk = new Desk(new Home(), new Library(folder), null))
                {
                    var opening = desk.Open(amp);
                    Check(thread.Until(() => desk.Stage == Stage.Connected), "the pretend amp connects");
                    Same(desk.KeptIn, desk.Amp.CurrentSlot, "it starts with what the amp plays");
                    Check(desk.Picked == null, "and that is none of our presets");

                    var loud = desk.Library.Presets.First(p => p.Name == "Loud");
                    string stored = desk.Amp.Slots[1].Name;
                    desk.Pick(loud);
                    Check(thread.Until(() => !desk.Sending), "a preset gets through");
                    Same(desk.KeptIn, 0, "playing it stores nothing");
                    Same(desk.Amp.Slots[1].Name, stored, "and leaves the channels alone");

                    desk.Turn("AMP", "gain", 55);
                    Check(desk.Touched, "turning a knob makes it different from the preset");
                    desk.Undo();
                    Same(desk.Sound["AMP", "gain"], 70, "undo brings the preset back");

                    int slot = desk.Amp.Slots[1].Index;
                    var keeping = desk.Keep(slot);
                    Check(thread.Until(() => keeping.IsCompleted), "saving in a channel ends");
                    Same(desk.Amp.Slots[1].Name, "Loud", "the channel has it");
                    Same(desk.KeptIn, slot, "and we know which one");
                    Check(desk.Library.Presets.Any(p => p.Name == stored), "what was there before is in the library");

                    var restoring = desk.Restore();
                    Check(thread.Until(() => restoring.IsCompleted), "going back ends");
                    Same(desk.Amp.Slots[1].Name, stored, "the channel has its old sound again");

                    // somebody edits the file in Notepad while the preset plays
                    desk.Pick(desk.Library.Presets.First(p => p.Name == "Loud"));
                    File.WriteAllText(file, TwoPresets.Replace("gain 70", "gain 44"));
                    Check(thread.Until(() => desk.Sound["AMP", "gain"] == 44), "an edited file plays at once");

                    desk.Pick(desk.Library.Presets.First(p => p.Name == "Quiet"));
                    Same(desk.Guitar.Pickup, "both", "the guitar's switch comes with the preset");
                    var guitar = desk.Guitar.Clone();
                    guitar.Pickup = "neck";
                    desk.Turn(guitar);
                    Check(desk.Touched, "moving the switch counts as a change");
                    desk.Save();
                    Check(File.ReadAllText(file).Contains("neck") && File.ReadAllText(file).Contains("# keep me"), "it is saved and the rest of the file survives");

                    amp.PressChannel(1);
                    Check(thread.Until(() => desk.KeptIn == 1), "a channel pressed on the amp takes over");

                    // an AI has written a preset into the folder and asks this window to play it
                    string pipe = "katana-test-" + Guid.NewGuid().ToString("N");
                    Remote.Listen(words => {
                        string said = null;
                        thread.Post(_ => said = Remote.Answer(desk, words), null);
                        SpinWait.SpinUntil(() => said != null);
                        return said;
                    }, pipe);
                    File.AppendAllText(file, "\n[From outside]\namp Lead, gain 33\n");
                    var asking = Task.Run(() => Remote.Ask(new[] { "play", file, "From outside" }, pipe));
                    Check(thread.Until(() => asking.IsCompleted) && asking.Result.Contains("playing"), "it plays: " + asking.Result);
                    Same(desk.Sound["AMP", "gain"], 33, "and it is the new one");
                    desk.Turn("AMP", "gain", 60);
                    asking = Task.Run(() => Remote.Ask(new[] { "play", file, "Loud" }, pipe));
                    Check(thread.Until(() => asking.IsCompleted), "another one");
                    asking = Task.Run(() => Remote.Ask(new[] { "state" }, pipe));
                    Check(thread.Until(() => asking.IsCompleted) && asking.Result.Contains("KATANA-50") && asking.Result.Contains("not saved yet: \"From outside\""), "it can say what is going on: " + asking.Result);
                    desk.Pick(desk.Library.Presets.First(p => p.Name == "From outside"));
                    Same(desk.Sound["AMP", "gain"], 60, "what you turned and didn't save waited for you");
                    desk.Undo();
                    Same(desk.Sound["AMP", "gain"], 33, "until you undo it");
                    Check(Remote.Ask(new[] { "state" }, "katana-nobody") == null, "without a window there is no answer");
                }
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(before);
                try { Directory.Delete(folder, true); } catch (IOException) { }
            }
        }
    }
}
