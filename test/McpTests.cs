using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace KatanaLoader
{
    static partial class Tests
    {
        // The lines an AI's program sends, and what must come back.
        static void AiAddsPresets()
        {
            string folder = Path.Combine(Path.GetTempPath(), "katana-mcp-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "Songs.txt");
            File.WriteAllText(file, "# Les Paul, two humbuckers\n\n## Songs\n\n[Old one]\namp Clean, gain 20\n\n## Other\n\n[Last]\namp Lead, gain 50\n");
            var asked = new List<string>();
            try
            {
                using (var library = new Library(folder, false))
                {
                    bool turning = false, open = true, on = true;
                    var mcp = new Mcp(library, words => {
                        if (!open) return null;
                        if (words[0] == "unsaved") return turning ? "yes" : "";
                        if (words[0] == "playing") return on ? "yes" : "";
                        asked.Add(string.Join("|", words.Select(Path.GetFileName)));
                        return "It is playing.";
                    }, () => open = true);

                    // programs from before July 2026 shake hands first
                    var hello = Ask(mcp, "initialize", "{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{},\"clientInfo\":{\"name\":\"x\",\"version\":\"1\"}}");
                    Same((string)At(hello, "result", "protocolVersion"), "2025-06-18", "an older version is fine");
                    Check(((string)At(hello, "result", "instructions")).Contains("add_preset"), "it says what to do");
                    Check(mcp.Answer("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}") == null, "a notification gets no answer");
                    Same((string)At(Ask(mcp, "initialize", "{\"protocolVersion\":\"1999-01-01\"}"), "result", "protocolVersion"), "2025-11-25", "an unknown one gets our newest");
                    Check(At(Ask(mcp, "tools/list", "{}"), "result", "resultType") == null, "the older form stays the older form");

                    // newer ones put the version in every request
                    const string meta = "\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"2026-07-28\",\"io.modelcontextprotocol/clientCapabilities\":{}}";
                    var found = Ask(mcp, "server/discover", "{" + meta + "}");
                    Same((string)((object[])At(found, "result", "supportedVersions"))[0], "2026-07-28", "discovery");
                    Same((string)At(found, "result", "resultType"), "complete", "a result says that it is complete");
                    Same((int)At(Ask(mcp, "server/discover", "{" + meta.Replace("2026", "2031") + "}"), "error", "code"), -32022, "a version from the future");
                    Same((int)At(Ask(mcp, "resources/list", "{}"), "error", "code"), -32601, "something we don't have");
                    Same((int)At(Parse(mcp.Answer("{oops")), "error", "code"), -32700, "not JSON");

                    var tools = ((object[])At(Ask(mcp, "tools/list", "{" + meta + "}"), "result", "tools")).Cast<Dictionary<string, object>>().ToList();
                    Check(tools.All(t => ((string)t["description"]).Length > 40 && At(t, "inputSchema", "type").Equals("object")), "every tool explains itself");

                    string list = Call(mcp, "list_presets", "{}");
                    Check(list.Contains("Les Paul, two humbuckers") && list.Contains("## Songs") && list.Contains("Old one"), "the list shows files, headings and what they are for");
                    Check(Call(mcp, "how_to_write_a_preset", "{}").Contains("[Name"), "the format is explained");
                    Check(Call(mcp, "read_preset", "{\"name\":\"old ONE\"}").Contains("Clean"), "a preset can be read, capitals or not");

                    asked.Clear();
                    Check(Call(mcp, "add_preset", "{\"text\":\"[New solo]\\namp Lead, gian 50\"}", true).Contains("gian"), "a typo is named");
                    Same(library.Presets.Count, 2, "and nothing is added");
                    string added = Call(mcp, "add_preset", "{\"text\":\"[New solo]\\n# A Strat into a Hiwatt.\\namp Lead, gain 50\\nguitar both\",\"group\":\"songs\"}");
                    Check(added.Contains("Songs.txt") && added.Contains("It is playing."), "added and played: " + added);
                    Same(string.Join(" ", asked), "play|Songs.txt|New solo", "the window was asked to play it");
                    Same(string.Join(", ", library.Presets.Select(p => p.Name)), "Old one, New solo, Last", "it went under its heading");
                    Check(File.ReadAllText(file).Contains("# A Strat into a Hiwatt."), "with the comment");
                    Check(Call(mcp, "add_preset", "{\"text\":\"[new SOLO]\\namp Lead\"}", true).Contains("change_preset"), "no second one with the same name");

                    asked.Clear();
                    Call(mcp, "add_preset", "{\"text\":\"[Quiet]\\namp Clean\",\"play\":false}");
                    Same(asked.Count, 0, "play false leaves the amp alone");

                    Call(mcp, "change_preset", "{\"name\":\"New solo\",\"text\":\"[New solo]\\namp Lead, gain 35\\nguitar neck, tone 4\"}");
                    var changed = library.Presets.First(p => p.Name == "New solo");
                    Same(changed.Patch["AMP", "gain"], 35, "less gain");
                    Same(changed.Guitar.Pickup + changed.Guitar.Tone, "neck4", "the guitar changed too");
                    Same(string.Join(" ", asked), "play|Songs.txt|New solo", "it was on, so the amp follows");
                    on = false;
                    asked.Clear();
                    Check(Call(mcp, "change_preset", "{\"name\":\"Quiet\",\"text\":\"[Quiet]\\namp Clean, gain 30\"}").Contains("play_preset"), "another one is on, and it says how to switch");
                    Check(!asked.Any(a => a.StartsWith("play")), "the amp stays with what the user plays");
                    on = true;
                    Check(File.ReadAllText(file).StartsWith("# Les Paul, two humbuckers"), "the rest of the file is as it was");
                    turning = true;
                    Check(Call(mcp, "change_preset", "{\"name\":\"New solo\",\"text\":\"[New solo]\\namp Clean\"}", true).Contains("Save changes"), "what the user is turning by hand is left alone");
                    Same(library.Presets.First(p => p.Name == "New solo").Patch["AMP", "gain"], 35, "in the file too");

                    open = false;
                    Check(Call(mcp, "change_preset", "{\"name\":\"Quiet\",\"text\":\"[Quiet]\\namp Pushed\"}").Contains("play_preset"), "with the window closed it says how to open it");
                    Check(!open, "but doesn't open it by itself");
                    Same(Call(mcp, "play_preset", "{\"name\":\"Quiet\"}"), "It is playing.", "only playing does");
                    Check(Call(mcp, "play_preset", "{\"name\":\"nothing like it\"}", true).Contains("list_presets"), "a wrong name says where to look");
                    Check(Call(mcp, "play_preset", "{}", true).Contains("name"), "a missing argument is named");
                }
            }
            finally { Directory.Delete(folder, true); }
        }

        static Dictionary<string, object> Ask(Mcp mcp, string method, string parameters)
        {
            return Parse(mcp.Answer("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"" + method + "\",\"params\":" + parameters + "}"));
        }

        static string Call(Mcp mcp, string tool, string arguments, bool wrong = false)
        {
            var answer = Ask(mcp, "tools/call", "{\"name\":\"" + tool + "\",\"arguments\":" + arguments + "}");
            string text = (string)At((Dictionary<string, object>)((object[])At(answer, "result", "content"))[0], "text");
            Check((bool)At(answer, "result", "isError") == wrong, tool + (wrong ? " should refuse: " : " should work: ") + text);
            return text;
        }

        static Dictionary<string, object> Parse(string line)
        {
            Check(!line.Contains("\n"), "one line per message");
            return (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(line);
        }

        static object At(Dictionary<string, object> map, params string[] path)
        {
            object value = map;
            foreach (var key in path)
            {
                var here = value as Dictionary<string, object>;
                if (here == null || !here.TryGetValue(key, out value)) return null;
            }
            return value;
        }
    }
}
