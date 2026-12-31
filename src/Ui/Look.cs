using System;
using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KatanaLoader
{
    /// <summary>
    /// The looks: the amp's front panel on the right, a paper setlist on the left.
    /// Colours and lettering come from Look.xaml, here are the things drawn by hand.
    /// </summary>
    static class Look
    {
        static readonly ResourceDictionary all = (ResourceDictionary)Xaml("Look.xaml");

        public static readonly Brush Ivory = Brush("Ivory"), Grey = Brush("Grey"), Dim = Brush("Dim"), Raised = Brush("Raised"),
            RaisedHover = Brush("RaisedHover"), Recess = Brush("Recess"), Metal = Brush("Metal"),
            Paper = Brush("Paper"), PaperShade = Brush("PaperShade"), Ink = Brush("Ink"), InkSoft = Brush("InkSoft");
        public static readonly Color Green = Light("Green"), Red = Light("Red"), Amber = Light("Amber");

        static readonly Typeface print = new Typeface((FontFamily)all["Print"], FontStyles.Normal, FontWeights.Bold, FontStretches.Condensed);
        static readonly Typeface plain = new Typeface((FontFamily)all["Plain"], FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        /// <summary>Must run before any of the .xaml files is loaded.</summary>
        public static void Use()
        {
            Application.Current.Resources = all;
        }

        public static object Xaml(string name)
        {
            using (var stream = Home.BuiltIn(name)) return XamlReader.Load(stream);
        }

        static Brush Brush(string key)
        {
            var brush = (Brush)all[key];
            brush.Freeze();
            return brush;
        }

        static Color Light(string key)
        {
            return ((SolidColorBrush)all[key]).Color;
        }

        // ---- lettering ----

        public static FormattedText Words(string text, double size, Brush brush, bool bold = true)
        {
#pragma warning disable 618     // the variant with the screen's DPI only matters for tiny, pixel-fitted text
            return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, bold ? print : plain, size, brush);
#pragma warning restore 618
        }

        /// <summary>Text around a point: align 0 starts there, 0.5 is centred, 1 ends there.</summary>
        public static void Write(DrawingContext dc, string text, double size, Brush brush, double x, double y, double align = 0.5, bool bold = true)
        {
            var words = Words(text, size, brush, bold);
            dc.DrawText(words, new Point(x - words.Width * align, y));
        }

        // ---- lights ----

        /// <summary>One of the small domed lamps. Brightness 0 is off.</summary>
        public static void Lamp(DrawingContext dc, Point at, Color colour, double brightness, double radius = 4.5)
        {
            if (brightness > 0.01)
            {
                var glow = new RadialGradientBrush(Fade(colour, 0.42 * brightness), Fade(colour, 0));
                dc.DrawEllipse(glow, null, at, radius * 2.9, radius * 2.9);
            }
            dc.DrawEllipse(lampOff, null, at, radius, radius);
            if (brightness > 0.01)
            {
                var lit = new RadialGradientBrush {
                    GradientOrigin = new Point(0.42, 0.36), Center = new Point(0.5, 0.5), RadiusX = 0.62, RadiusY = 0.62 };
                lit.GradientStops.Add(new GradientStop(Mix(colour, Colors.White, 0.75), 0));
                lit.GradientStops.Add(new GradientStop(Mix(colour, Colors.White, 0.12), 0.45));
                lit.GradientStops.Add(new GradientStop(Mix(colour, Colors.Black, 0.18), 1));
                lit.Opacity = brightness;
                dc.DrawEllipse(lit, null, at, radius, radius);
            }
        }

        static readonly Brush lampOff = Frozen(new RadialGradientBrush(Color.FromRgb(0x4A, 0x46, 0x41), Color.FromRgb(0x24, 0x22, 0x20)) {
            GradientOrigin = new Point(0.4, 0.3) });

        // ---- the knob ----

        static readonly Brush knobShadow = Frozen(new RadialGradientBrush(new GradientStopCollection {
            new GradientStop(Color.FromArgb(200, 0, 0, 0), 0.55), new GradientStop(Color.FromArgb(0, 0, 0, 0), 1) }));
        static readonly Brush knobSide = Frozen(new LinearGradientBrush(Color.FromRgb(0x42, 0x40, 0x3C), Color.FromRgb(0x10, 0x0F, 0x0E), 90));
        static readonly Brush knobTop = Frozen(new LinearGradientBrush(Color.FromRgb(0x4C, 0x49, 0x45), Color.FromRgb(0x1D, 0x1C, 0x1A), 90));
        static readonly Pen knobRim = Frozen(new Pen(Frozen(new LinearGradientBrush(
            Color.FromArgb(70, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90)), 1));
        static readonly Pen knobEdge = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromRgb(0x08, 0x08, 0x07))), 1));
        static readonly Geometry flutes = MakeFlutes();

        /// <summary>The amp's black knob with a white pointer. The light stays above while the knob turns.</summary>
        public static void Knob(DrawingContext dc, Point at, double radius, double angle, double shade = 1)
        {
            dc.PushOpacity(shade);
            dc.DrawEllipse(knobShadow, null, new Point(at.X, at.Y + radius * 0.2), radius * 1.32, radius * 1.3);
            dc.Pop();

            var side = flutes.Clone();
            var place = new TransformGroup();
            place.Children.Add(new RotateTransform(angle));
            place.Children.Add(new ScaleTransform(radius, radius));
            place.Children.Add(new TranslateTransform(at.X, at.Y));
            side.Transform = place;
            dc.DrawGeometry(knobSide, knobEdge, side);
            dc.DrawEllipse(knobTop, knobRim, at, radius * 0.8, radius * 0.8);

            double width = Math.Max(2.2, radius * 0.115);
            dc.PushTransform(new RotateTransform(angle, at.X, at.Y));
            dc.DrawRoundedRectangle(Ivory, null, new Rect(at.X - width / 2, at.Y - radius * 0.92, width, radius * 0.42), width * 0.25, width * 0.25);
            dc.Pop();
        }

        static Geometry MakeFlutes()
        {
            const int count = 10, steps = count * 18;
            var shape = new StreamGeometry();
            using (var draw = shape.Open())
                for (int i = 0; i <= steps; i++)
                {
                    double turn = 2 * Math.PI * i / steps, dent = Math.Pow(0.5 - 0.5 * Math.Cos(turn * count), 3);
                    var p = new Point(Math.Sin(turn) * (1 - 0.075 * dent), -Math.Cos(turn) * (1 - 0.075 * dent));
                    if (i == 0) draw.BeginFigure(p, true, true);
                    else draw.LineTo(p, false, true);
                }
            shape.Freeze();
            return shape;
        }

        // ---- materials ----

        /// <summary>A fine grain to lay over a flat colour, so that metal and paper stop looking like plastic.</summary>
        public static Brush Grain(int seed, double strength, bool light)
        {
            const int size = 256;
            var random = new Random(seed);
            var pixels = new byte[size * size * 4];
            for (int i = 0; i < pixels.Length; i += 4)
            {
                byte alpha = (byte)(255 * strength * random.NextDouble()), tone = light ? alpha : (byte)0;
                pixels[i] = pixels[i + 1] = pixels[i + 2] = tone;      // premultiplied
                pixels[i + 3] = alpha;
            }
            var picture = BitmapSource.Create(size, size, 96, 96, PixelFormats.Pbgra32, null, pixels, size * 4);
            return Frozen(new ImageBrush(picture) {
                TileMode = TileMode.Tile, Viewport = new Rect(0, 0, size, size), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None });
        }

        // ---- small helpers ----

        public static Color Mix(Color a, Color b, double part)
        {
            return Color.FromRgb((byte)(a.R + (b.R - a.R) * part), (byte)(a.G + (b.G - a.G) * part), (byte)(a.B + (b.B - a.B) * part));
        }

        public static Color Fade(Color c, double opacity)
        {
            return Color.FromArgb((byte)(255 * opacity), c.R, c.G, c.B);
        }

        static T Frozen<T>(T thing) where T : Freezable
        {
            thing.Freeze();
            return thing;
        }
    }
}
