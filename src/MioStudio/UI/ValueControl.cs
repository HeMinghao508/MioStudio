using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

// Drag the readout for coarse adjustment, hold Shift for precision or click to type.
internal static class ValueControl
{
    internal static StackPanel Create(string label, double min, double max, double initial, Action<double> set,
        Func<double, string>? format, double step, double? defaultValue, out Slider slider)
    {
        slider = new EditorSlider { Minimum = min, Maximum = max, Value = initial, TickFrequency = step > 0 ? step : 1, IsSnapToTickEnabled = step > 0 };
        var (caption, box) = Bind(slider, label, set, format, step, defaultValue);
        return Stack(Pair(caption, box), slider).Pad(0, 6, 0, 1);
    }

    internal static StackPanel LightAngle(double value, Action<double> set, double reset)
    {
        var dial = new AngleDial { Value = value };
        var (caption, box) = Bind(dial, L("光源角度", "Light angle"), set, n => $"{n:0}°", 1, reset);
        caption.HorizontalAlignment = box.HorizontalAlignment = HorizontalAlignment.Center;
        var face = new Grid();
        face.Children.Add(dial);
        face.Children.Add(box);
        var panel = Stack(caption, face.Pad(0, 5, 0, 0));
        panel.VerticalAlignment = VerticalAlignment.Center;
        return panel;
    }

    static (TextBlock Caption, Grid Box) Bind(RangeBase control, string label, Action<double> set,
        Func<double, string>? format, double step, double? defaultValue)
    {
        double min = control.Minimum, max = control.Maximum;
        string F(double n) => format?.Invoke(n) ?? $"{n:0.##}";
        System.Windows.Automation.AutomationProperties.SetName(control, label);
        var readout = Txt(F(control.Value), 12, "Muted");
        var field = new TextBox { Visibility = Visibility.Collapsed, Width = control is AngleDial ? 50 : 76, Padding = new(6, 1, 6, 1), TextAlignment = TextAlignment.Right };
        var box = new Grid { Background = Brushes.Transparent, Cursor = Cursors.SizeWE, MinWidth = 44, Height = 21 };
        readout.HorizontalAlignment = control is AngleDial ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        box.Children.Add(readout);
        box.Children.Add(field);
        var caption = Txt(label, 12, "Muted");
        if (defaultValue.HasValue)
        {
            caption.Tip(L("双击重置", "Double-click to reset"));
            caption.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) control.Value = defaultValue.Value; };
        }
        control.ValueChanged += (_, _) => { readout.Text = F(control.Value); set(control.Value); };
        void Assign(double n)
        {
            if (!double.IsFinite(n)) return;
            control.Value = Math.Clamp(step > 0 ? min + Math.Round((n - min) / step) * step : n, min, control.Maximum);
        }
        double startX = 0, startValue = 0;
        bool moved = false;
        double Factor() => F(1).Contains('%') && max <= 4 ? 100 : 1;
        void Finish(bool apply)
        {
            if (field.Visibility != Visibility.Visible) return;
            field.Visibility = Visibility.Collapsed;
            readout.Visibility = Visibility.Visible;
            if (apply && double.TryParse(field.Text.Trim().TrimEnd('%', '×', '°'), NumberStyles.Float, CultureInfo.CurrentCulture, out double n))
                Assign(n / Factor());
        }
        box.MouseLeftButtonDown += (_, e) =>
        {
            if (field.IsVisible) return;
            startX = e.GetPosition(control).X; startValue = control.Value; moved = false; box.CaptureMouse(); e.Handled = true;
        };
        box.MouseMove += (_, e) =>
        {
            if (!box.IsMouseCaptured) return;
            double x = e.GetPosition(control).X - startX;
            if (!moved && Math.Abs(x) < 2) return;
            moved = true;
            double sensitivity = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? .1 : 1;
            Assign(startValue + x * (control.Maximum - min) / Math.Max(150, control.ActualWidth) * sensitivity);
        };
        box.MouseLeftButtonUp += (_, e) =>
        {
            if (!box.IsMouseCaptured) return;
            box.ReleaseMouseCapture(); e.Handled = true;
            if (moved) return;
            readout.Visibility = Visibility.Collapsed;
            field.Text = (control.Value * Factor()).ToString("0.###", CultureInfo.CurrentCulture);
            field.Visibility = Visibility.Visible; field.Focus(); field.SelectAll();
        };
        field.LostKeyboardFocus += (_, _) => Finish(true);
        field.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            Finish(e.Key == Key.Enter); control.Focus(); e.Handled = true;
        };
        return (caption, box);
    }
}
