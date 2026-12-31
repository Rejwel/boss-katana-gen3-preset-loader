using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace KatanaLoader
{
    /// <summary>A lamp on its own. It can blink while something is going on.</summary>
    sealed class LampView : FrameworkElement
    {
        Color colour = Look.Green;
        double brightness;
        bool blinking;

        public void Show(Color colour, bool on, bool blink = false)
        {
            bool same = this.colour == colour && blinking == blink && (blink || brightness == (on ? 1 : 0));
            if (same) return;
            this.colour = colour;
            blinking = blink;
            if (blink) { Blink(); return; }
            Motion.Stop(this);
            brightness = on ? 1 : 0;
            InvalidateVisual();
        }

        void Blink()
        {
            Motion.Run(this, 900, t => { brightness = 0.25 + 0.75 * Math.Abs(1 - 2 * t); InvalidateVisual(); }, () => { if (blinking) Blink(); });
        }

        protected override Size MeasureOverride(Size available) { return new Size(18, 18); }

        protected override void OnRender(DrawingContext dc)
        {
            Look.Lamp(dc, new Point(6, ActualHeight / 2), colour, brightness);
        }
    }

    /// <summary>A lamp with a name: press it to switch something on or off.</summary>
    sealed class Switch : FrameworkElement
    {
        string label = "";
        double brightness;
        Color colour = Look.Green;
        bool on, over, faint;
        readonly double size;

        public event Action Pressed;

        public Switch(double size)
        {
            this.size = size;
            Cursor = Cursors.Hand;
        }

        public void Show(string label, bool on, Color colour, bool faint = false)
        {
            bool resize = this.label != label;
            if (!resize && this.on == on && this.colour == colour && this.faint == faint) return;
            this.label = label;
            this.colour = colour;
            this.faint = faint;
            if (this.on != on)
            {
                this.on = on;
                double from = brightness;
                Motion.Run(this, on ? 90 : 160, t => { brightness = from + ((on ? 1 : 0) - from) * t; InvalidateVisual(); });
            }
            if (resize) InvalidateMeasure();
            InvalidateVisual();
        }

        protected override Size MeasureOverride(Size available)
        {
            return new Size(28 + Look.Words(label, size, Look.Ivory).Width + 10, size + 14);
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRoundedRectangle(over ? Look.Raised : Brushes.Transparent, null, new Rect(RenderSize), 5, 5);
            Look.Lamp(dc, new Point(14, ActualHeight / 2), colour, brightness);
            Look.Write(dc, label, size, faint && !over ? Look.Dim : Look.Ivory, 26, (ActualHeight - size * 1.2) / 2, 0);
        }

        protected override void OnMouseEnter(MouseEventArgs e) { over = true; InvalidateVisual(); }
        protected override void OnMouseLeave(MouseEventArgs e) { over = false; InvalidateVisual(); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { if (Pressed != null) Pressed(); }
    }
}
