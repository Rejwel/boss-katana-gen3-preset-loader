using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace KatanaLoader
{
    /// <summary>The big selector with the six amps printed around it. Click a name or turn the wheel.</summary>
    sealed class AmpTypes : FrameworkElement
    {
        const double Radius = 34, Step = 46;
        static readonly double[] rows = { 88, 48, 12, 12, 48, 88 };     // where each name sits
        static readonly double[] sides = { 58, 62, 40, 40, 62, 58 };

        double angle = Angle(1);
        int type = 1, over = -1;

        public event Action<int> Turned;

        public AmpTypes()
        {
            Cursor = Cursors.Hand;
            Width = 246;
            Height = 122;
        }

        static double Angle(int type) { return (type - 2.5) * Step; }

        public void Show(int to)
        {
            if (to == type) return;
            type = to;
            double from = angle, target = Angle(to);
            Motion.Run(this, 220 + 50 * Math.Abs(target - from) / Step, t => { angle = from + (target - from) * t; InvalidateVisual(); });
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            var at = new Point(ActualWidth / 2, 70);
            for (int i = 0; i < 6; i++)
            {
                bool left = i < 3;
                double a = Angle(i) * Math.PI / 180;
                dc.DrawEllipse(i == type ? Look.Ivory : Look.Dim, null, new Point(at.X + Math.Sin(a) * Radius * 1.27, at.Y - Math.Cos(a) * Radius * 1.27), 1.8, 1.8);
                Look.Write(dc, Layout.Amps[i].ToUpper(), 16, i == type || i == over ? Look.Ivory : Look.Dim,
                    at.X + (left ? -sides[i] : sides[i]), rows[i] - 6, left ? 1 : 0);
            }
            Look.Knob(dc, at, Radius, angle);
        }

        int Find(Point p)
        {
            bool left = p.X < ActualWidth / 2;
            if (Math.Abs(p.X - ActualWidth / 2) < 32 && p.Y > 24) return -1;
            int row = p.Y < 32 ? 2 : p.Y < 70 ? 1 : 0;
            return left ? row : 5 - row;
        }

        void Turn(int to)
        {
            to = Math.Max(0, Math.Min(5, to));
            if (to != type && Turned != null) Turned(to);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int now = Find(e.GetPosition(this));
            if (now != over) { over = now; InvalidateVisual(); }
        }

        protected override void OnMouseLeave(MouseEventArgs e) { over = -1; InvalidateVisual(); }
        protected override void OnMouseWheel(MouseWheelEventArgs e) { Turn(type + Math.Sign(e.Delta)); e.Handled = true; }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            int to = Find(e.GetPosition(this));
            Turn(to >= 0 ? to : (type + 1) % 6);
        }
    }
}
