using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace KatanaLoader
{
    /// <summary>All the settings of one effect, for when the three knobs on the panel are not enough.</summary>
    sealed class SettingsSheet : StackPanel
    {
        const int InRow = 7;

        readonly string block;
        readonly List<Knob> knobs = new List<Knob>();
        readonly List<Field> fields;

        public event Action<string, string, int> Turned;

        public SettingsSheet(string title, string block, string effect)
        {
            this.block = block;
            // settings of an effect in MOD or FX look like "CHORUS/low rate", the rest of that block belongs to other effects
            fields = Layout.Find(block).Fields.Where(f => effect == "" ? f.Name != "type" : f.Name.StartsWith(effect)).ToList();
            Children.Add(new TextBlock { Text = title, FontSize = 22, Style = (Style)Application.Current.Resources["Title"], Margin = new Thickness(10, 6, 10, 8) });
            for (int i = 0; i < fields.Count; i += InRow)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
                foreach (var field in fields.Skip(i).Take(InRow))
                {
                    var f = field;
                    var knob = new Knob(19) { Width = 86 };
                    knob.Setup(field.Name.Substring(effect.Length).ToUpper(), field.Min, field.Max, field.Say, field.Size == 4 ? 2 : 1);
                    knob.Turned += v => { if (Turned != null) Turned(block, f.Name, v); };
                    knobs.Add(knob);
                    row.Children.Add(knob);
                }
                Children.Add(row);
            }
        }

        public void Show(Patch patch, Patch home)
        {
            for (int i = 0; i < knobs.Count; i++) knobs[i].Set(patch[block, fields[i].Name], home[block, fields[i].Name]);
        }
    }
}
