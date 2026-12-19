using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

// The handle represents the light, clockwise from twelve.
internal sealed class AngleDial : RangeBase
{
    internal AngleDial()
    {
        Width = Height = 80;
        Minimum = 0;
        Maximum = 360;
        SmallChange = 1;
        LargeChange = 15;
        Cursor = Cursors.Hand;
        Focusable = true;
        FocusVisualStyle = null;
        IsKeyboardFocusedChanged += (_, _) => InvalidateVisual();
        MouseEnter += (_, _) => InvalidateVisual();
        MouseLeave += (_, _) => InvalidateVisual();
        this.Tip(L("拖动光源方向，按住 Shift 每次旋转 15°", "Drag the light. Hold Shift to snap to 15°."));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new RangeBaseAutomationPeer(this);

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var origin = new Point(ActualWidth / 2, ActualHeight / 2);
        double radius = Math.Min(origin.X, origin.Y) - 7;
        if (radius <= 0) return;
        Vector Direction(double degrees)
        {
            double a = degrees * Math.PI / 180;
            return new(Math.Sin(a), -Math.Cos(a));
        }
        // Accept hits just outside the thin ring as well as on the handle.
        dc.DrawEllipse(Brushes.Transparent, null, origin, radius + 7, radius + 7);
        var ring = B(IsKeyboardFocused ? "ActiveEdge" : IsMouseOver ? "Dim" : "Track");
        dc.DrawEllipse(B("Field"), new Pen(ring, 2), origin, radius, radius);
        var tick = new Pen(B("Dim"), 1);
        var major = new Pen(B("Muted"), 1.5);
        for (int i = 0; i < 24; i++)
        {
            var v = Direction(i * 15);
            bool axis = i % 6 == 0;
            dc.DrawLine(axis ? major : tick, origin + v * (radius - (axis ? 8 : 5)), origin + v * (radius - 3));
        }
        var light = origin + Direction(Value) * radius;
        dc.DrawEllipse(Brushes.White, new Pen(B("Accent"), 3), light, 5, 5);
    }

    private void Rotate(Point cursor)
    {
        var delta = cursor - new Point(ActualWidth / 2, ActualHeight / 2);
        if (delta.LengthSquared < 25) return;
        double step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? LargeChange : SmallChange;
        double angle = Math.Atan2(delta.X, -delta.Y) * 180 / Math.PI;
        Value = (Math.Round(angle / step) * step + 360) % 360;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        if (CaptureMouse()) Rotate(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!IsMouseCaptured) return;
        if (e.LeftButton == MouseButtonState.Pressed) Rotate(e.GetPosition(this));
        else ReleaseMouseCapture();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        Rotate(e.GetPosition(this));
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        double step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? LargeChange : SmallChange;
        switch (e.Key)
        {
            case Key.Up or Key.Right: Value = (Value + step) % 360; break;
            case Key.Down or Key.Left: Value = (Value + 360 - step) % 360; break;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = true;
    }
}
