using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace KatanaLoader
{
    /// <summary>
    /// A knob with its name above and its number below. Drag it up and down, use the wheel,
    /// or double-click to go back to what the preset says.
    /// </summary>
    sealed class Knob : FrameworkElement
    {
        const double Sweep = 145;           // degrees each way from the top, like on the amp
        const double Travel = 180;          // pixels of dragging from one end to the other

        readonly double radius;
        string label = "";
        int min, max = 100, value, home;
        double shown;                       // where the pointer is right now, 0 to 1
        double bend = 1;                    // above 1 the first part of the turn is finer, for times
        Func<int, string> write = Number;
        double dragFrom, dragStart;
        bool dragging, over;

        public event Action<int> Turned;    // only when a hand turns it

        public Knob(double radius)
        {
            this.radius = radius;
            Cursor = Cursors.Hand;
        }

        public static string Number(int n) { return n.ToString(); }
        public static string Signed(int n) { return n > 0 ? "+" + n : n.ToString(); }

        public void Setup(string label, int min, int max, Func<int, string> write = null, double bend = 1)
        {
            this.label = label;
            this.min = min;
            this.max = max;
            this.bend = bend;
            this.write = write ?? (min < 0 ? (Func<int, string>)Signed : Number);
            value = Math.Max(min, Math.Min(max, value));
            Motion.Stop(this);
            shown = Position(value);
            InvalidateVisual();
        }

        public int Value { get { return value; } }

        /// <summary>Moves the knob to a value. It travels there, so you see what changed.</summary>
        public void Set(int to, int home)
        {
            this.home = home;
            if (dragging) return;
            value = Math.Max(min, Math.Min(max, to));
            double from = shown, target = Position(value);
            if (Math.Abs(from - target) < 0.0005) { shown = target; InvalidateVisual(); return; }
            Motion.Run(this, 260 + 260 * Math.Abs(target - from), t => {
                shown = from + (target - from) * t;
                InvalidateVisual();
            });
        }

        double Position(int v) { return max == min ? 0 : Math.Pow((v - min) / (double)(max - min), 1 / bend); }
        int At(double position) { return (int)Math.Round(min + (max - min) * Math.Pow(position, bend)); }

        protected override Size MeasureOverride(Size available)
        {
            return new Size(radius * 2.9, radius * 2.35 + 42);
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            double x = ActualWidth / 2;
            var at = new Point(x, 22 + radius * 1.12);
            Look.Write(dc, label, radius > 24 ? 16 : 14, Look.Ivory, x, 0);

            Tick(dc, at, -Sweep);
            Tick(dc, at, Sweep);
            if (min < 0 && max == -min) Tick(dc, at, 0);
            Look.Knob(dc, at, radius, -Sweep + 2 * Sweep * shown);

            Look.Write(dc, write(At(shown)), radius > 24 ? 16 : 14, over || dragging ? Look.Ivory : Look.Grey, x, at.Y + radius * 1.14);
        }

        void Tick(DrawingContext dc, Point at, double angle)
        {
            double length = radius * 0.17;
            dc.PushTransform(new RotateTransform(angle, at.X, at.Y));
            dc.DrawRectangle(Look.Grey, null, new Rect(at.X - 0.9, at.Y - radius * 1.18 - length, 1.8, length));
            dc.Pop();
        }

        // ---- the hand ----

        void Turn(int to)
        {
            to = Math.Max(min, Math.Min(max, to));
            if (to == value) return;
            value = to;
            Motion.Stop(this);
            shown = Position(value);
            InvalidateVisual();
            if (Turned != null) Turned(value);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2) { Set(home, home); if (Turned != null) Turned(home); return; }
            dragging = CaptureMouse();
            dragStart = e.GetPosition(this).Y;
            dragFrom = Position(value);
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!dragging) return;
            double y = e.GetPosition(this).Y;
            bool fine = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            double position = Math.Max(0, Math.Min(1, dragFrom + (dragStart - y) / (fine ? Travel * 5 : Travel)));
            Turn(At(position));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            ReleaseMouseCapture();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            dragging = false;
            InvalidateVisual();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            int step = Math.Max(1, (int)Math.Round((max - min) / 100.0 * (max > 200 ? 0.5 : 1)));
            Turn(value + Math.Sign(e.Delta) * step);
            e.Handled = true;
        }

        protected override void OnMouseEnter(MouseEventArgs e) { over = true; InvalidateVisual(); }
        protected override void OnMouseLeave(MouseEventArgs e) { over = false; InvalidateVisual(); }
    }
}
