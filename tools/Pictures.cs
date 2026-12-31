using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IO = System.IO.Path;
using Path = System.Windows.Shapes.Path;

namespace KatanaLoader
{
    /// <summary>
    /// Makes the pictures: the icon and the frames of the two recordings in the README.
    /// It is the real window with the pretend amp, drawn off the screen, and a scripted hand.
    /// Run it with tools\pictures.ps1.
    /// </summary>
    static class Pictures
    {
        const int Width = 1240, Height = 860;
        const double Frame = 1000 / 25.0;

        static Board board;
        static Desk desk;
        static Path pointer;
        static Point at = new Point(760, 520);
        static string folder;
        static int count;

        /// <summary>pictures.exe icon | clicking | ai: writes next to itself.</summary>
        [STAThread]
        static void Main(string[] arguments)
        {
            folder = IO.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
            Text.Polish = false;
            new Application();
            Look.Use();
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            Motion.Advance(0);

            var home = new Home();
            home.Unpack("Humbuckers.txt");
            desk = new Desk(home, new Library(home.Presets), null);
            board = new Board(desk, home);
            var opening = desk.Open(new DemoLink(false));
            Until(() => desk.Amp != null);
            desk.Pick(Preset("Clean"));
            Settle();

            switch (arguments[0])
            {
                case "icon":
                    Icon(IO.Combine(folder, "app.ico"));
                    break;
                case "clicking":
                    Clicking();
                    break;
                case "ai":
                    AiAdds();
                    break;
            }
        }

        // ---- the script ----

        // What Claude wrote when it was asked for the second solo, for a Les Paul.
        const string Solo = "[Comfortably Numb]\n# Gilmour: a Black Strat, bridge pickup, a Big Muff into a Hiwatt, delay.\n"
            + "about Pink Floyd, the second solo: singing fuzz with a long echo.\nguitar bridge, volume 9, tone 8\n"
            + "amp Lead, gain 40, volume 32, bass 42, middle 62, treble 54, presence 44\nbooster MUFF FUZZ, drive 45, tone 5, bottom 0, level 58\n"
            + "chain booster, amp, mod, fx\ndelay ANALOG, 440 ms, feedback 38, level 30, high cut 5000\nreverb HALL, 2.4 s, level 28\n"
            + "eq low cut 80, lowmid 250 -2, highmid 2500 2, high cut 8000\nns 25\n";

