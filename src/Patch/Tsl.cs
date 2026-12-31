using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace KatanaLoader
{
    /// <summary>Tone Studio's own files: JSON, with every block of a patch as a list of hex numbers.</summary>
    static class Tsl
    {
        const string Device = "KATANA Gen3";

        /// <summary>Throws a FormatException with a sentence for the user when the file is for another amp or damaged.</summary>
        public static List<Patch> Read(string json)
        {
            return ReadPresets(json).Select(p => p.Patch).ToList();
        }

        /// <summary>The same with the notes next to each patch.</summary>
        public static List<Preset> ReadPresets(string json)
        {
            var presets = new List<Preset>();
            foreach (IList list in (IList)Open(json)["data"])
                foreach (Dictionary<string, object> item in list)
                {
                    var preset = new Preset { Patch = ReadPatch((Dictionary<string, object>)item["paramSet"]), Place = presets.Count };
                    Recipe.TakeMemo(preset, Memo(item));
                    presets.Add(preset);
                }
            return presets;
        }

        /// <summary>The name of the whole set.</summary>
        public static string NameOf(string json)
        {
            object name;
            return Open(json).TryGetValue("name", out name) ? name as string ?? "" : "";
        }

        public static string Write(string name, IEnumerable<Patch> patches)
        {
            var items = patches.Select(p => "{\"memo\":\"\",\"paramSet\":{" + string.Join(",", Layout.FileOrder.Select(b =>
                "\"PATCH%" + b.Name + "\":[\"" + string.Join("\",\"", Hex(p, b)) + "\"]")) + "}}");
            return "{\"name\":" + Serialize(name) + ",\"formatRev\":\"0000\",\"device\":\"" + Device + "\",\"data\":[[" + string.Join(",", items) + "]]}";
        }

        /// <summary>Changes one preset in the file. Its note stays as it was unless it says something else now.</summary>
        public static string Update(string json, int place, Preset p)
        {
            return Change(json, lists =>
            {
                var item = (Dictionary<string, object>)lists.SelectMany(l => l).ElementAt(place);
                var set = (Dictionary<string, object>)item["paramSet"];
                foreach (var block in Layout.FileOrder) set["PATCH%" + block.Name] = Hex(p.Patch, block);

                var before = new Preset();
                Recipe.TakeMemo(before, Memo(item));
                if (Recipe.Memo(before) == Recipe.Memo(p)) return;
                object memo;
                var inside = item.TryGetValue("memo", out memo) ? memo as Dictionary<string, object> : null;
                (inside ?? item)["memo"] = Recipe.Memo(p);
            });
        }

        public static string Add(string json, Preset p)
        {
            return Change(json, lists =>
            {
                if (lists.Count == 0) lists.Add(new List<object>());
                var set = Layout.FileOrder.ToDictionary(b => "PATCH%" + b.Name, b => (object)Hex(p.Patch, b));
                lists[lists.Count - 1].Add(new Dictionary<string, object> { { "memo", Recipe.Memo(p) }, { "paramSet", set } });
            });
        }

        public static string Remove(string json, int place)
        {
            return Change(json, lists =>
            {
                int i = 0;
                while (place >= lists[i].Count) place -= lists[i++].Count;
                lists[i].RemoveAt(place);
            });
        }

        /// <summary>
        /// The first value outside the amp's range, like "FX(1) type 33", or null. Such a patch may come from a newer
        /// Tone Studio. The knob positions don't count, the amp only shows them.
        /// </summary>
        public static string Odd(Patch p)
        {
            foreach (var block in Layout.Blocks.Where(b => !b.Name.StartsWith("PATCH_KNOB")))
                foreach (var field in block.Fields)
                {
                    int value = field.Read(p.Bytes, block.Start);
                    if (value < field.Min || value > field.Max) return block.Name + " " + field.Name + " " + value;
                }
            return null;
        }

        static string Change(string json, Action<List<List<object>>> change)
        {
            var file = Open(json);
            var lists = ((IList)file["data"]).Cast<IList>().Select(l => l.Cast<object>().ToList()).ToList();
            change(lists);
            file["data"] = lists;
            return Serialize(file);
        }

        /// <summary>The file as it is, once we are sure it has everything in its place.</summary>
        static Dictionary<string, object> Open(string json)
        {
            Dictionary<string, object> file = null;
            try { file = Json().DeserializeObject(json) as Dictionary<string, object>; }
            catch (ArgumentException) { }           // not JSON at all, or cut off
            catch (InvalidOperationException) { }
            object device = null, data = null;
            if (file == null || !file.TryGetValue("device", out device))
                throw Wrong("This is not a Tone Studio file, or it is damaged.", "To nie jest plik z Tone Studio albo jest uszkodzony.");
            if (!Equals(device, Device))
                throw Wrong("This file is for {0}. Here only sounds for the Katana Gen 3 will work.",
                    "Ten plik jest do {0}. Tu działają tylko brzmienia na Katanę Gen 3.", device);

            object set;
            bool complete = file.TryGetValue("data", out data) && data is IList && ((IList)data).Cast<object>().All(list => list is IList
                && ((IList)list).Cast<object>().All(item => item is Dictionary<string, object>
                    && ((Dictionary<string, object>)item).TryGetValue("paramSet", out set) && set is Dictionary<string, object>));
            if (!complete) throw Damaged();
            return file;
        }

        static Patch ReadPatch(Dictionary<string, object> set)
        {
            var patch = new Patch();
            foreach (var block in Layout.Blocks)
            {
                object value;
                if (!set.TryGetValue("PATCH%" + block.Name, out value)) continue;   // an older file, the default will do
                var bytes = value as IList;
                if (bytes == null) throw Damaged();
                for (int i = 0; i < block.Size && i < bytes.Count; i++)
                {
                    var hex = bytes[i] as string;
                    if (hex == null || !Regex.IsMatch(hex, "^[0-7]?[0-9A-Fa-f]$")) throw Damaged();
                    patch.Bytes[block.Start + i] = Convert.ToByte(hex, 16);
                }
            }
            var name = Layout.Find("COM");
            for (int i = name.Start; i < name.Start + name.Size; i++)
                if (patch.Bytes[i] < 32 || patch.Bytes[i] > 126) patch.Bytes[i] = 32;

            string odd = Odd(patch);
            if (odd != null)
                throw Wrong("\"{0}\" has something this program doesn't know yet: {1}. Maybe the file comes from a newer Tone Studio.",
                    "\"{0}\" ma coś, czego ten program jeszcze nie zna: {1}. Może plik jest z nowszego Tone Studio.", patch.Name, odd);
            return patch;
        }

        /// <summary>Plain text in some files, in others an object with the text inside.</summary>
        static string Memo(Dictionary<string, object> item)
        {
            object memo;
            item.TryGetValue("memo", out memo);
            var inside = memo as Dictionary<string, object>;
            if (inside != null) inside.TryGetValue("memo", out memo);
            return memo as string ?? "";
        }

        static string[] Hex(Patch p, Block block)
        {
            return Enumerable.Range(block.Start, block.Size).Select(i => p.Bytes[i].ToString("X2")).ToArray();
        }

        /// <summary>Plain ASCII, like the files from Tone Studio.</summary>
        static string Serialize(object value)
        {
            return Regex.Replace(Json().Serialize(value), @"[^\x20-\x7E]", m => "\\u" + ((int)m.Value[0]).ToString("x4"));
        }

        static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }

        static FormatException Damaged() { return Wrong("This file is damaged, a part of it is missing.", "Ten plik jest uszkodzony, brakuje w nim części."); }

        static FormatException Wrong(string english, string polish, params object[] values)
        {
            return new FormatException(string.Format(Text.Say(english, polish), values));
        }
    }
}
