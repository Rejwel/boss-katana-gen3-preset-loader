using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace KatanaLoader
{
    /// <summary>Everything inside the window. It only shows what the desk holds and tells it what was clicked.</summary>
    sealed class Board : Decorator
    {
        const double BestWidth = 1240, BestHeight = 860;    // smaller windows get everything smaller, not cut off

        readonly Desk desk;
        readonly Home home;
        readonly Grid root;
        readonly Setlist setlist;
        readonly MemoryView memory;
        readonly LampView stateLamp = new LampView();
        readonly GuitarView guitar = new GuitarView();
        readonly AmpTypes types = new AmpTypes { VerticalAlignment = VerticalAlignment.Center };
        readonly Switch variation = new Switch(15) { HorizontalAlignment = HorizontalAlignment.Center };
        readonly Dictionary<string, Knob> ampKnobs = new Dictionary<string, Knob>();
        readonly List<EffectCard> effects = new List<EffectCard>();
        readonly EqCard eq = new EqCard();
        readonly Switch noise = new Switch(18) { HorizontalAlignment = HorizontalAlignment.Left };
        readonly Knob threshold = new Knob(17), release = new Knob(17);
        readonly WrapPanel chain = new WrapPanel();
        readonly TextBlock chainTitle;
        readonly Button chainButton;

        readonly Grid layer;
        readonly TextBlock name, about, state, noteText, searchHint;
        readonly TextBox search, rename;
        readonly Border note;
        readonly Button add, folder, language, undo, save, more;
        SettingsSheet sheet;        // the last one opened, maybe not on the screen any more
        Preset shown, wanted;       // on the screen, and to be scrolled to
        bool slow;      // sending long enough to be worth a word

        public Board(Desk desk, Home home)
        {
            this.desk = desk;
            this.home = home;
            root = (Grid)Look.Xaml("Board.xaml");
            Child = root;

            Get<Rectangle>("PaperGrain").Fill = Look.Grain(3, 0.05, false);
            Get<Rectangle>("MetalGrain").Fill = Look.Grain(7, 0.045, true);
            layer = Get<Grid>("Layer");
            name = Get<TextBlock>("Name"); about = Get<TextBlock>("About"); state = Get<TextBlock>("State");
            note = Get<Border>("Note"); noteText = Get<TextBlock>("NoteText");
            search = Get<TextBox>("Search"); searchHint = Get<TextBlock>("SearchHint"); rename = Get<TextBox>("Rename");
            add = Get<Button>("Add"); folder = Get<Button>("Folder"); language = Get<Button>("Language");
            undo = Get<Button>("Undo"); save = Get<Button>("Save"); more = Get<Button>("More");
            Get<ContentControl>("StateLamp").Content = stateLamp;
            Get<ContentControl>("Guitar").Content = guitar;
            guitar.Turned += desk.Turn;
            memory = new MemoryView(desk);
            Get<ContentControl>("Memory").Content = memory;

            chainTitle = new TextBlock { FontSize = 18, Style = (Style)Application.Current.Resources["Title"], Margin = new Thickness(8, 6, 0, 4) };
            chainButton = new Button { Content = chain, Background = Brushes.Transparent, Padding = new Thickness(6, 6, 2, 3), HorizontalContentAlignment = HorizontalAlignment.Left };
            LayAmp(Get<Grid>("AmpRow"));
            LayEffects(Get<UniformGrid>("Effects"));
            LayLastRow(Get<Grid>("LastRow"));

            setlist = new Setlist(Get<StackPanel>("List"), Get<ScrollViewer>("Scroll"));
            setlist.Picked += p => { Hush(); desk.Pick(p); };
            setlist.Grabbed += Grab;
            setlist.Asked += (p, row) => { if (p != desk.Picked) desk.Pick(p); PresetMenu(row); };

            search.TextChanged += (s, e) => { searchHint.Visibility = search.Text == "" ? Visibility.Visible : Visibility.Collapsed; Relist(); };
            add.Click += (s, e) => AddMenu();
            folder.Click += (s, e) => Process.Start("explorer.exe", "\"" + desk.Library.Folder + "\"");
            language.Click += (s, e) => { Text.Polish = !Text.Polish; home["language"] = Text.Polish ? "pl" : "en"; Words(); Relist(); Refresh(); };
            undo.Click += (s, e) => desk.Undo();
            save.Click += (s, e) => desk.Save();
            more.Click += (s, e) => PresetMenu(more);
            name.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) StartRename(); };
            rename.LostKeyboardFocus += (s, e) => EndRename(true);
            rename.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter || e.Key == Key.Escape) { EndRename(e.Key == Key.Enter); e.Handled = true; } };
            note.MouseLeftButtonDown += (s, e) => Hush();

            desk.Changed += Refresh;
            desk.Listed += Relist;
            desk.Told += Say;

            Words();
            Relist();
            Refresh();
        }

        T Get<T>(string name) where T : class { return (T)root.FindName(name); }

        protected override Size MeasureOverride(Size available)
        {
            if (double.IsInfinity(available.Width) || double.IsInfinity(available.Height)) available = new Size(BestWidth, BestHeight);
            double scale = Math.Max(0.5, Math.Min(1.5, Math.Min(available.Width / BestWidth, available.Height / BestHeight)));
            var now = root.LayoutTransform as ScaleTransform;
            if (now == null || Math.Abs(now.ScaleX - scale) > 0.001) root.LayoutTransform = new ScaleTransform(scale, scale);
            return base.MeasureOverride(available);
        }

        // ---- building ----

        void LayAmp(Grid row)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(types);
            left.Children.Add(variation);
            row.Children.Add(left);
            types.Turned += v => desk.Turn("AMP", "type", v);
            variation.Pressed += () => desk.Turn("AMP", "variation", 1 - desk.Sound["AMP", "variation"]);

            var knobs = new UniformGrid { Rows = 1, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            foreach (var field in new[] { "gain", "volume", "bass", "middle", "treble", "presence" })
            {
                var knob = new Knob(31);
                string f = field;
                knob.Setup(field.ToUpper(), 0, 100);
                knob.Turned += v => desk.Turn("AMP", f, v);
                ampKnobs.Add(field, knob);
                knobs.Children.Add(knob);
            }
            Grid.SetColumn(knobs, 1);
            row.Children.Add(knobs);
        }

        void LayEffects(UniformGrid row)
        {
            foreach (var part in new[] { "booster", "mod", "fx", "delay", "reverb" })
            {
                var card = new EffectCard(part);
                card.Turned += desk.Turn;
                card.Choosing += c => Menu.Show(layer, c.Anchor, c.Kinds.Select((kind, i) => new Choice { Name = kind, Chosen = i == c.Kind, Do = () => c.Choose(i) }));
                card.Opening += c => {
                    sheet = c.Settings();
                    sheet.Show(desk.Sound, desk.Picked != null ? desk.Picked.Patch : desk.Sound);
                    Menu.Show(layer, c.Anchor, sheet);
                };
                effects.Add(card);
                row.Children.Add(card);
            }
        }

        void LayLastRow(Grid row)
        {
            foreach (double part in new[] { 2.7, 1.02, 1.28 }) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(part, GridUnitType.Star) });
            eq.Turned += desk.Turn;
            row.Children.Add(eq);

            noise.Pressed += () => desk.Turn("NS", "on", 1 - desk.Sound["NS", "on"]);
            threshold.Turned += v => desk.Turn("NS", "threshold", v);
            release.Turned += v => desk.Turn("NS", "release", v);
            var knobs = new UniformGrid { Rows = 1, Margin = new Thickness(0, 6, 0, 0) };
            knobs.Children.Add(threshold);
            knobs.Children.Add(release);
            var gate = new StackPanel();
            gate.Children.Add(noise);
            gate.Children.Add(knobs);
            Add(row, Recess(gate, new Thickness(4, 0, 4, 0)), 1);

            chainButton.Click += (s, e) => Menu.Show(layer, chainButton, Layout.Chains.Select((order, i) => new Choice {
                Name = Order(i).Replace(",", "  \u203a "), Chosen = desk.Sound["OTHER", "chain"] == i, Do = () => desk.Turn("OTHER", "chain", i) }));
            var chainBox = new StackPanel();
            chainBox.Children.Add(chainTitle);
            chainBox.Children.Add(chainButton);
            Add(row, Recess(chainBox, new Thickness(4, 0, 0, 0)), 2);
        }

        static Border Recess(UIElement inside, Thickness margin)
        {
            return new Border { Background = Look.Recess, CornerRadius = new CornerRadius(7), Padding = new Thickness(6), Margin = margin, Child = inside };
        }

        static void Add(Grid row, UIElement thing, int column)
        {
            Grid.SetColumn(thing, column);
            row.Children.Add(thing);
        }

        // ---- showing ----

        void Words()
        {
            searchHint.Text = Text.Say("Search", "Szukaj");
            add.Content = Text.Say("Add a preset", "Dodaj preset");
            folder.Content = Text.Say("Folder", "Folder");
            language.Content = Text.Polish ? "EN" : "PL";
            undo.Content = Text.Say("Undo", "Cofnij");
            save.Content = Text.Say("Save changes", "Zapisz zmiany");
            more.Content = Text.Say("More", "Wi\u0119cej");
            threshold.Setup(Text.Say("THRESHOLD", "PR\u00d3G"), 0, 100);
            release.Setup(Text.Say("RELEASE", "PUSZCZANIE"), 0, 100);
            chainTitle.Text = Text.Say("SIGNAL PATH", "TOR SYGNA\u0141U");
        }

        void Relist()
        {
            setlist.Fill(desk.Library.Presets, search.Text);
            setlist.Mark(desk.Picked, desk.Amp != null, desk.Unsaved);
            if (wanted != null && setlist.Reveal(wanted)) wanted = null;
        }

        void Refresh()
        {
            var sound = desk.Sound;
            var origin = desk.Picked != null ? desk.Picked.Patch : sound;
            if (desk.Picked != shown)
            {
                shown = desk.Picked;
                eq.Turnover(sound);
                wanted = shown != null && setlist.Reveal(shown) ? null : shown;
            }

            setlist.Mark(desk.Picked, desk.Amp != null, desk.Unsaved);
            name.Text = sound.Name;
            about.Text = desk.Picked != null ? desk.Picked.About
                : desk.KeptIn != 0 ? Text.Say("This one came out of the amp, from ", "To przysz\u0142o z pieca, z kana\u0142u ") + desk.Where(desk.KeptIn) + "." : "";
            guitar.Show(desk.Guitar);
            undo.Visibility = desk.Touched ? Visibility.Visible : Visibility.Collapsed;
            save.Visibility = desk.Touched || desk.Picked == null && desk.Amp != null ? Visibility.Visible : Visibility.Collapsed;
            save.Content = desk.Picked == null ? Text.Say("Keep in the library", "Do biblioteki") : Text.Say("Save changes", "Zapisz zmiany");

            types.Show(sound["AMP", "type"]);
            variation.Show(Text.Say("VARIATION", "VARIATION"), sound["AMP", "variation"] == 1, Look.Amber);
            foreach (var knob in ampKnobs) knob.Value.Set(sound["AMP", knob.Key], origin["AMP", knob.Key]);
            foreach (var card in effects) card.Show(sound, origin);
            if (sheet != null && Menu.Open) sheet.Show(sound, origin);
            eq.Show(sound);
            noise.Show(Text.Say("NOISE GATE", "BRAMKA"), sound["NS", "on"] == 1, Look.Green);
            threshold.Set(sound["NS", "threshold"], origin["NS", "threshold"]);
            release.Set(sound["NS", "release"], origin["NS", "release"]);
            ShowChain(sound["OTHER", "chain"]);

            ShowState();
            memory.Show();
        }

        void ShowState()
        {
            bool amp = desk.Amp != null;
            if (!desk.Sending) { slow = false; Motion.Stop(state); }
            else if (!slow) Motion.Run(state, 350, t => { }, () => { slow = true; ShowState(); });
            if (!amp) Tell(Look.Green, false, false, Text.Say("JUST LOOKING, NO AMP CONNECTED", "SAM PODGL\u0104D, PIEC NIEPOD\u0141\u0104CZONY"));
            else if (desk.Keeping != 0) Tell(Look.Amber, true, true, Text.Say("SAVING IN ", "ZAPISUJ\u0118 W ") + desk.Where(desk.Keeping));
            else if (slow) Tell(Look.Amber, true, false, Text.Say("SENDING", "WYSY\u0141AM"));
            else if (desk.KeptIn != 0) Tell(Look.Green, true, false, Text.Say("PLAYING, SAVED IN ", "GRA, ZAPISANE W ") + desk.Where(desk.KeptIn));
            else Tell(Look.Green, true, false, Text.Say("PLAYING, NOT SAVED IN THE AMP", "GRA, W PIECU NIC NIE ZAPISANE"));
        }

        void Tell(Color colour, bool on, bool blink, string text)
        {
            stateLamp.Show(colour, on, blink);
            state.Text = text;
        }

        static string Order(int chain)
        {
            var order = Layout.Chains[chain].Split(new[] { ", " }, StringSplitOptions.None).ToList();
            if (!order.Contains("delay")) order.Add("delay");
            order.Add("reverb");
            return string.Join(",", order).ToUpper();
        }

        void ShowChain(int number)
        {
            string order = Order(number);
            if ((string)chain.Tag == order) return;
            chain.Tag = order;
            chain.Children.Clear();
            foreach (var part in order.Split(','))
            {
                bool amp = part == "AMP";
                chain.Children.Add(new Border {
                    Background = amp ? Look.Ivory : Look.Raised, CornerRadius = new CornerRadius(4), Padding = new Thickness(7, 2, 7, 3), Margin = new Thickness(0, 0, 4, 4),
                    Child = new TextBlock { Text = part, FontSize = 14, Style = (Style)Application.Current.Resources["Title"], Foreground = amp ? Look.Ink : Look.Grey } });
            }
        }

        // ---- notes ----

        void Say(string text, bool wrong)
        {
            noteText.Text = text;
            note.Background = wrong ? new SolidColorBrush(Color.FromRgb(0xB3, 0x26, 0x1E)) : Look.Ink;
            note.Visibility = Visibility.Visible;
            Motion.Run(note, 160, t => note.Opacity = t, wrong ? (Action)null : () =>
                Motion.Run(note, 4200, t => note.Opacity = t < 0.95 ? 1 : (1 - t) * 20, Hush));
        }

        void Hush()
        {
            Motion.Stop(note);
            note.Visibility = Visibility.Collapsed;
        }

        // ---- menus ----

        void AddMenu()
        {
            Menu.Show(layer, add, new[] {
                new Choice { Name = Text.Say("Paste a preset  (Ctrl+V)", "Wklej przepis  (Ctrl+V)"), Do = PasteClipboard },
                new Choice { Name = Text.Say("Open a .tsl or .txt file", "Wczytaj plik .tsl albo .txt"), Do = OpenFiles },
                new Choice { Name = Text.Say("Copy the instructions for an AI chat", "Kopiuj instrukcj\u0119 dla czatu AI"), Do = () => {
                    Clipboard.SetText(new StreamReader(Home.BuiltIn("ChatHelp.txt")).ReadToEnd().TrimEnd() + "\n\n" + Text.Say(
                        "Answer with the preset in one code block, so that I can copy it.\n\nMy guitar: \nThe song, and which part of it: ",
                        "Odpowiedz samym presetem w jednym bloku kodu, \u017ceby da\u0142o si\u0119 go skopiowa\u0107. Opis napisz po polsku, w linijce opis.\n\nMoja gitara: \nPiosenka i fragment: "));
                    Say(Text.Say("Copied. Paste it into the chat, fill in the last two lines, then paste the answer here.",
                        "Skopiowane. Wklej do czatu, dopisz dwie ostatnie linijki, a odpowied\u017a wklej tutaj."), false); } },
                new Choice { Name = Text.Say("Let an AI add presets itself (MCP)", "Niech AI samo dodaje presety (MCP)"), Do = () => {
                    Clipboard.SetText(Mcp.Settings());
                    Say(Text.Say("Copied. Paste it into the MCP settings of your AI program.", "Skopiowane. Wklej do ustawie\u0144 MCP w programie z AI."), false); } },
            });
        }

        void PresetMenu(FrameworkElement by)
        {
            var choices = new List<Choice> {
                new Choice { Name = Text.Say("Rename  (F2)", "Zmie\u0144 nazw\u0119  (F2)"), Do = StartRename },
                new Choice { Name = Text.Say("Save as a new preset", "Zapisz jako nowy"), Do = desk.SaveAsNew },
                new Choice { Name = Text.Say("Copy as text", "Kopiuj jako tekst"), Do = () => Clipboard.SetText(Recipe.Write(Current())) },
                new Choice { Name = Text.Say("Export .tsl for the phone app", "Eksportuj .tsl dla apki"), Do = Export },
            };
            if (desk.Picked != null)
            {
                var preset = desk.Picked;
                choices.Add(new Choice { Name = Text.Say("Show the file", "Poka\u017c plik"), Do = () => Process.Start("explorer.exe", "/select,\"" + preset.File + "\"") });
                choices.Add(new Choice { Name = Text.Say("Delete", "Usu\u0144"), Do = () => desk.Remove(preset) });
            }
            Menu.Show(layer, by, choices);
        }

        Preset Current()
        {
            var from = desk.Picked ?? new Preset();
            return new Preset { Patch = desk.Sound, AboutEnglish = from.AboutEnglish, AboutPolish = from.AboutPolish, Notes = from.Notes, Guitar = desk.Guitar };
        }

        void OpenFiles()
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Filter = "Katana (*.tsl, *.txt)|*.tsl;*.txt" };
            if (dialog.ShowDialog() == true) desk.Import(dialog.FileNames);
        }

        void Export()
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { FileName = desk.Sound.Name.Trim() + ".tsl", Filter = "Tone Studio (*.tsl)|*.tsl" };
            if (dialog.ShowDialog() == true) Library.Export(dialog.FileName, desk.Sound.Name.Trim(), new[] { desk.Sound });
        }

        void PasteClipboard()
        {
            if (Clipboard.ContainsFileDropList()) desk.Import(Clipboard.GetFileDropList().Cast<string>());
            else if (Clipboard.ContainsText()) desk.Paste(Clipboard.GetText());
        }

        void StartRename()
        {
            rename.Text = desk.Sound.Name;
            rename.Visibility = Visibility.Visible;
            name.Visibility = Visibility.Hidden;
            rename.Focus();
            rename.SelectAll();
        }

        void EndRename(bool take)
        {
            if (rename.Visibility != Visibility.Visible) return;
            rename.Visibility = Visibility.Collapsed;
            name.Visibility = Visibility.Visible;
            string text = rename.Text.Trim();
            if (!take || text == "" || text == desk.Sound.Name) return;
            try { desk.Rename(text); }
            catch (FormatException e) { Say(e.Message, true); }
        }

        // ---- keyboard ----

        public void OnKey(KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool typing = Keyboard.FocusedElement == rename;
            if (typing) return;
            if (e.Key == Key.Escape)
            {
                if (Menu.Open) Menu.Close(layer);
                else if (note.Visibility == Visibility.Visible) Hush();
                else search.Text = "";
            }
            else if (e.Key == Key.Up || e.Key == Key.Down)
            {
                var next = setlist.Next(desk.Picked, e.Key == Key.Up ? -1 : 1);
                if (next != null && next != desk.Picked) desk.Pick(next);
            }
            else if (e.Key == Key.Enter && setlist.First != null && Keyboard.FocusedElement == search) desk.Pick(setlist.First);
            else if (e.Key == Key.F2) StartRename();
            else if (ctrl && e.Key == Key.V && !(Keyboard.FocusedElement == search && Clipboard.GetText().Length < 60)) PasteClipboard();
            else if (ctrl && e.Key == Key.S) desk.Save();
            else if (ctrl && e.Key == Key.Z && Keyboard.FocusedElement != search) desk.Undo();
            else if (ctrl && e.Key == Key.F) search.Focus();
            else return;
            e.Handled = true;
        }

        /// <summary>Typing anywhere looks for a preset.</summary>
        public void OnText(TextCompositionEventArgs e)
        {
            if (Keyboard.FocusedElement is TextBox || e.Text.Length == 0 || char.IsControl(e.Text[0])) return;
            search.Focus();
            search.Text += e.Text;
            search.CaretIndex = search.Text.Length;
            e.Handled = true;
        }

        // ---- dragging a preset to a channel ----

        Preset held;
        Point heldAt;
        Border ghost;

        void Grab(Preset preset)
        {
            held = preset;
            heldAt = Mouse.GetPosition(root);
            Mouse.Capture(this, CaptureMode.SubTree);
        }

        protected override void OnPreviewMouseMove(MouseEventArgs e)
        {
            if (held == null || desk.Amp == null) return;
            var at = e.GetPosition(root);
            if (ghost == null && (at - heldAt).Length < 8) return;
            Drag(at);
        }

        /// <summary>The preset follows the hand as a torn off piece of the setlist.</summary>
        public void Drag(Point at)
        {
            var hand = Get<Canvas>("Hand");
            if (ghost == null)
            {
                ghost = new Border {
                    Background = Look.Paper, CornerRadius = new CornerRadius(3), Padding = new Thickness(14, 5, 14, 7),
                    RenderTransform = new RotateTransform(-3),
                    Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 6, Direction = 270, Opacity = 0.5 },
                    Child = new TextBlock { Text = desk.Sound.Name, FontSize = 24, Style = (Style)Application.Current.Resources["Title"], Foreground = Look.Ink } };
                hand.Children.Add(ghost);
            }
            Canvas.SetLeft(ghost, at.X - 20);
            Canvas.SetTop(ghost, at.Y - 24);
            foreach (var pad in memory.Pads) pad.Target = Over(pad, at);
        }

        bool Over(FrameworkElement thing, Point at)
        {
            return new Rect(thing.TranslatePoint(new Point(0, 0), root), new Size(thing.ActualWidth, thing.ActualHeight)).Contains(at);
        }

        public void LetGo()
        {
            var pad = memory.Pads.FirstOrDefault(p => p.Target);
            if (ghost != null) Get<Canvas>("Hand").Children.Remove(ghost);
            ghost = null;
            var preset = held ?? desk.Picked;
            held = null;
            foreach (var p in memory.Pads) p.Target = false;
            if (pad != null) { var done = desk.Keep(pad.Slot.Index, preset); }
        }

        protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (held == null) return;
            ReleaseMouseCapture();
            LetGo();
        }
    }
}
