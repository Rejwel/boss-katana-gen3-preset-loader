using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace KatanaLoader
{
    /// <summary>The two equalisers, one before the amp and one after it. The curve shows one at a time.</summary>
    sealed class EqCard : Border
    {
        readonly Switch before = new Switch(18), after = new Switch(18);
        readonly EqGraph graph = new EqGraph();
        int shown = 2;
        Patch patch;

        public event Action<string, string, int> Turned;

        public EqCard()
        {
            Background = Look.Recess;
            CornerRadius = new CornerRadius(7);
            Margin = new Thickness(0, 0, 4, 0);
            Padding = new Thickness(6, 6, 6, 6);

            before.Pressed += () => Press(1);
            after.Pressed += () => Press(2);
            graph.Turned += (block, field, value) => Fire(block, field, value);

            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(after);
            head.Children.Add(before);
            var all = new DockPanel();
            DockPanel.SetDock(head, Dock.Top);
            all.Children.Add(head);
            all.Children.Add(graph);
            Child = all;
        }

        // The first press brings a curve up, the next one switches that equaliser on or off.
        void Press(int number)
        {
            if (shown == number) { Fire("EQ_EACH(" + number + ")", "on", 1 - patch["EQ_EACH(" + number + ")", "on"]); return; }
            shown = number;
            Show(patch);
        }

        /// <summary>A new preset: bring up the equaliser it uses.</summary>
        public void Turnover(Patch patch)
        {
            shown = patch["EQ_EACH(2)", "on"] == 0 && patch["EQ_EACH(1)", "on"] == 1 ? 1 : 2;
        }

        public void Show(Patch patch)
        {
            this.patch = patch;
            after.Show(Text.Say("EQ AFTER THE AMP", "EQ ZA WZMAKIEM"), patch["EQ_EACH(2)", "on"] == 1, Look.Green, shown != 2);
            before.Show(Text.Say("EQ BEFORE IT", "EQ PRZED NIM"), patch["EQ_EACH(1)", "on"] == 1, Look.Green, shown != 1);
            graph.Show(patch, shown);
        }

        void Fire(string block, string field, int value)
        {
            if (Turned != null) Turned(block, field, value);
        }
    }

    /// <summary>The curve itself. Every dot can be dragged: sideways for the frequency, up and down for the gain.</summary>
    sealed class EqGraph : FrameworkElement
    {
        sealed class Dot
        {
            public string Name, Gain, Frequency;    // names of the settings, null when it only moves one way
            public double Hertz;                    // where it stands when it has no frequency to set
            public double[] Choices;
        }

        const double Lowest = 30, Highest = 16000, Range = 16;      // Hz, Hz, dB up and down

        static readonly Dot[] parametric = {
            new Dot { Name = "LOW CUT", Frequency = "low cut", Choices = Layout.LowCut },
            new Dot { Name = "LOW", Gain = "low gain", Hertz = 80 },
            new Dot { Name = "LOW-MID", Gain = "lowmid gain", Frequency = "lowmid freq", Choices = Layout.Frequencies },
            new Dot { Name = "HIGH-MID", Gain = "highmid gain", Frequency = "highmid freq", Choices = Layout.Frequencies },
            new Dot { Name = "HIGH", Gain = "high gain", Hertz = 8000 },
            new Dot { Name = "HIGH CUT", Frequency = "high cut", Choices = Layout.HighCut },
        };
        static readonly Dot[] graphic = new[] { "31hz", "62hz", "125hz", "250hz", "500hz", "1khz", "2khz", "4khz", "8khz", "16khz" }
            .Select((band, i) => new Dot { Name = "", Gain = band, Hertz = 31.25 * Math.Pow(2, i) }).ToArray();

        static readonly Pen line = Round(Look.Ivory, 2.5), lineOff = Round(Look.Dim, 2.5);
        static readonly Brush fill = Faint(0.13), fillOff = Faint(0.05);

        double[] now = new double[0];       // the curve on screen, in dB, while it travels to a new one
        Dot[] dots = parametric;
        Patch patch;
        string block = "";
        bool on;
        int over = -1, held = -1;

        public event Action<string, string, int> Turned;

        public void Show(Patch patch, int number)
        {
            this.patch = patch.Clone();
            bool wasOn = on;
            on = patch["EQ_EACH(" + number + ")", "on"] == 1;
            bool bands = patch["EQ_EACH(" + number + ")", "type"] == 1;
            dots = bands ? graphic : parametric;
            block = (bands ? "EQ_GE10(" : "EQ_PEQ(") + number + ")";

            var target = Curve();
            if (now.Length != target.Length || held >= 0) { now = target; Motion.Stop(this); InvalidateVisual(); return; }
            if (wasOn == on && now.Zip(target, (a, b) => Math.Abs(a - b)).Max() < 0.01) return;
            var from = now;
            Motion.Run(this, 380, t => {
                now = from.Zip(target, (a, b) => a + (b - a) * t).ToArray();
                InvalidateVisual();
            });
        }

        // ---- the sums ----

        double[] Curve()
        {
            const int steps = 120;
            var curve = new double[steps + 1];
            for (int i = 0; i <= steps; i++)
            {
                double f = Lowest * Math.Pow(Highest / Lowest, i / (double)steps), db = patch[block, "level"];
                foreach (var dot in dots)
                {
                    double gain = dot.Gain == null ? 0 : patch[block, dot.Gain], hertz = Hertz(dot);
                    if (dot.Gain == null) db += hertz == 0 ? 0 : Cut(dot.Name == "LOW CUT" ? hertz / f : f / hertz);
                    else if (dot.Frequency != null) db += Bell(f, hertz, Layout.Widths[patch[block, dot.Frequency.Replace("freq", "q")]], gain);
                    else if (dot.Name == "") db += Bell(f, hertz, 1.4, gain);
                    else db += gain / (1 + Math.Pow(dot.Name == "LOW" ? f / 160 : 3500 / f, 2));
                }
                curve[i] = db;
            }
            return curve;
        }

        static double Cut(double ratio) { return -10 * Math.Log10(1 + Math.Pow(ratio, 4)); }

        static double Bell(double f, double centre, double q, double gain)
        {
            double a = Math.Pow(10, gain / 40), x = f / centre - centre / f, x2 = x * x * q * q;
            return 10 * Math.Log10((x2 + a * a) / (x2 + 1 / (a * a)));
        }

        double Hertz(Dot dot)
        {
            return dot.Frequency == null ? dot.Hertz : dot.Choices[patch[block, dot.Frequency]];
        }

        // ---- the picture ----

        Rect Area { get { return new Rect(8, 4, Math.Max(1, ActualWidth - 16), Math.Max(1, ActualHeight - 26)); } }

        double X(double hertz) { var a = Area; return a.X + a.Width * Math.Log(hertz / Lowest) / Math.Log(Highest / Lowest); }
        double Y(double db) { var a = Area; return a.Y + a.Height * (0.5 - Math.Max(-Range, Math.Min(Range, db)) / (2 * Range)); }

        Point Place(Dot dot)
        {
            double hertz = Hertz(dot);
            double x = hertz == 0 ? (dot.Name == "LOW CUT" ? Area.Left : Area.Right) : X(Math.Max(Lowest, Math.Min(Highest, hertz)));
            return new Point(x, dot.Gain == null ? Area.Bottom - 6 : Y(patch[block, dot.Gain]));
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            if (patch == null || now.Length == 0) return;
            var a = Area;
            var curve = new StreamGeometry();
            var under = new StreamGeometry();
            using (var c = curve.Open())
            using (var u = under.Open())
            {
                u.BeginFigure(new Point(a.Left, Y(0)), true, true);
                for (int i = 0; i < now.Length; i++)
                {
                    var p = new Point(a.Left + a.Width * i / (now.Length - 1), Y(now[i]));
                    if (i == 0) c.BeginFigure(p, false, false); else c.LineTo(p, true, true);
                    u.LineTo(p, false, false);
                }
                u.LineTo(new Point(a.Right, Y(0)), false, false);
            }
            dc.DrawGeometry(on ? fill : fillOff, null, under);
            dc.DrawGeometry(null, on ? line : lineOff, curve);

            foreach (int hertz in new[] { 100, 1000, 10000 })
                Look.Write(dc, hertz < 1000 ? "100 Hz" : hertz / 1000 + " kHz", 13, Look.Dim, X(hertz), a.Bottom + 5);

            for (int i = 0; i < dots.Length; i++)
            {
                var p = Place(dots[i]);
                bool active = i == over || i == held;
                double r = active ? 7 : 5;
                if (dots[i].Gain == null)       // the cuts are little sliders at the bottom edge
                    dc.DrawRoundedRectangle(on ? Look.Ivory : Look.Dim, null, new Rect(p.X - r / 2, p.Y - r - 1, r, 2 * r + 2), r / 2, r / 2);
                else
                {
                    dc.DrawEllipse(Look.Recess, null, p, r + 2.5, r + 2.5);
                    dc.DrawEllipse(on ? Look.Ivory : Look.Dim, null, p, r, r);
                }
            }
            int told = held >= 0 ? held : over;
            if (told >= 0) Look.Write(dc, Tell(dots[told]), 15, Look.Ivory, a.Right - 4, a.Top, 1);
        }

        string Tell(Dot dot)
        {
            string told = dot.Name != "" ? dot.Name : dot.Gain.ToUpper();
            if (dot.Frequency != null) told += "  " + Layout.Find(block).Find(dot.Frequency).Say(patch[block, dot.Frequency]);
            return dot.Gain == null ? told : told + "  " + Knob.Signed(patch[block, dot.Gain]) + " dB";
        }

        // ---- the hand ----

        int Nearest(Point p)
        {
            int best = -1;
            double closest = 16;
            for (int i = 0; i < dots.Length; i++)
            {
                double distance = (Place(dots[i]) - p).Length;
                if (distance < closest) { closest = distance; best = i; }
            }
            return best;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var p = e.GetPosition(this);
            if (held < 0)
            {
                int found = Nearest(p);
                if (found != over) { over = found; Cursor = over < 0 ? null : Cursors.Hand; InvalidateVisual(); }
                return;
            }
            var dot = dots[held];
            var a = Area;
            if (dot.Frequency != null)
            {
                double hertz = Lowest * Math.Pow(Highest / Lowest, (p.X - a.X) / a.Width);
                int best = Enumerable.Range(0, dot.Choices.Length).OrderBy(i =>
                    Math.Abs(Math.Log((dot.Choices[i] == 0 ? (dot.Name == "LOW CUT" ? 15 : 19000) : dot.Choices[i]) / hertz))).First();
                Fire(dot.Frequency, best);
            }
            if (dot.Gain != null)
            {
                var field = Layout.Find(block).Find(dot.Gain);
                Fire(dot.Gain, Math.Max(field.Min, Math.Min(field.Max, (int)Math.Round((0.5 - (p.Y - a.Y) / a.Height) * 2 * Range))));
            }
        }

        void Fire(string field, int value)
        {
            if (patch[block, field] != value && Turned != null) Turned(block, field, value);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            held = Nearest(e.GetPosition(this));
            if (held < 0) return;
            if (e.ClickCount == 2 && dots[held].Gain != null) { int i = held; held = -1; Fire(dots[i].Gain, 0); return; }
            CaptureMouse();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); }
        protected override void OnLostMouseCapture(MouseEventArgs e) { held = -1; InvalidateVisual(); }
        protected override void OnMouseLeave(MouseEventArgs e) { over = -1; InvalidateVisual(); }

        static Pen Round(Brush brush, double width)
        {
            var pen = new Pen(brush, width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();
            return pen;
        }

        static Brush Faint(double opacity)
        {
            var brush = new SolidColorBrush(Look.Fade(((SolidColorBrush)Look.Ivory).Color, opacity));
            brush.Freeze();
            return brush;
        }
    }
}
