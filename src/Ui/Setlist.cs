using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace KatanaLoader
{
    /// <summary>One line of the setlist. The one that is on gets inverted, like crossed out with a marker.</summary>
    sealed class SetlistRow : FrameworkElement
    {
        public readonly Preset Preset;
        bool on, over, changed;
        double glow;                // the lamp: 0 off, 1 the amp plays it
        double lit;                 // how far the black plate has come in from the left

        public event Action<SetlistRow> Pressed, Asked;     // left button, right button

        public SetlistRow(Preset preset)
        {
            Preset = preset;
            Height = 34;
            Cursor = Cursors.Hand;
        }

        public void Show(bool on, bool playing, bool changed)
        {
            double lamp = playing ? 1 : 0;
            if (this.on == on && glow == lamp && this.changed == changed) return;
            glow = lamp;
            this.changed = changed;
            if (this.on != on)
            {
                this.on = on;
                if (on) Motion.Run(this, 170, t => { lit = t; InvalidateVisual(); });
                else { Motion.Stop(this); lit = 0; }
            }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var all = new Rect(0, 1, ActualWidth, ActualHeight - 2);
            dc.DrawRoundedRectangle(over && !on ? Look.PaperShade : Brushes.Transparent, null, all, 5, 5);
            DrawWords(dc, Look.Ink, Look.InkSoft);
            if (!on) return;
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth * lit, ActualHeight)));
            dc.DrawRoundedRectangle(Look.Ink, null, all, 5, 5);
            DrawWords(dc, Look.Ivory, Look.Grey);
            dc.Pop();
        }

        void DrawWords(DrawingContext dc, Brush name, Brush rest)
        {
            var words = Look.Words(Preset.Name, 21, name);
            words.MaxTextWidth = Math.Max(20, ActualWidth - 92);
            words.MaxLineCount = 1;
            words.Trimming = TextTrimming.CharacterEllipsis;
            dc.DrawText(words, new Point(12, 4));
            Look.Write(dc, changed ? Text.Say("Changed", "Zmienione") : Layout.Amps[Preset.Patch["AMP", "type"]], 14, changed ? name : rest, ActualWidth - (on ? 30 : 12), 9, 1);
            if (on) Look.Lamp(dc, new Point(ActualWidth - 16, ActualHeight / 2), Look.Green, glow);
        }

        protected override void OnMouseEnter(MouseEventArgs e) { over = true; InvalidateVisual(); }
        protected override void OnMouseLeave(MouseEventArgs e) { over = false; InvalidateVisual(); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { if (Pressed != null) Pressed(this); }
        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) { if (Asked != null) Asked(this); }
    }

    /// <summary>Fills the paper with presets, in groups, and finds them.</summary>
    sealed class Setlist
    {
        readonly StackPanel panel;
        readonly ScrollViewer scroll;
        List<SetlistRow> rows = new List<SetlistRow>();

        public event Action<Preset> Picked;
        public event Action<Preset> Grabbed;                // pressed and maybe about to be dragged somewhere
        public event Action<Preset, FrameworkElement> Asked;

        public Setlist(StackPanel panel, ScrollViewer scroll)
        {
            this.panel = panel;
            this.scroll = scroll;
        }

        public void Fill(IList<Preset> presets, string search)
        {
            var wanted = search.Trim();
            var found = presets.Where(p => Matches(p, wanted)).OrderBy(p => p.IsText ? 0 : 1).ToList();     // yours first, then what came out of the amp
            bool manyFiles = presets.Where(p => p.Group != "").Select(p => p.File).Distinct().Count() > 1;

            panel.Children.Clear();
            rows = new List<SetlistRow>();
            string heading = null;
            foreach (var preset in found)
            {
                string file = Path.GetFileNameWithoutExtension(preset.File), text = preset.Group != "" ? preset.Group : file;
                string side = manyFiles && preset.Group != "" ? file : "";
                if (text + "/" + side != heading)
                {
                    heading = text + "/" + side;
                    panel.Children.Add(Heading(text, side, rows.Count == 0));
                }
                var row = new SetlistRow(preset);
                row.Pressed += r => { Fire(Picked, r.Preset); Fire(Grabbed, r.Preset); };
                row.Asked += r => { if (Asked != null) Asked(r.Preset, r); };
                rows.Add(row);
                panel.Children.Add(row);
            }
        }

        public void Mark(Preset picked, bool playing, Func<Preset, bool> changed)
        {
            foreach (var row in rows) row.Show(row.Preset == picked, playing, changed(row.Preset));
        }

        public Preset First { get { return rows.Count > 0 ? rows[0].Preset : null; } }

        /// <summary>The neighbour above or below, for the arrow keys.</summary>
        public Preset Next(Preset from, int step)
        {
            if (rows.Count == 0) return null;
            int at = rows.FindIndex(r => r.Preset == from);
            if (at < 0) return rows[0].Preset;
            return rows[Math.Max(0, Math.Min(rows.Count - 1, at + step))].Preset;
        }

        /// <summary>Scrolls to it. False when it is not in the list yet.</summary>
        public bool Reveal(Preset preset)
        {
            var row = rows.FirstOrDefault(r => r.Preset == preset);
            scroll.UpdateLayout();
            if (row == null || scroll.ViewportHeight == 0) return false;
            double top = row.TranslatePoint(new Point(0, 0), panel).Y;
            if (top < scroll.VerticalOffset) scroll.ScrollToVerticalOffset(Math.Max(0, top - 44));
            else if (top + row.ActualHeight > scroll.VerticalOffset + scroll.ViewportHeight)
                scroll.ScrollToVerticalOffset(top + row.ActualHeight - scroll.ViewportHeight + 12);
            return true;
        }

        static bool Matches(Preset p, string search)
        {
            return search.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).All(word =>
                Has(p.Name, word) || Has(p.AboutEnglish, word) || Has(p.AboutPolish, word) || Has(p.Group, word) ||
                Has(Layout.Amps[p.Patch["AMP", "type"]], word));
        }

        static bool Has(string text, string word)
        {
            return text.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        static UIElement Heading(string text, string side, bool first)
        {
            var line = new DockPanel { Margin = new Thickness(12, first ? 6 : 20, 12, 4) };
            var words = Label(text);
            if (side != "")
            {
                var file = Label(side);
                DockPanel.SetDock(file, Dock.Right);
                line.Children.Add(file);
            }
            line.Children.Add(words);
            return line;
        }

        static TextBlock Label(string text)
        {
            return new TextBlock {
                Text = text.ToUpper(), FontSize = 14, Foreground = Look.InkSoft, Style = (Style)Application.Current.Resources["Title"] };
        }

        static void Fire(Action<Preset> action, Preset preset)
        {
            if (action != null) action(preset);
        }
    }
}
