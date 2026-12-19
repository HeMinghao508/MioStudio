using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace MioStudio.UI;

// WPF normally handles a press on the track as a single jump. Keep dragging
// from that same press, using the slider's own tick snapping and range logic.
public sealed class EditorSlider : Slider
{
    Track? track;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        track = GetTemplateChild("PART_Track") as Track;
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        bool fromTrack = IsMoveToPointEnabled && track?.Thumb is { IsMouseOver: false };
        base.OnPreviewMouseLeftButtonDown(e);
        if (fromTrack && e.Handled && IsEnabled && IsVisible)
        {
            Focus();
            CaptureMouse();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsMouseCaptured) return;
        if (e.LeftButton != MouseButtonState.Pressed) { ReleaseMouseCapture(); return; }
        DragTrackTo(e.GetPosition(this));
        e.Handled = true;
    }

    internal void DragTrackTo(Point position)
    {
        if (track?.Thumb is not { } thumb || Maximum <= Minimum) return;
        // Capture can synchronously produce a move before layout catches up
        // with the initial jump. Measure from the value, not the old visual.
        double fraction = (Value - Minimum) / (Maximum - Minimum);
        if (IsDirectionReversed) fraction = 1 - fraction;
        var center = thumb.ActualWidth / 2 + fraction * (track.ActualWidth - thumb.ActualWidth);
        var delta = TranslatePoint(position, track).X - center;
        // Slider only accepts deltas whose original source is its own thumb.
        thumb.RaiseEvent(new DragDeltaEventArgs(delta, 0) { RoutedEvent = Thumb.DragDeltaEvent });
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured) { ReleaseMouseCapture(); e.Handled = true; }
        base.OnMouseLeftButtonUp(e);
    }
}
