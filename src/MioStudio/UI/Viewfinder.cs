using System.Windows;
using System.Windows.Media;
using MioStudio.Core;
using MioStudio.Rendering;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    static Rect LensBounds(ZoomClip lens, CameraPose view)
    {
        var frame = view.Frame;
        var crop = view.Crop;
        double half = .5 / Math.Clamp(lens.Scale, 1, 10);
        double x = Math.Clamp((lens.X - crop.Left) / crop.Width, half, 1 - half);
        double y = Math.Clamp((lens.Y - crop.Top) / crop.Height, half, 1 - half);
        return new(.5 + (x - .5) * frame.Width - half, .5 + (y - .5) * frame.Height - half, 2 * half, 2 * half);
    }

    static ZoomClip MoveLens(ZoomClip z, CameraPose view, Point center)
    {
        double half = .5 / Math.Clamp(z.Scale, 1, 10);
        var f = view.Frame;
        var c = view.Crop;
        return z with
        {
            X = c.Left + (float)Math.Clamp((center.X - f.Left) / f.Width, half, 1 - half) * c.Width,
            Y = c.Top + (float)Math.Clamp((center.Y - f.Top) / f.Height, half, 1 - half) * c.Height
        };
    }

    // Handles use display pixels so they remain easy to grab at any resolution.
    sealed class Viewfinder : FrameworkElement
    {
        readonly StudioWindow ui;
        public Viewfinder(StudioWindow owner) { ui = owner; IsHitTestVisible = false; ClipToBounds = true; }
        protected override void OnRender(DrawingContext dc)
        {
            if (ui.overlay != this || ui.history == null || ui.clock.IsRunning || ui.screen.Source == null ||
                ui.screen.ActualHeight <= 1 || !ui.screen.IsDescendantOf(Parent as DependencyObject)) return;
            var origin = ui.screen.TranslatePoint(default, this);
            double w = ui.screen.ActualWidth, h = ui.screen.ActualHeight;
            var canvas = new RectangleGeometry(new Rect(origin, new Size(w, h)), 8, 8);
            dc.PushClip(canvas);
            var dash = new Pen(B("#EBFFFFFF"), 1) { DashStyle = new DashStyle([5, 4], 0) };
            var accent = new Pen(B("#589DFF"), 2);
            var handle = new Pen(B("Accent"), 1.5);
            if (ui.shown.Lens >= 0)
            {
                var lens = ui.framing ?? ui.P.Zooms[ui.shown.Lens];
                var box = LensBounds(lens, ui.CurrentView());
                var frame = new Rect(origin.X + w * box.X, origin.Y + h * box.Y, w * box.Width, h * box.Height);
                var hole = new RectangleGeometry(frame, 5, 5);
                dc.DrawGeometry(B("#8A060911"), null, new CombinedGeometry(GeometryCombineMode.Exclude, canvas, hole));
                dc.DrawGeometry(null, new Pen(B("#83000000"), 4), hole);
                dc.DrawGeometry(null, accent, hole);
                var mid = new Point(frame.X + frame.Width / 2, frame.Y + frame.Height / 2);
                dc.DrawEllipse(B("#990F1524"), new Pen(Brushes.White, 1), mid, 6, 6);
                dc.DrawEllipse(Brushes.White, null, mid, 2, 2);
                if (ui.guides) SafeArea(frame, ui.CurrentView());
            }
            else if (ui.tab is Tab.Zoom or Tab.Settings && ui.guides) SafeArea(canvas.Rect, ui.CurrentView());

            void SafeArea(Rect bounds, CameraPose pose)
            {
                double proportion = ui.P.Camera.EffectiveSafeArea;
                double x = bounds.Width * (pose.Frame.Width * proportion);
                double y = bounds.Height * (pose.Frame.Height * proportion);
                var area = new Rect(bounds.X + (bounds.Width - x) / 2, bounds.Y + (bounds.Height - y) / 2, x, y);
                dc.DrawRoundedRectangle(null, new Pen(B("#59000000"), 2), area, 8, 8);
                dc.DrawRoundedRectangle(B("#0D72A8FF"), dash, area, 8, 8);
            }

            var mark = ui.draft ?? (ui.shown.Mark >= 0 ? ui.P.Annotations[ui.shown.Mark] : null);
            if (mark != null)
            {
                var r = AnnotationGeometry.ScreenBounds(ui.StageMark(mark), ui.CurrentView(), ui.screen.RenderSize);
                r.Offset(origin.X, origin.Y);
                void Node(Point p) => dc.DrawEllipse(Brushes.White, handle, p, 3.75, 3.75);
                if (mark.Kind is "line" or "arrow")
                {
                    var (start, end) = AnnotationGeometry.Endpoints(mark, r);
                    Node(start);
                    Node(end);
                }
                else
                {
                    if (mark.Kind == "loupe")
                        dc.DrawEllipse(null, dash, new Point(r.Left + r.Width / 2, r.Top + r.Height / 2), r.Width / 2, r.Height / 2);
                    else if (mark.Kind != "spotlight")
                    {
                        dc.DrawRoundedRectangle(null, new Pen(B("#66000000"), 1.8), r, 4, 4);
                        dc.DrawRoundedRectangle(null, dash, r, 4, 4);
                    }
                    Node(r.TopLeft);
                    Node(r.TopRight);
                    Node(r.BottomLeft);
                    Node(r.BottomRight);
                    if (r.Width >= 32)
                    {
                        Node(new(r.Left + r.Width / 2, r.Top));
                        Node(new(r.Left + r.Width / 2, r.Bottom));
                    }
                    if (r.Height >= 32)
                    {
                        Node(new(r.Left, r.Top + r.Height / 2));
                        Node(new(r.Right, r.Top + r.Height / 2));
                    }
                }
            }
            dc.Pop();
        }
    }
}
