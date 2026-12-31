using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace KatanaLoader
{
    /// <summary>One of the five effects: a switch, the kind, and the knobs worth having at hand.</summary>
    sealed class EffectCard : Border
    {
        static readonly Dictionary<string, string> shortNames = new Dictionary<string, string> {
            { "effect level", "LEVEL" }, { "direct mix", "DIRECT" }, { "chorus intensity", "INTENSITY" }, { "echo volume", "ECHO" },
            { "pedal position", "PEDAL" }, { "synth level", "LEVEL" }, { "1oct level", "1 OCT" }, { "2oct level", "2 OCT" },
            { "high rate", "RATE" }, { "high depth", "DEPTH" }, { "high level", "LEVEL" }, { "rise time", "RISE" }, { "trigger sens", "SENS" },
            { "lowmid gain", "MID" }, { "low gain", "LOW" }, { "high gain", "HIGH" }, { "level1", "LEVEL 1" }, { "level2", "LEVEL 2" }, { "pitch1", "PITCH" },
        };

        readonly string part;
        readonly Switch power = new Switch(18);
        readonly Button kind = new Button { HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 5, 10, 6) };
        readonly Button all = new Button { Padding = new Thickness(8, 1, 8, 3), Background = System.Windows.Media.Brushes.Transparent, Foreground = Look.Dim, FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
        readonly StackPanel below = new StackPanel();
        readonly KnobRow knobs = new KnobRow();
        string[] fields = new string[0];
        string block = "", kindNow = "";

        public event Action<string, string, int> Turned;    // block, setting, value
        public event Action<EffectCard> Choosing;           // the kind was clicked
        public event Action<EffectCard> Opening;            // all the settings, please

        public EffectCard(string part)
        {
            this.part = part;
            Background = Look.Recess;
            CornerRadius = new CornerRadius(7);
            Margin = new Thickness(4, 0, 4, 0);
            Padding = new Thickness(6, 6, 6, 8);

            power.HorizontalAlignment = HorizontalAlignment.Left;
            power.Pressed += () => Fire("SW", part, Math.Abs(on - 1));
            kind.Margin = new Thickness(4, 4, 4, 10);
            kind.Click += (s, e) => { if (Choosing != null) Choosing(this); };
            below.Children.Add(kind);
            below.Children.Add(knobs);
            all.Click += (s, e) => { if (Opening != null) Opening(this); };
            var head = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 4, 0) };
            DockPanel.SetDock(all, Dock.Right);
            head.Children.Add(power);
            head.Children.Add(all);
            var inside = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            inside.Children.Add(head);
            inside.Children.Add(below);
            Child = inside;
        }

        int on;

        public FrameworkElement Anchor { get { return kind; } }

        /// <summary>Every setting of the current kind on one sheet.</summary>
        public SettingsSheet Settings()
        {
            var sheet = new SettingsSheet(part.ToUpper() + "  " + Kinds[Kind], block, part == "mod" || part == "fx" ? Kinds[Kind] + "/" : "");
            sheet.Turned += Fire;
            return sheet;
        }

        /// <summary>All the kinds there are, for the menu, and which one is chosen.</summary>
        public string[] Kinds
        {
            get
            {
                return part == "booster" ? Layout.Boosters : part == "delay" ? Layout.Delays : part == "reverb" ? Layout.Reverbs
                    : Layout.Effects.Select(e => e.Name).ToArray();
            }
        }

        public int Kind { get; private set; }

        public void Choose(int kind)
        {
            Fire(TypeBlock, "type", kind);
        }

        string TypeBlock { get { return part == "mod" || part == "fx" ? block.Replace("FX_DETAIL", "FX") : block; } }

        public void Show(Patch patch, Patch home)
        {
            int slot = patch.Slot(part);
            bool effect = part == "mod" || part == "fx";
            block = (effect ? "FX_DETAIL" : part.ToUpper()) + "(" + slot + ")";
            Kind = patch[TypeBlock, "type"];
            on = patch["SW", part];

            // the amp marks the three sounds a button can hold with a colour
            var colour = new[] { Look.Green, Look.Red, Look.Amber }[patch["COLOR", part]];
            power.Show(part.ToUpper(), on == 1, colour);
            all.Content = Text.Say("All", "Reszta");
            below.Opacity = on == 1 ? 1 : 0.42;

            string now = block + Kind;
            if (now != kindNow)
            {
                kindNow = now;
                kind.Content = Kinds[Kind];
                Lay();
            }
            for (int i = 0; i < fields.Length; i++)
                ((Knob)knobs.Children[i]).Set(patch[block, fields[i]], home[block, fields[i]]);
        }

        void Lay()
        {
            string effect = part == "mod" || part == "fx" ? Layout.Effects[Kind].Name + "/" : "";
            fields = effect != "" ? Layout.Effects[Kind].Knobs.Select(k => effect + k).ToArray()
                : part == "booster" ? new[] { "drive", "tone", "effect level" }
                : part == "delay" ? new[] { "time", "feedback", "effect level" }
                : new[] { "time", "pre delay", "effect level" };

            var found = Layout.Find(block);
            while (knobs.Children.Count > fields.Length) knobs.Children.RemoveAt(knobs.Children.Count - 1);
            while (knobs.Children.Count < fields.Length)
            {
                var knob = new Knob(17);
                int index = knobs.Children.Count;
                knob.Turned += v => Fire(block, fields[index], v);
                knobs.Children.Add(knob);
            }
            for (int i = 0; i < fields.Length; i++)
            {
                var field = found.Find(fields[i]);
                string name = fields[i].Substring(effect.Length), label;
                if (!shortNames.TryGetValue(name, out label)) label = name.ToUpper();
                ((Knob)knobs.Children[i]).Setup(label, field.Min, field.Max, field.Say, field.Size == 4 ? 2 : 1);
            }
        }

        void Fire(string block, string field, int value)
        {
            if (Turned != null) Turned(block, field, value);
        }
    }

    /// <summary>Up to three knobs in a row, always in the same places.</summary>
    sealed class KnobRow : Panel
    {
        protected override Size MeasureOverride(Size available)
        {
            double tallest = 0;
            foreach (UIElement child in InternalChildren)
            {
                child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                tallest = Math.Max(tallest, child.DesiredSize.Height);
            }
            return new Size(0, tallest);
        }

        protected override Size ArrangeOverride(Size size)
        {
            double each = size.Width / 3;
            for (int i = 0; i < InternalChildren.Count; i++)
                InternalChildren[i].Arrange(new Rect(i * each, 0, each, size.Height));
            return size;
        }
    }
}
