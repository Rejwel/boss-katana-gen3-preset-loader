using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace KatanaLoader
{
    /// <summary>The frame around the board: size, title bar, keys and files dropped from outside.</summary>
    sealed class MainWindow : Window
    {
        readonly Desk desk;
        readonly Board board;
        readonly Home home;

        public MainWindow(Desk desk, Home home)
        {
            this.desk = desk;
            this.home = home;
            Title = "Katana Preset Loader";
            Background = (System.Windows.Media.Brush)Application.Current.Resources["Room"];
            MinWidth = 760;
            MinHeight = 540;
            AllowDrop = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var area = SystemParameters.WorkArea;
            Width = Math.Min(1290, area.Width * 0.94);
            Height = Math.Min(930, area.Height * 0.96);
            Remembered();
            Content = board = new Board(desk, home);

            PreviewKeyDown += (s, e) => board.OnKey(e);
            PreviewTextInput += (s, e) => board.OnText(e);
            DragOver += (s, e) => { e.Effects = Files(e) != null ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            Drop += (s, e) => { var files = Files(e); if (files != null) { Activate(); desk.Import(files); } };
            Closed += (s, e) => { Remember(); desk.Dispose(); };
        }

        static string[] Files(DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return null;
            files = files.Where(f => new[] { ".tsl", ".txt" }.Contains(Path.GetExtension(f).ToLowerInvariant())).ToArray();
            return files.Length > 0 ? files : null;
        }

        void Remembered()
        {
            var size = home["window"].Split(' ');
            double w, h;
            if (size.Length != 2 || !double.TryParse(size[0], NumberStyles.Float, CultureInfo.InvariantCulture, out w)
                || !double.TryParse(size[1], NumberStyles.Float, CultureInfo.InvariantCulture, out h)) return;
            Width = Math.Min(w, SystemParameters.WorkArea.Width);
            Height = Math.Min(h, SystemParameters.WorkArea.Height);
        }

        void Remember()
        {
            if (WindowState == WindowState.Normal)
                home["window"] = string.Format(CultureInfo.InvariantCulture, "{0:0} {1:0}", Width, Height);
        }

        // Windows draws the title bar; ask for a dark one in our colour.
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var handle = new WindowInteropHelper(this).Handle;
            int dark = 1, colour = 0x111213;
            DwmSetWindowAttribute(handle, 20, ref dark, 4);
            DwmSetWindowAttribute(handle, 35, ref colour, 4);
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int what, ref int value, int size);
    }
}
