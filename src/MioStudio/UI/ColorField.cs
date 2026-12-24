using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MioStudio.Core;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

internal static class ColorField
{
    public static TextBox Attach(StackPanel panel, Grid row, string initial, string reset,
        string fieldName, string pickerName, Action<string> change, Action? onReset = null)
    {
        string current = FrameBorder.ParseColor(initial) ?? reset, beforeEdit = current;
        var chip = new Surface { Width = 23, Height = 19, Radius = 5, Stroke = B("Line") };
        var field = new TextBox { Text = current, MaxLength = 7, Width = 86, Padding = new(4),
            FontFamily = new FontFamily("Consolas"), FontSize = 13, TextAlignment = TextAlignment.Center,
            CharacterCasing = CharacterCasing.Upper };
        AutomationProperties.SetName(field, fieldName);
        var picker = Stack();
        picker.Visibility = Visibility.Collapsed;
        var button = Btn(chip, () =>
        {
            picker.Visibility = picker.IsVisible ? Visibility.Collapsed : Visibility.Visible;
            if (picker.IsVisible) picker.Dispatcher.InvokeAsync(() => picker.BringIntoView());
        }).Tip(pickerName);
        button.Padding = new(4);
        AutomationProperties.SetName(button, pickerName);
        var input = Row(button, field.Pad(3, 0, 4, 0));
        input.HorizontalAlignment = HorizontalAlignment.Right;
        row.Children.Add(input);
        panel.Children.Add(picker);

        double hue = 0, saturation = 0, value = 0;
        var tint = new Border { CornerRadius = new(7) };
        var plane = new Grid { Height = 112 };
        plane.Children.Add(tint);
        plane.Children.Add(new Border { CornerRadius = new(7),
            Background = new LinearGradientBrush(Colors.White, Colors.Transparent, 0) });
        plane.Children.Add(new Border { CornerRadius = new(7),
            Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) });
        var spectrum = new LinearGradientBrush { EndPoint = new(1, 0) };
        for (int i = 0; i <= 6; i++) spectrum.GradientStops.Add(new(Hsv(i, 1, 1), i / 6d));
        const double hueWidth = 24;
        var strip = new Grid { Height = 14 };
        strip.Children.Add(new Border { Background = spectrum, CornerRadius = new(7) });
        picker.Children.Add(plane.Pad(6, 12, 6, 0));
        picker.Children.Add(strip.Pad(hueWidth / 2, 13, hueWidth / 2, 8));
        var point = new TranslateTransform();
        var slider = new TranslateTransform();
        Track(plane, point, (x, y) => { saturation = x; value = 1 - y; Pick(); });
        Track(strip, slider, (x, _) => { hue = x * 6; Pick(); }, hueWidth);
        void Refresh()
        {
            tint.Background = new SolidColorBrush(Hsv(hue, 1, 1));
            point.X = saturation * plane.ActualWidth;
            point.Y = (1 - value) * plane.ActualHeight;
            slider.X = hue / 6 * strip.ActualWidth;
            slider.Y = strip.ActualHeight / 2;
        }
        bool picking = false;
        void Pick()
        {
            var rgb = Hsv(hue, saturation, value);
            picking = true;
            field.Text = $"#{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}";
            picking = false;
            Refresh();
        }
        void ReadColor()
        {
            var rgb = (Color)ColorConverter.ConvertFromString(current);
            chip.Fill = new SolidColorBrush(rgb);
            if (picking) return;
            double r = rgb.R, g = rgb.G, b = rgb.B;
            double max = Math.Max(r, Math.Max(g, b)), delta = max - Math.Min(r, Math.Min(g, b));
            value = max / 255;
            saturation = max == 0 ? 0 : delta / max;
            if (delta > 0)
                hue = max == r ? ((g - b) / delta + 6) % 6 : max == g ? (b - r) / delta + 2 : (r - g) / delta + 4;
            Refresh();
        }
        plane.SizeChanged += (_, _) => Refresh();
        strip.SizeChanged += (_, _) => Refresh();
        field.GotKeyboardFocus += (_, _) => { beforeEdit = current; field.SelectAll(); };
        field.TextChanged += (_, _) =>
        {
            if (FrameBorder.ParseColor(field.Text) is not { } color || color == current) return;
            current = color;
            ReadColor();
            change(current);
        };
        field.LostKeyboardFocus += (_, _) => field.Text = current;
        field.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            field.Text = e.Key == Key.Escape ? beforeEdit : current;
            button.Focus();
            e.Handled = true;
        };
        var label = row.Children.OfType<TextBlock>().Single();
        label.Tip(L("双击重置颜色", "Double-click to reset color"));
        label.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 2) return;
            if (onReset != null) onReset();
            else field.Text = reset;
        };
        ReadColor();
        return field;
    }

    static void Track(Grid area, TranslateTransform position, Action<double, double> set, double markerWidth = 14)
    {
        area.Cursor = Cursors.Cross;
        // The hue handle extends past the gradient at each end. Keep its
        // transparent centre and both ends available for a fresh drag.
        area.Children.Add(new Border { Width = markerWidth, Height = 14, Margin = new(-markerWidth / 2, -7, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            BorderBrush = Brushes.White, BorderThickness = new(2), CornerRadius = new(7),
            Child = new Border { BorderBrush = Brushes.Black, BorderThickness = new(1), CornerRadius = new(6) },
            Background = Brushes.Transparent, RenderTransform = position });
        void Move(MouseEventArgs e)
        {
            var p = e.GetPosition(area);
            set(Math.Clamp(p.X / area.ActualWidth, 0, 1), Math.Clamp(p.Y / area.ActualHeight, 0, 1));
        }
        area.MouseLeftButtonDown += (_, e) => { area.CaptureMouse(); Move(e); e.Handled = true; };
        area.MouseMove += (_, e) => { if (area.IsMouseCaptured) Move(e); };
        area.MouseLeftButtonUp += (_, _) => area.ReleaseMouseCapture();
    }

    static Color Hsv(double hue, double saturation, double value)
    {
        byte Channel(int offset)
        {
            double t = (hue + offset) % 6;
            return (byte)Math.Round(255 * value * (1 - saturation * Math.Clamp(Math.Min(t, 4 - t), 0, 1)));
        }
        return Color.FromRgb(Channel(5), Channel(3), Channel(1));
    }
}