        // The same way an AI goes, only without the second process.
        static void AiAdds()
        {
            Wait(900);
            using (var library = new Library(desk.Library.Folder, false))
            {
                var call = new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", 1 }, { "method", "tools/call" }, { "params", new Dictionary<string, object> {
                    { "name", "add_preset" }, { "arguments", new Dictionary<string, object> { { "text", Solo }, { "group", "Songs" } } } } } };
                new Mcp(library, words => Remote.Answer(desk, words), () => { }).Answer(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(call));
            }
            Wait(4200);
        }

        static void Clicking()
        {
            pointer = new Path {
                Data = Geometry.Parse("M0,0 L0,19 L4.6,14.8 L7.6,21.8 L10.6,20.5 L7.7,13.7 L13.8,13.4 Z"),
                Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 1.2, StrokeLineJoin = PenLineJoin.Round };
            ((Canvas)((FrameworkElement)board.Child).FindName("Hand")).Children.Add(pointer);
            Wait(700);
            Go(Row("Blues"), 420); desk.Pick(Preset("Blues")); Wait(1100);
            Go(Row("Metal"), 380); desk.Pick(Preset("Metal")); Wait(1200);

            var gain = board.Find<Knob>().First();
            Go(Middle(gain), 520);
            Hover(gain, true);
            Shoot(900, t => { desk.Turn("AMP", "gain", (int)Math.Round(60 + 18 * t)); at.Y -= 1.6; });
            Hover(gain, false);
            Wait(700);

            Go(Row("Metal"), 560);
            var pad = board.Find<Pad>().ElementAt(1);
            Point from = at, to = Middle(pad);
            Shoot(1000, t => { at = new Point(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t + 60 * Math.Sin(Math.PI * t)); board.Drag(at); });
            Wait(250);
            board.LetGo();
            Until(() => desk.Keeping == 0, true);
            Wait(1700);
            Go(new Point(760, 520), 500);
            Wait(300);
        }

        static void Wait(double milliseconds) { Shoot(milliseconds, t => { }); }

        static void Go(Point to, double milliseconds)
        {
            var from = at;
            Shoot(milliseconds, t => at = from + (to - from) * t);
        }

        static void Shoot(double milliseconds, Action<double> move)
        {
            int frames = (int)Math.Round(milliseconds / Frame);
            for (int i = 1; i <= frames; i++)
            {
                double t = i / (double)frames;
                move(t * t * (3 - 2 * t));
                Take();
            }
        }

        static void Take()
        {
            if (pointer != null)
            {
                Canvas.SetLeft(pointer, at.X);
                Canvas.SetTop(pointer, at.Y);
            }
            Motion.Advance(Frame);
            Lay();
            using (var stream = File.Create(IO.Combine(folder, string.Format("{0:0000}.png", count++)))) Png(board, Width, Height).Save(stream);
        }

        static Preset Preset(string name) { return desk.Library.Presets.First(p => p.Name == name); }

        static Point Row(string name) { return Middle(board.Find<SetlistRow>().First(r => r.Preset.Name == name)) - new Vector(70, -4); }

        static Point Middle(FrameworkElement thing)
        {
            return thing.TranslatePoint(new Point(thing.ActualWidth / 2, thing.ActualHeight / 2), (UIElement)board.Child);
        }

        static void Hover(UIElement thing, bool over)
        {
            thing.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = over ? Mouse.MouseEnterEvent : Mouse.MouseLeaveEvent });
        }

        static IEnumerable<T> Find<T>(this DependencyObject from) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
            {
                var child = VisualTreeHelper.GetChild(from, i);
                if (child is T) yield return (T)child;
                foreach (var deeper in child.Find<T>()) yield return deeper;
            }
        }

        // ---- the camera ----

        static void Lay()
        {
            Pump();
            board.InvalidateMeasure();
            board.Measure(new Size(Width, Height));
            board.Arrange(new Rect(0, 0, Width, Height));
            board.UpdateLayout();
            Pump();
        }

        static void Settle()
        {
            Until(() => !desk.Sending);
            for (int i = 0; i < 100; i++) Motion.Advance(20);
            Lay();
        }

        static void Until(Func<bool> done, bool filming = false)
        {
            for (int i = 0; i < 400 && !done(); i++)
            {
                if (filming) Take(); else Pump();
                Thread.Sleep(10);
            }
        }

        static void Pump()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }

        static PngBitmapEncoder Png(Visual visual, int width, int height)
        {
            var picture = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            picture.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(picture));
            return png;
        }

        // ---- the icon: a knob on a white plate ----

        static void Icon(string file)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
            var pictures = sizes.Select(size => {
                var drawing = new DrawingVisual();
                using (var dc = drawing.RenderOpen())
                {
                    double s = size;
                    var middle = new Point(s / 2, s / 2);
                    dc.DrawRoundedRectangle(Look.Ivory, null, new Rect(0, 0, s, s), s * 0.2, s * 0.2);
                    if (size > 40) Look.Knob(dc, middle, s * 0.37, 40, 0.3);
                    else
                    {
                        // too small for flutes: a black disc and a fat pointer
                        dc.DrawEllipse(Look.Ink, null, middle, s * 0.4, s * 0.4);
                        dc.PushTransform(new RotateTransform(40, middle.X, middle.Y));
                        dc.DrawRoundedRectangle(Look.Ivory, null, new Rect(s * 0.44, s * 0.15, s * 0.12, s * 0.27), s * 0.06, s * 0.06);
                        dc.Pop();
                    }
                }
                var stream = new MemoryStream();
                Png(drawing, size, size).Save(stream);
                return stream.ToArray();
            }).ToList();

            using (var write = new BinaryWriter(File.Create(file)))
            {
                write.Write((short)0); write.Write((short)1); write.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    byte side = (byte)(sizes[i] == 256 ? 0 : sizes[i]);
                    write.Write(side); write.Write(side); write.Write((short)0);
                    write.Write((short)1); write.Write((short)32); write.Write(pictures[i].Length); write.Write(offset);
                    offset += pictures[i].Length;
                }
                foreach (var picture in pictures) write.Write(picture);
            }
        }
    }
}
