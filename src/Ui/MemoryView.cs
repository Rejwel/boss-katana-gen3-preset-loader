using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace KatanaLoader
{
    /// <summary>
    /// One channel of the amp: its plate, what it holds, and a button that puts the current sound there.
    /// Clicking anywhere else on it switches the amp to that channel.
    /// </summary>
    sealed class Pad : Grid
    {
        public readonly Slot Slot;
        readonly Border back = new Border { CornerRadius = new CornerRadius(7), Background = Look.Metal };
        readonly Border filling = new Border { CornerRadius = new CornerRadius(7), Background = Look.RaisedHover, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        readonly Border plate = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(7, 1, 7, 2), VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock channel, name;
        readonly Button keep = new Button { Padding = new Thickness(10, 4, 10, 5), FontSize = 15, HorizontalAlignment = HorizontalAlignment.Stretch };
        bool current, target;

        public event Action<Pad> Pressed, Kept;

        public Pad(Slot slot)
        {
            Slot = slot;
            Margin = new Thickness(0, 0, 8, 0);
            Cursor = Cursors.Hand;
            channel = Words("CH" + slot.Channel, 17);
            name = Words(slot.Name, 19);
            name.Margin = new Thickness(9, 0, 0, 0);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            plate.Child = channel;

            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            top.Children.Add(plate);
            top.Children.Add(name);
            var all = new StackPanel { Margin = new Thickness(10), VerticalAlignment = VerticalAlignment.Center };
            all.Children.Add(top);
            all.Children.Add(keep);
            Children.Add(back);
            Children.Add(filling);
            Children.Add(all);

            keep.Click += (s, e) => { if (Kept != null) Kept(this); };
            MouseLeftButtonDown += (s, e) => { if (Pressed != null) Pressed(this); };
            MouseEnter += (s, e) => Paint();
            MouseLeave += (s, e) => Paint();
        }

        static TextBlock Words(string text, double size)
        {
            return new TextBlock { Text = text, FontSize = size, Style = (Style)Application.Current.Resources["Title"], VerticalAlignment = VerticalAlignment.Center };
        }

        /// <summary>A preset is being dragged over it.</summary>
        public bool Target { get { return target; } set { if (target != value) { target = value; Paint(); } } }

        public void Show(string stored, bool current, bool busy, bool mine, double progress, bool canRestore)
        {
            this.current = current;
            name.Text = stored;
            keep.Content = mine ? Text.Say("Saving", "Zapisuj\u0119") : canRestore ? Text.Say("Undo", "Cofnij") : Text.Say("Save here", "Zapisz tu");
            keep.IsEnabled = !busy || mine;
            keep.IsHitTestVisible = !busy;
            filling.Width = mine ? ActualWidth * progress : 0;
            Paint();
        }

        void Paint()
        {
            back.Background = target ? Look.Ivory : IsMouseOver ? Look.Raised : Look.Metal;
            plate.Background = target ? Look.Ink : current ? Look.Ivory : Look.RaisedHover;
            channel.Foreground = target ? Look.Ivory : current ? Look.Ink : Look.Grey;
            name.Foreground = target ? Look.Ink : current ? Look.Ivory : Look.Grey;
        }
    }

    /// <summary>The strip at the bottom: the amp and what it remembers, or how to get it connected.</summary>
    sealed class MemoryView : Grid
    {
        readonly Desk desk;
        readonly LampView lamp = new LampView();
        readonly TextBlock title, text;
        readonly Button action = new Button { VerticalAlignment = VerticalAlignment.Center };
        readonly StackPanel pads = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        readonly List<Pad> all = new List<Pad>();
        string layout = "";

        public MemoryView(Desk desk)
        {
            this.desk = desk;
            MinHeight = 112;
            title = new TextBlock { FontSize = 20, Style = (Style)Application.Current.Resources["Title"] };
            text = new TextBlock { Style = (Style)Application.Current.Resources["Body"], FontSize = 14, Margin = new Thickness(0, 3, 0, 0), MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left };

            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(title);
            words.Children.Add(text);
            var left = new DockPanel { Margin = new Thickness(4, 0, 0, 0), LastChildFill = false };
            lamp.VerticalAlignment = VerticalAlignment.Center;
            lamp.Margin = new Thickness(0, 0, 4, 0);
            left.Children.Add(lamp);
            left.Children.Add(words);
            left.Children.Add(action);

            action.Margin = new Thickness(28, 0, 0, 0);
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Children.Add(left);
            SetColumn(pads, 1);
            Children.Add(pads);

            action.Click += (s, e) => { if (desk.Amp != null) desk.Disconnect(); else desk.Connect(); };
        }

        public IEnumerable<Pad> Pads { get { return all; } }

        public void Show()
        {
            var amp = desk.Amp;
            Lay(amp == null ? new List<Slot>() : amp.Slots);
            if (amp != null)
            {
                lamp.Show(Look.Green, true);
                title.Text = amp.Model;
                text.Text = amp.Slow ? "Bluetooth" : Text.Say("USB cable", "Kabel USB");
                action.Content = Text.Say("Disconnect", "Roz\u0142\u0105cz");
                action.Tag = null;
                action.Visibility = Visibility.Visible;
                foreach (var pad in all)
                {
                    var slot = amp.Slots.First(s => s.Index == pad.Slot.Index);
                    pad.Show(slot.Name, amp.CurrentSlot == slot.Index, desk.Keeping != 0, desk.Keeping == slot.Index, desk.Progress, desk.CanRestore == slot.Index);
                }
                return;
            }

            bool found = desk.Found != null, busy = desk.Stage == Stage.Connecting;
            lamp.Show(Look.Amber, found, busy || !found);
            title.Text = busy ? Text.Say("CONNECTING", "\u0141\u0104CZ\u0118 SI\u0118")
                : found ? Text.Say("YOUR AMP IS HERE", "JEST PIEC") : Text.Say("LOOKING FOR YOUR AMP", "SZUKAM PIECA");
            text.Text = busy ? Text.Say("A few seconds.", "Jeszcze par\u0119 sekund.")
                : !string.IsNullOrEmpty(desk.Trouble) ? desk.Trouble
                : found ? desk.Found.Name
                : Text.Say("Switch it on with the Bluetooth adapter plugged in, or connect it with a USB cable. Switch Bluetooth off on your phone, the amp talks to one of us at a time.",
                    "W\u0142\u0105cz piec z wpi\u0119tym adapterem Bluetooth albo podepnij go kablem USB. W telefonie wy\u0142\u0105cz Bluetooth, bo piec gada tylko z jednym naraz.");
            action.Content = Text.Say("Connect", "Po\u0142\u0105cz");
            action.Tag = "white";
            action.Visibility = found && !busy ? Visibility.Visible : Visibility.Collapsed;
        }

        void Lay(IList<Slot> slots)
        {
            string now = string.Join(",", slots.Select(s => s.Index));
            if (now == layout) return;
            layout = now;
            all.Clear();
            pads.Children.Clear();
            var banks = slots.GroupBy(s => s.Bank).ToList();
            bool many = slots.Count > 4;
            pads.Orientation = many ? Orientation.Vertical : Orientation.Horizontal;
            foreach (var bank in banks)
            {
                var label = new TextBlock {
                    Text = "BANK " + bank.Key, FontSize = 14, Foreground = Look.Dim, Style = (Style)Application.Current.Resources["Title"],
                    Margin = new Thickness(2, 0, 0, 5) };
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (var slot in bank)
                {
                    var pad = new Pad(slot) { Width = 138 };
                    pad.Pressed += p => desk.Press(p.Slot.Index);
                    pad.Kept += p => { var done = desk.CanRestore == p.Slot.Index ? desk.Restore() : desk.Keep(p.Slot.Index); };
                    all.Add(pad);
                    row.Children.Add(pad);
                }
                var block = new StackPanel { Margin = new Thickness(0, 0, many || bank == banks.Last() ? -8 : 8, many ? 8 : 0) };
                block.Children.Add(label);
                block.Children.Add(row);
                pads.Children.Add(block);
            }
        }
    }
}
