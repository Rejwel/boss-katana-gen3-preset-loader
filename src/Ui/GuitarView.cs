using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace KatanaLoader
{
    /// <summary>
    /// What to set on the guitar: the three-way pickup switch and the two knobs. The amp can't turn those,
    /// so this is a note to yourself. Click the switch or drag the knobs to change it.
    /// </summary>
    sealed class GuitarView : FrameworkElement
    {
        const double SwitchWidth = 156, KnobWidth = 58, TuningWidth = 66;

        static readonly string[] positions = { "neck", "both", "bridge" };
        static readonly Brush cream = new LinearGradientBrush(Color.FromRgb(0xF6, 0xEA, 0xCB), Color.FromRgb(0xD9, 0xC6, 0x98), 90);
        static readonly Brush gold = new RadialGradientBrush(Color.FromRgb(0xE9, 0xC0, 0x6A), Color.FromRgb(0x9A, 0x6E, 0x22)) { GradientOrigin = new Point(0.4, 0.25) };
        static readonly Brush goldSide = new LinearGradientBrush(Color.FromRgb(0xB9, 0x8A, 0x35), Color.FromRgb(0x4E, 0x36, 0x0E), 90);

        Guitar guitar = new Guitar();
        double lever, leaning;          // where the switch is and where it is going, in degrees
        int over = -1, held = -1;       // 0 the switch, 1 volume, 2 tone
        double heldY;
        int heldValue;

        public event Action<Guitar> Turned;

        public void Show(Guitar guitar)
        {
            this.guitar = guitar;
            double to = guitar.Pickup == "both" ? 0 : guitar.Pickup == "bridge" ? 42 : guitar.Pickup == "" ? 0 : -42;
            if (to != leaning)
            {
                double from = lever;
                leaning = to;
                Motion.Run(this, 160, t => { lever = from + (to - from) * t; InvalidateVisual(); });
            }
            InvalidateMeasure();
            InvalidateVisual();
        }

        protected override Size MeasureOverride(Size available)
        {
            return new Size(SwitchWidth + 2 * KnobWidth + (guitar.Tuning != "" ? TuningWidth : 0), 68);
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            string p = guitar.Pickup;
            bool neck = p == "neck" || p == "both" || p == "neck or bridge", bridge = p == "bridge" || p == "both" || p == "neck or bridge";
            var at = new Point(SwitchWidth / 2, 31);
            dc.DrawEllipse(over == 0 ? Look.RaisedHover : Look.Raised, null, at, 15, 15);
            dc.DrawEllipse(Look.Recess, null, at, 9, 9);
            if (p == "neck or bridge") Tip(dc, at, 42, 0.4);
            Tip(dc, at, lever, p == "" ? 0.35 : 1);
            Look.Write(dc, Text.Say("NECK", "GRYF"), 15, neck ? Look.Ivory : Look.Dim, at.X - 27, 14, 1);
            Look.Write(dc, Text.Say("BRIDGE", "MOSTEK"), 15, bridge ? Look.Ivory : Look.Dim, at.X + 27, 14, 0);
            Look.Write(dc, p == "both" ? Text.Say("BOTH PICKUPS", "OBA NARAZ") : p == "neck or bridge" ? Text.Say("EITHER ONE", "KT\u00d3RY CHCESZ") : Text.Say("PICKUP", "PRZETWORNIK"),
                12, Look.Dim, at.X, 51);

            TopHat(dc, SwitchWidth + KnobWidth / 2, guitar.Volume, "VOLUME", 1);
            TopHat(dc, SwitchWidth + KnobWidth * 1.5, guitar.Tone, "TONE", 2);
            if (guitar.Tuning == "") return;
            double x = SwitchWidth + 2 * KnobWidth + TuningWidth / 2;
            Look.Write(dc, guitar.Tuning, 24, Look.Ivory, x, 10);
            Look.Write(dc, Text.Say("TUNING", "STR\u00d3J"), 12, Look.Dim, x, 51);
        }

        static void Tip(DrawingContext dc, Point at, double angle, double opacity)
        {
            dc.PushOpacity(opacity);
            dc.PushTransform(new RotateTransform(angle, at.X, at.Y));
            dc.DrawRoundedRectangle(cream, null, new Rect(at.X - 5, at.Y - 26, 10, 26), 5, 5);
            dc.Pop();
            dc.Pop();
        }

        // Nothing written down means: leave it all the way up.
        void TopHat(DrawingContext dc, double x, int? number, string label, int index)
        {
            dc.PushOpacity(number == null && over != index ? 0.4 : 1);
            dc.DrawEllipse(goldSide, null, new Point(x, 27.5), 20, 20);
            dc.DrawEllipse(gold, null, new Point(x, 26), 15.5, 15.5);
            Look.Write(dc, (number ?? 10).ToString(), 20, Look.Ink, x, 13.5);
            dc.Pop();
            Look.Write(dc, label, 12, Look.Dim, x, 51);
        }

        // ---- the hand ----

        int Find(Point p)
        {
            return p.X < SwitchWidth ? 0 : p.X < SwitchWidth + KnobWidth ? 1 : p.X < SwitchWidth + 2 * KnobWidth ? 2 : -1;
        }

        void Change(Action<Guitar> change)
        {
            var next = guitar.Clone();
            change(next);
            if (!next.Same(guitar) && Turned != null) Turned(next);
        }

        void Turn(int index, int value)
        {
            value = Math.Max(0, Math.Min(10, value));
            Change(g => { if (index == 1) g.Volume = value; else g.Tone = value; });
        }

        int ValueOf(int index) { return (index == 1 ? guitar.Volume : guitar.Tone) ?? 10; }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            var p = e.GetPosition(this);
            int found = Find(p);
            if (found == 0)
            {
                // a click on a side flips the switch there, a click on the switch goes to the next position
                double x = p.X - SwitchWidth / 2;
                string to = x < -24 ? "neck" : x > 24 ? "bridge" : positions[(Array.IndexOf(positions, guitar.Pickup) + 1) % 3];
                Change(g => g.Pickup = to);
            }
            else if (found > 0)
            {
                held = found;
                heldY = p.Y;
                heldValue = ValueOf(found);
                CaptureMouse();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var p = e.GetPosition(this);
            if (held > 0) { Turn(held, heldValue + (int)Math.Round((heldY - p.Y) / 9)); return; }
            int now = Find(p);
            if (now == over) return;
            over = now;
            Cursor = now < 0 ? null : Cursors.Hand;
            InvalidateVisual();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            int found = Find(e.GetPosition(this));
            if (found > 0) Turn(found, ValueOf(found) + Math.Sign(e.Delta));
            e.Handled = true;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); }
        protected override void OnLostMouseCapture(MouseEventArgs e) { held = -1; }
        protected override void OnMouseLeave(MouseEventArgs e) { over = -1; InvalidateVisual(); }
    }
}
