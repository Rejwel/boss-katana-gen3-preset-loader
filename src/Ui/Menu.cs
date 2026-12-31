using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace KatanaLoader
{
    sealed class Choice
    {
        public string Name;
        public bool Chosen;
        public Action Do;
    }

    /// <summary>A list that opens next to whatever was clicked and goes away on the next click.</summary>
    static class Menu
    {
        public static bool Open { get; private set; }

        public static void Show(Grid layer, FrameworkElement by, IEnumerable<Choice> choices)
        {
            var list = choices.ToList();
            int columns = (list.Count + 11) / 12, rows = (list.Count + columns - 1) / columns;
            var table = new StackPanel { Orientation = Orientation.Horizontal };
            for (int c = 0; c < columns; c++)
            {
                var column = new StackPanel { MinWidth = 150 };
                foreach (var choice in list.Skip(c * rows).Take(rows))
                {
                    var button = new Button {
                        Content = choice.Name, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 5, 18, 6),
                        Background = Brushes.Transparent, Tag = choice.Chosen ? "white" : null, FontSize = 17 };
                    var it = choice;
                    button.Click += (s, e) => { Close(layer); it.Do(); };
                    column.Children.Add(button);
                }
                table.Children.Add(column);
            }
            Show(layer, by, table);
        }

        /// <summary>The same sheet with anything on it.</summary>
        public static void Show(Grid layer, FrameworkElement by, UIElement content)
        {
            Close(layer);
            var sheet = new Border {
                Background = Look.Raised, CornerRadius = new CornerRadius(8), Padding = new Thickness(6), Child = content,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 8, Direction = 270, Opacity = 0.55 } };
            sheet.MouseLeftButtonDown += (s, e) => e.Handled = true;

            layer.Background = Brushes.Transparent;
            layer.MouseDown += Dismiss;
            layer.Children.Add(sheet);
            Open = true;

            // below what was clicked, or above it when there is no room
            sheet.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var at = by.TranslatePoint(new Point(0, by.ActualHeight + 6), layer);
            if (at.Y + sheet.DesiredSize.Height > layer.ActualHeight - 12)
                at.Y = Math.Max(12, by.TranslatePoint(new Point(0, -6), layer).Y - sheet.DesiredSize.Height);
            at.X = Math.Max(12, Math.Min(layer.ActualWidth - sheet.DesiredSize.Width - 12, at.X));
            sheet.Margin = new Thickness(at.X, at.Y, 0, 0);

            var slide = new TranslateTransform();
            sheet.RenderTransform = slide;
            Motion.Run(layer, 130, t => { sheet.Opacity = t; slide.Y = -8 * (1 - t); });
        }

        public static void Close(Grid layer)
        {
            Motion.Stop(layer);
            layer.MouseDown -= Dismiss;
            layer.Children.Clear();
            layer.Background = null;
            Open = false;
        }

        static void Dismiss(object sender, MouseButtonEventArgs e)
        {
            Close((Grid)sender);
            e.Handled = true;
        }
    }
}
