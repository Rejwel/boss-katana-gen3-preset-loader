using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace KatanaLoader
{
    /// <summary>
    /// Only the open window talks to the amp. This is how another copy of the program asks it for something:
    /// files opened with the exe, or presets an AI wants to hear.
    /// </summary>
    static class Remote
    {
        // One pipe per Windows user. Tests use their own, so they never reach the real window.
        static readonly string mine = "KatanaPresetLoader-" + Environment.UserName;
        static readonly Encoding utf8 = new UTF8Encoding(false);

        /// <summary>
        /// Answers requests from now on, one after another, on a thread of its own.
        /// When somebody else already does, for example a second window with --demo, this one stays quiet.
        /// </summary>
        public static void Listen(Func<string[], string> answer, string name = null)
        {
            var onlyMe = new PipeSecurity();
            onlyMe.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
            new Thread(() => {
                while (true)
                {
                    try
                    {
                        using (var pipe = new NamedPipeServerStream(name ?? mine, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None, 0, 0, onlyMe))
                        {
                            pipe.WaitForConnection();
                            try
                            {
                                string request = new StreamReader(pipe, utf8, false, 1024, true).ReadLine();
                                if (request == null) continue;
                                string said;
                                try { said = answer(request.Split('\t')); }
                                catch (Exception e) { Log.Write(e.ToString()); said = e.Message; }
                                var words = utf8.GetBytes(said);
                                pipe.Write(words, 0, words.Length);
                                pipe.WaitForPipeDrain();
                            }
                            catch (IOException) { }     // gone before the answer
                        }
                    }
                    catch (IOException) { return; }
                    catch (UnauthorizedAccessException) { return; }
                }
            }) { IsBackground = true, Name = "remote" }.Start();
        }

        /// <summary>What the open window says to that. Null when there is no window.</summary>
        public static string Ask(string[] words, string name = null)
        {
            using (var pipe = new NamedPipeClientStream(".", name ?? mine, PipeDirection.InOut))
            {
                try
                {
                    pipe.Connect(400);
                    var request = utf8.GetBytes(string.Join("\t", words) + "\n");
                    pipe.Write(request, 0, request.Length);
                    return new StreamReader(pipe, utf8).ReadToEnd();
                }
                catch (TimeoutException) { return null; }
                catch (IOException) { return null; }
                catch (UnauthorizedAccessException) { return null; }
            }
        }

        // ---- the window's side ----

        public static string Answer(Desk desk, string[] words)
        {
            switch (words[0])
            {
                case "open":
                    desk.Import(words.Skip(1));
                    return "ok";
                case "play":
                    return Play(desk, words[1], words[2]);
                case "playing":
                    return desk.Picked != null && desk.Picked.File == words[1] && desk.Picked.Name == words[2] ? "yes" : "";
                case "unsaved":
                    return desk.Library.Presets.Any(p => p.File == words[1] && p.Name == words[2] && desk.Unsaved(p)) ? "yes" : "";
                default:
                    return Describe(desk);
            }
        }

        static string Play(Desk desk, string file, string name)
        {
            desk.Library.Refresh();
            var preset = desk.Library.Presets.FirstOrDefault(p => p.Name == name && p.File == file);
            if (preset == null) return "The window doesn't see that preset yet.";
            desk.Pick(preset);
            desk.Tell(Text.Say("From your AI: ", "Od AI: ") + name, false);
            return desk.Amp != null ? "It is playing on the amp now. The amp has not stored anything."
                : "It is on the screen, but no amp is connected. It will play as soon as one is.";
        }

        static string Describe(Desk desk)
        {
            var lines = new List<string>();
            if (desk.Amp == null) lines.Add("No amp is connected." + (desk.Trouble != "" ? " " + desk.Trouble : ""));
            else
            {
                lines.Add(desk.Amp.Model + " is connected. " + (desk.Sound.Name.Trim() == "" ? "It plays a sound without a name" : "It plays \"" + desk.Sound.Name + "\"")
                    + (desk.KeptIn != 0 ? ", stored in " + desk.Where(desk.KeptIn) + "." : ", which is not stored in the amp."));
                lines.Add("Its channels: " + string.Join(", ", desk.Amp.Slots.Select(s => s.Bank + " CH" + s.Channel + " \"" + s.Name + "\"")) + ".");
            }
            var unsaved = desk.Library.Presets.Where(desk.Unsaved).Select(p => "\"" + p.Name + "\"").ToList();
            if (unsaved.Count > 0) lines.Add("Changed by the user in the window and not saved yet: " + string.Join(", ", unsaved) + ".");
            return string.Join("\n", lines);
        }
    }
}
