using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace KatanaLoader
{
    /// <summary>
    /// KatanaPresetLoader.exe --mcp: the same list of presets, but for an AI. Name a song and it writes the preset itself.
    /// This is the Model Context Protocol over standard input and output, one JSON message per line,
    /// in its present form (2026-07-28) and the older one that starts with "initialize".
    /// Nothing here can touch what is stored in the amp.
    /// </summary>
    sealed class Mcp
    {
        const string Now = "2026-07-28", Prefix = "io.modelcontextprotocol/";
        static readonly string[] before = { "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05" };

        const string Instructions =
            "Puts guitar presets for a BOSS KATANA Gen 3 amp into the user's list. When the user names a song or gives you a recording, "
            + "maybe with a passage (\"the solo\", \"1:10 to 1:40\"), make the preset yourself and add it:\n"
            + "1. list_presets: what is there already, which guitar it is for, under which headings.\n"
            + "2. how_to_write_a_preset: the format, every setting with its range, presets that were corrected by ear on a real amp, and the mistakes "
            + "that first versions always make (too much gain, too quiet when clean, too dry, too dark). Read it every time, it saves the user a round of corrections.\n"
            + "3. If there is something to hear, measure it: listen_to_song for an audio file, listen_to_pc for a song that is only online "
            + "(ask the user to play the passage, then call it). Otherwise go by what you know about the recording and the player's gear.\n"
            + "4. add_preset. If the program's window is open, the amp plays it straight away. If not, play_preset opens it.\n"
            + "Then tell the user in a sentence or two how to set the guitar and what you were not sure about. "
            + "When they answer \"less gain\" or \"more echo\", use change_preset: change what they named and leave the rest, the amp follows at once.";

        sealed class Tool
        {
            public string Name, Title, About;
            public bool OnlyLooks;
            public Input[] Takes = new Input[0];
            public Func<Dictionary<string, object>, string> Do;
        }

        sealed class Input
        {
            public string Name, Type = "string", About;
            public bool Optional;
        }

        sealed class Refused : Exception
        {
            public readonly int Code;
            public readonly object More;
            public Refused(int code, string message, object more = null) : base(message) { Code = code; More = more; }
        }

        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        readonly Library library;
        readonly Func<string[], string> window;
        readonly Action open;
        readonly Tool[] tools;

        /// <param name="window">Asks the open window for something, null when there is none.</param>
        /// <param name="open">Opens it.</param>
        public Mcp(Library library, Func<string[], string> window, Action open)
        {
            this.library = library;
            this.window = window;
            this.open = open;
            var name = new Input { Name = "name", About = "The preset's name, as in list_presets." };
            tools = new[] {
                new Tool { Name = "list_presets", Title = "The list of presets", OnlyLooks = true, Do = a => List(),
                    About = "The user's presets under their headings, which guitar they were made for, and what the amp is doing right now." },
                new Tool { Name = "how_to_write_a_preset", Title = "How to write a preset", OnlyLooks = true, Do = a => HowTo(),
                    About = "The text format of a preset with every amp type, effect and setting, their ranges, examples that were corrected by ear on a real amp, "
                        + "what people mean by \"muffled\" or \"no echo\", and how to get from a recording to settings. Read it before writing or changing one." },
                new Tool { Name = "read_preset", Title = "Read a preset", OnlyLooks = true, Do = a => Recipe.Write(Find(Word(a, "name"))), Takes = new[] { name },
                    About = "One preset as text, the way change_preset takes it back. A good start for something similar." },
                new Tool { Name = "listen_to_song", Title = "Measure a recording", OnlyLooks = true, Do = a => Listen.Describe(Word(a, "file"), Word(a, "from", ""), Word(a, "to", "")),
                    About = "Measures a passage of an audio file on this PC (mp3, m4a, wav, flac, wma, or a video with sound): tempo, echo, bass and treble, how long it rings on. "
                        + "It hears everything that plays, not just the guitar, so choose a passage where the guitar is alone or leads. Without a passage it suggests some.",
                    Takes = new[] {
                        new Input { Name = "file", About = "Full path of the file." },
                        new Input { Name = "from", About = "Where the passage starts, like 1:15.", Optional = true },
                        new Input { Name = "to", About = "Where it ends, like 1:40.", Optional = true } } },
                new Tool { Name = "listen_to_pc", Title = "Measure what the PC is playing", OnlyLooks = true, Do = a => Listen.DescribeLive(Seconds(a)),
                    About = "Like listen_to_song, for music that is not a file: measures what this PC is playing right now, for example a video or a streamed song. "
                        + "Ask the user to start the passage first. It takes as long as it listens, and only the numbers are kept, not the sound.",
                    Takes = new[] { new Input { Name = "seconds", Type = "integer", About = "How long to listen, 5 to 40. 15 when left out.", Optional = true } } },
                new Tool { Name = "add_preset", Title = "Add a preset", Do = Add,
                    About = "Adds a preset to the user's list. When the program's window is open, the amp plays it at once. A mistake in the text is reported with its line and nothing is added.",
                    Takes = new[] {
                        new Input { Name = "text", About = "The preset in the format from how_to_write_a_preset, starting with [Name]." },
                        new Input { Name = "group", About = "The heading to put it under. Take one that exists if it fits.", Optional = true },
                        new Input { Name = "play", Type = "boolean", About = "false leaves the amp alone: when adding several, or while the user is busy playing another one.", Optional = true } } },
                new Tool { Name = "change_preset", Title = "Change a preset", Do = Change,
                    About = "Replaces a preset with a new version. If it is playing, the amp changes right away: this is the way to follow \"less gain\" or \"more echo\". "
                        + "If the user is playing another one, the amp stays with that.",
                    Takes = new[] { name, new Input { Name = "text", About = "The whole preset in its new version, starting with [Name]." } } },
                new Tool { Name = "play_preset", Title = "Play a preset", Do = a => Play(Find(Word(a, "name")), true), Takes = new[] { name },
                    About = "Plays a preset on the amp, and opens the program's window for it when it is closed. The amp does not store it." },
            };
        }

        /// <summary>Works until the AI's program closes the input.</summary>
        public static int Run(Home home)
        {
            var utf8 = new UTF8Encoding(false);
            var input = new StreamReader(Console.OpenStandardInput(), utf8);
            var output = Console.OpenStandardOutput();
            using (var library = new Library(home.Presets))
            {
                var mcp = new Mcp(library, words => Remote.Ask(words), OpenWindow);
                string line;
                while ((line = input.ReadLine()) != null)
                {
                    string answer = mcp.Answer(line);
                    if (answer == null) continue;
                    var bytes = utf8.GetBytes(answer + "\n");
                    output.Write(bytes, 0, bytes.Length);
                    output.Flush();
                }
            }
            return 0;
        }

        // Through the desktop, or the window would close together with the AI's program.
        static void OpenWindow()
        {
            Process.Start("explorer.exe", "\"" + Assembly.GetExecutingAssembly().Location + "\"");
            for (int i = 0; i < 20 && Remote.Ask(new[] { "state" }) == null; i++) Thread.Sleep(100);
        }

        /// <summary>What an AI program wants in its settings to find us.</summary>
        public static string Settings()
        {
            string exe = new JavaScriptSerializer().Serialize(Assembly.GetExecutingAssembly().Location);
            return "{\n  \"mcpServers\": {\n    \"katana\": {\n      \"command\": " + exe + ",\n      \"args\": [\"--mcp\"]\n    }\n  }\n}\n";
        }

        // ---- the protocol ----

        /// <summary>One message in, one out. Null when it needs no answer.</summary>
        public string Answer(string line)
        {
            if (line.Trim() == "") return null;
            object id = null;
            try
            {
                Dictionary<string, object> message;
                try { message = json.DeserializeObject(line) as Dictionary<string, object>; }
                catch (ArgumentException) { throw new Refused(-32700, "That line is not JSON."); }
                if (message == null || !(Get(message, "method") is string)) throw new Refused(-32600, "Expected one request per line.");
                if (!message.TryGetValue("id", out id)) return null;
                var result = Handle((string)message["method"], Get(message, "params") as Dictionary<string, object> ?? Map());
                return json.Serialize(Map("jsonrpc", "2.0", "id", id, "result", result));
            }
            catch (Refused e)
            {
                var error = Map("code", e.Code, "message", e.Message);
                if (e.More != null) error["data"] = e.More;
                return json.Serialize(Map("jsonrpc", "2.0", "id", id, "error", error));
            }
        }

        Dictionary<string, object> Handle(string method, Dictionary<string, object> given)
        {
            // Today every request names its version. Older programs agree on one at the start instead.
            var meta = Get(given, "_meta") as Dictionary<string, object> ?? Map();
            var version = Get(meta, Prefix + "protocolVersion") as string;
            if (version == null && method == "server/discover") throw new Refused(-32602, "The request does not name its protocol version.");
            if (version != null && version != Now)
                throw new Refused(-32022, "Unsupported protocol version", Map("supported", new[] { Now }, "requested", version));

            var result = Result(method, given);
            if (version == null) return result;
            result["resultType"] = "complete";
            result["_meta"] = Map(Prefix + "serverInfo", Me());
            if (method != "tools/call") { result["ttlMs"] = 3600000; result["cacheScope"] = "public"; }
            return result;
        }

        Dictionary<string, object> Result(string method, Dictionary<string, object> given)
        {
            switch (method)
            {
                case "initialize":
                    var asked = Get(given, "protocolVersion") as string;
                    return Map("protocolVersion", before.Contains(asked) ? asked : before[0], "capabilities", Map("tools", Map()), "serverInfo", Me(), "instructions", Instructions);
                case "server/discover":
                    return Map("supportedVersions", new[] { Now }, "capabilities", Map("tools", Map()), "instructions", Instructions);
                case "ping":
                    return Map();
                case "tools/list":
                    return Map("tools", tools.Select(Describe).ToArray());
                case "tools/call":
                    return Call(Get(given, "name") as string, Get(given, "arguments") as Dictionary<string, object> ?? Map());
                default:
                    throw new Refused(-32601, "There is no \"" + method + "\" here.");
            }
        }

        static Dictionary<string, object> Me()
        {
            return Map("name", "katana-preset-loader", "title", "Katana Preset Loader", "version", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
        }

        static Dictionary<string, object> Describe(Tool tool)
        {
            var inputs = Map();
            foreach (var input in tool.Takes) inputs[input.Name] = Map("type", input.Type, "description", input.About);
            var schema = Map("type", "object", "properties", inputs, "additionalProperties", false);
            var needed = tool.Takes.Where(i => !i.Optional).Select(i => i.Name).ToArray();
            if (needed.Length > 0) schema["required"] = needed;
            return Map("name", tool.Name, "title", tool.Title, "description", tool.About, "inputSchema", schema,
                "annotations", Map("readOnlyHint", tool.OnlyLooks, "destructiveHint", tool.Name == "change_preset", "openWorldHint", false));
        }

        // A mistake in a preset is an answer the AI can work with, not a broken request.
        Dictionary<string, object> Call(string name, Dictionary<string, object> given)
        {
            var tool = tools.FirstOrDefault(t => t.Name == name);
            if (tool == null) throw new Refused(-32602, "There is no tool called \"" + name + "\".");
            string text;
            bool wrong = false;
            try { text = tool.Do(given); }
            catch (Exception e)
            {
                wrong = true;
                text = e.Message;
                if (!(e is FormatException)) Console.Error.WriteLine(e);
            }
            return Map("content", new[] { Map("type", "text", "text", text) }, "isError", wrong);
        }

        static object Get(Dictionary<string, object> map, string key)
        {
            object value;
            return map.TryGetValue(key, out value) ? value : null;
        }

        static Dictionary<string, object> Map(params object[] pairs)
        {
            var map = new Dictionary<string, object>();
            for (int i = 0; i < pairs.Length; i += 2) map[(string)pairs[i]] = pairs[i + 1];
            return map;
        }

        // ---- the tools ----

        static string Word(Dictionary<string, object> given, string name, string otherwise = null)
        {
            var word = Get(given, name);
            if (word != null) return word.ToString().Trim();
            if (otherwise == null) throw new FormatException("\"" + name + "\" is missing.");
            return otherwise;
        }

        static int Seconds(Dictionary<string, object> given)
        {
            int seconds;
            if (!int.TryParse(Word(given, "seconds", "15"), out seconds) || seconds < 5 || seconds > 40) throw new FormatException("\"seconds\" goes from 5 to 40.");
            return seconds;
        }

        Preset Find(string name)
        {
            library.Refresh();
            var same = library.Presets.Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (same.Count == 0) same = library.Presets.Where(p => p.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (same.Count == 1) return same[0];
            throw new FormatException(same.Count == 0 ? "There is no preset called \"" + name + "\". list_presets shows them all."
                : "Several presets match \"" + name + "\": " + string.Join(", ", same.Select(p => p.Name + " (" + Path.GetFileName(p.File) + ")")) + ".");
        }

        static string HowTo()
        {
            using (var how = new StreamReader(Home.BuiltIn("ChatHelp.txt")))
            using (var hear = new StreamReader(Home.BuiltIn("ListenHelp.txt")))
                return (how.ReadToEnd().TrimEnd() + "\n\n" + hear.ReadToEnd().TrimEnd()).Replace("\r", "");
        }

        string List()
        {
            library.Refresh();
            var text = new StringBuilder();
            foreach (var file in library.Presets.GroupBy(p => p.File))
            {
                text.Append(Path.GetFileName(file.Key)).Append('\n');
                foreach (var line in Heading(file.Key)) text.Append(line).Append('\n');
                foreach (var group in file.GroupBy(p => p.Group))
                {
                    if (group.Key != "") text.Append("  ## ").Append(group.Key).Append('\n');
                    foreach (var p in group) text.Append("  - ").Append(p.Name).Append("  (").Append(Layout.Amps[p.Patch["AMP", "type"]]).Append(")\n");
                }
                text.Append('\n');
            }
            foreach (var problem in library.Problems) text.Append("Can't be read: ").Append(problem).Append('\n');
            text.Append(window(new[] { "state" }) ?? "The program's window is closed, so nothing can be played right now.");
            return text.ToString();
        }

        // The comment at the top of a file. That's where people write which guitar it is for.
        static IList<string> Heading(string file)
        {
            if (!file.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) return new string[0];
            try { return File.ReadLines(file).TakeWhile(l => l.StartsWith("#") && !l.StartsWith("##")).ToList(); }
            catch (IOException) { return new string[0]; }
        }

        string Add(Dictionary<string, object> given)
        {
            var came = Read(Word(given, "text"));
            if (came.Count == 0) throw new FormatException("There is no preset in that text. It starts with [Name].");
            library.Refresh();
            foreach (var p in came)
                if (library.Presets.Any(there => there.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)))
                    throw new FormatException("There is a preset called \"" + p.Name + "\" already. Use change_preset to replace it, or choose another name.");
            string group = Word(given, "group", "");
            var added = came.Select(p => { if (group != "") p.Group = group; return library.Add(p); }).ToList();
            string where = "Added to " + Path.GetFileName(added[0].File) + (added[0].Group != "" ? " under \"" + added[0].Group + "\"" : "") + ": "
                + string.Join(", ", added.Select(p => p.Name)) + ".";
            return Get(given, "play") is bool && !(bool)Get(given, "play") ? where : where + "\n" + Play(added[0]);
        }

        // An AI is used to writing for a chat, so there may be a fence around it.
        static List<Preset> Read(string text) { return Recipe.Read(text.Contains("```") ? Recipe.Clean(text) : text); }

        string Change(Dictionary<string, object> given)
        {
            var old = Find(Word(given, "name"));
            var came = Read(Word(given, "text"));
            if (came.Count != 1) throw new FormatException("Expected exactly one preset in the text, there are " + came.Count + ".");
            if (window(new[] { "unsaved", old.File, old.Name }) == "yes")
                throw new FormatException("Nothing changed: the user has turned some knobs of \"" + old.Name + "\" in the window and not saved them yet. Ask them to press Save changes or Undo there, then try again.");
            bool on = window(new[] { "playing", old.File, old.Name }) == "yes";
            old.Guitar = came[0].Guitar;
            old.AboutEnglish = came[0].AboutEnglish;
            old.AboutPolish = came[0].AboutPolish;
            old.Notes = came[0].Notes;
            var now = library.Save(old, came[0].Patch);
            return "Changed \"" + now.Name + "\" in " + Path.GetFileName(now.File) + ".\n"
                + (on || window(new[] { "state" }) == null ? Play(now) : "The user is playing something else, so the amp stays with that. play_preset switches to this one.");
        }

        string Play(Preset preset, bool mayOpen = false)
        {
            var words = new[] { "play", preset.File, preset.Name };
            string said = window(words);
            if (said != null) return said;
            if (!mayOpen) return "The program's window is closed, so nothing plays yet. If the user wants to hear it now, play_preset opens the window.";
            open();
            return window(words) ?? "The program's window did not open. Ask the user to start Katana Preset Loader, the preset is in the list.";
        }
    }
}
