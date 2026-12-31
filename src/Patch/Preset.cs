using System.Collections.Generic;

namespace KatanaLoader
{
    /// <summary>What to set on the guitar itself. The amp can't do that part.</summary>
    sealed class Guitar
    {
        public string Pickup = "";      // "neck", "both", "bridge", "neck or bridge" (either will do), or nothing
        public int? Volume, Tone;       // 0-10, as on the guitar
        public string Tuning = "";      // free text: "Eb", "drop D"

        public bool Empty { get { return Pickup == "" && Volume == null && Tone == null && Tuning == ""; } }

        public Guitar Clone() { return (Guitar)MemberwiseClone(); }

        public bool Same(Guitar other)
        {
            return Pickup == other.Pickup && Volume == other.Volume && Tone == other.Tone && Tuning == other.Tuning;
        }
    }

    /// <summary>A preset from the library: a patch and what we know about it.</summary>
    sealed class Preset
    {
        public Patch Patch = Patch.Blank();
        public string AboutEnglish = "", AboutPolish = "";
        public string Notes = "";       // the comment under the name: what the record was made with
        public Guitar Guitar = new Guitar();

        public string File = "";        // full path of the file it lives in
        public string Group = "";       // heading above it in the list
        public int Place;               // which one it is in that file, from 0

        public string Name { get { return Patch.Name; } }
        public bool IsText { get { return File.EndsWith(".txt", System.StringComparison.OrdinalIgnoreCase); } }

        public string About
        {
            get
            {
                string first = Text.Say(AboutEnglish, AboutPolish);
                return first != "" ? first : Text.Say(AboutPolish, AboutEnglish);
            }
        }
    }
}
