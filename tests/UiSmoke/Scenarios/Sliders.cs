using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MioStudio.Core;
using MioStudio.UI;

sealed partial class UiScenarios
{
    async Task CheckSlidersAsync()
    {
        var original = Project();
        Tab("SpeechCut");
        await CaptureAsync("Sliders", null, 380);
        var pause = Tree(Value<ContentControl>("inspector")).OfType<Slider>().Single(s => Name(s) == "最短停顿");
        var monitor = Value<Slider>("volumeTrack");
        var timeline = Value<Timeline>("timeline");
        var zoom = Tree(timeline.Parent).OfType<Slider>().Single();
        var settings = (Kit.Prefs.MinimumPause, Kit.Prefs.KeepGap, monitor.Value, timeline.Zoom);

        async Task Exercise(Slider slider, string name, bool cancel)
        {
            var track = (Track)slider.Template.FindName("PART_Track", slider);
            var thumb = track.Thumb;
            var knob = (FrameworkElement)thumb.Template.FindName("Knob", thumb);
            var face = (Border)thumb.Template.FindName("Face", thumb);
            bool Scale(double value) => knob.RenderTransform is ScaleTransform transform &&
                Math.Abs(transform.ScaleX - value) < .01 && Math.Abs(transform.ScaleY - value) < .01;
            async Task WaitForScaleAsync(double target)
            {
                // The dispatcher can render the last animation frame late under load.
                var timeout = Environment.TickCount64 + 1200;
                while (!Scale(target) && Environment.TickCount64 < timeout)
                    await Task.Delay(16);
            }
            bool HitThumb(double dx)
            {
                var point = thumb.TranslatePoint(new Point(thumb.ActualWidth / 2 + dx, thumb.ActualHeight / 2), window);
                return window.InputHitTest(point) is DependencyObject hit && (hit == thumb || thumb.IsAncestorOf(hit));
            }
            Rect Bounds(FrameworkElement item) =>
                item.TransformToAncestor(slider).TransformBounds(new Rect(item.RenderSize));

            CheckThat(slider.IsVisible && slider.IsEnabled && slider.IsMoveToPointEnabled &&
                Math.Abs(thumb.ActualWidth - 38) < 1 && Math.Abs(thumb.ActualHeight - 32) < 1 &&
                Math.Abs(face.ActualWidth - 30) < 1 && Math.Abs(face.ActualHeight - 18) < 1 &&
                face.CornerRadius == new CornerRadius(9) && Scale(1),
                $"{name} has a horizontal capsule with a larger transparent hit area");
            var initial = slider.Value;
            foreach (double value in new[] { slider.Minimum, slider.Maximum })
            {
                slider.Value = value;
                window.UpdateLayout();
                var area = Bounds(thumb);
                CheckThat(Math.Abs(slider.Value - value) < .0001 &&
                    Math.Abs(value == slider.Minimum ? area.Left : area.Right - slider.ActualWidth) < 1 &&
                    area.Top >= -1 && area.Bottom <= slider.ActualHeight + 1 &&
                    HitThumb(2 - area.Width / 2) && HitThumb(0) && HitThumb(area.Width / 2 - 2), $"{name} remains reachable at {value}");
            }
            slider.Value = initial;
            window.UpdateLayout();
            // Capturing synchronously sends a move with the physical button
            // released. Keep this synthetic drag independent of the desktop.
            static void IgnoreDesktopMove(object sender, MouseEventArgs e) => e.Handled = true;
            slider.PreviewMouseMove += IgnoreDesktopMove;
            try
            {
                var input = Mouse.PrimaryDevice;
                slider.RaiseEvent(new MouseButtonEventArgs(input, Environment.TickCount, MouseButton.Left)
                    { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
                CheckThat(slider.IsMouseCaptured, $"{name} captures a track press for continuous dragging");
                foreach (var fraction in new[] { .25, .75, 1.1, -.1 })
                {
                    var x = thumb.ActualWidth / 2 + (slider.ActualWidth - thumb.ActualWidth) * fraction;
                    ((EditorSlider)slider).DragTrackTo(new Point(x, slider.ActualHeight / 2));
                    var expected = slider.Minimum + Math.Clamp(fraction, 0, 1) * (slider.Maximum - slider.Minimum);
                    var tolerance = slider.IsSnapToTickEnabled ? slider.TickFrequency / 2 : 0;
                    CheckThat(Math.Abs(slider.Value - expected) <= tolerance + .0001,
                        $"{name} follows a track drag to {fraction:P0} with snapping and limits");
                }
                slider.RaiseEvent(new MouseButtonEventArgs(input, Environment.TickCount, MouseButton.Left)
                    { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
                CheckThat(!slider.IsMouseCaptured, $"{name} releases track capture on mouse up");
            }
            finally
            {
                slider.PreviewMouseMove -= IgnoreDesktopMove;
                if (slider.IsMouseCaptured) slider.ReleaseMouseCapture();
                slider.Value = initial;
                window.UpdateLayout();
            }
            var footprint = Bounds(thumb);
            var size = slider.RenderSize;
            double delta = initial > (slider.Minimum + slider.Maximum) / 2 ? -8 : 8;
            try
            {
                if (!thumb.CaptureMouse()) throw new Exception($"Could not capture {name}");
                thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
                await WaitForScaleAsync(1.2);
                window.UpdateLayout();
                var expanded = Bounds(knob);
                CheckThat(thumb.IsMouseCaptured, $"{name} retains capture during the press animation");
                CheckThat(Scale(1.2) && footprint == Bounds(thumb) && size == slider.RenderSize &&
                    Math.Abs(expanded.Width - face.ActualWidth * 1.2) < 1 &&
                    Math.Abs(expanded.Height - face.ActualHeight * 1.2) < 1 &&
                    expanded.Left >= footprint.Left - 1 && expanded.Right <= footprint.Right + 1 &&
                    expanded.Top >= footprint.Top - 1 && expanded.Bottom <= footprint.Bottom + 1,
                    $"{name} grows in place without clipping or changing the slider layout");
                if (slider == pause) await CaptureAsync("SlidersDrag", null, 0);
                thumb.RaiseEvent(new DragDeltaEventArgs(delta, 0) { RoutedEvent = Thumb.DragDeltaEvent });
                window.UpdateLayout();
                CheckThat((slider.Value - initial) * delta > 0 && (Bounds(thumb).Left - footprint.Left) * delta > 0,
                    $"{name} follows drag movement while enlarged");
                if (cancel) slider.IsEnabled = false;
                else thumb.ReleaseMouseCapture();
                thumb.RaiseEvent(new DragCompletedEventArgs(delta, 0, cancel) { RoutedEvent = Thumb.DragCompletedEvent });
                await WaitForScaleAsync(1);
                CheckThat(!thumb.IsMouseCaptured && Scale(1) && size == slider.RenderSize,
                    $"{name} returns to normal after {(cancel ? "cancellation" : "release")}");
                slider.IsEnabled = false;
                CheckThat(!thumb.IsEnabled && slider.Opacity < 1 && !thumb.CaptureMouse(), $"{name} cannot start dragging while disabled");
            }
            finally
            {
                if (thumb.IsMouseCaptured) thumb.ReleaseMouseCapture();
                slider.IsEnabled = true;
                slider.Value = initial;
                window.UpdateLayout();
            }
        }

        await Exercise(pause, "Minimum pause", false);
        await Exercise(monitor, "Preview volume", true);
        await Exercise(zoom, "Timeline zoom", false);
        CheckThat(settings == (Kit.Prefs.MinimumPause, Kit.Prefs.KeepGap, monitor.Value, timeline.Zoom) &&
            ReferenceEquals(Project(), original) && !Value<History>("history").CanUndo,
            "All slider settings are restored without editing the project");
    }
}
