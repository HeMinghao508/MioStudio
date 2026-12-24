using System.Windows;
using MioStudio.Core;
using MioStudio.Rendering;

namespace MioStudio.UI;

internal static class AnnotationGeometry
{
    internal static Rect ScreenBounds(Annotation mark, CameraPose pose, Size view)
    {
        var corner = pose.ToScreen(new(mark.X - mark.Width / 2, mark.Y - mark.Height / 2));
        return new(corner.X * view.Width, corner.Y * view.Height,
            mark.Width * view.Width * pose.Scale, mark.Height * view.Height * pose.Scale);
    }

    internal static (Point Start, Point End) Endpoints(Annotation mark, Rect box) =>
        (new(mark.ReverseX ? box.Right : box.Left, mark.ReverseY ? box.Top : box.Bottom),
         new(mark.ReverseX ? box.Left : box.Right, mark.ReverseY ? box.Bottom : box.Top));

    internal static BoxHandle Hit(Annotation mark, Rect box, Point point, bool selected)
    {
        if (mark.Kind is "line" or "arrow")
        {
            var (start, end) = Endpoints(mark, box);
            var line = end - start;
            double length = line.Length;
            if (length < 1e-8) return (point - start).Length <= 9 ? BoxHandle.End : BoxHandle.None;
            double t = Vector.Multiply(point - start, line) / line.LengthSquared;
            // Even very short lines have a draggable middle.
            double grip = Math.Min(.25, 9 / length);
            if (t <= grip && (point - start).Length <= 9) return BoxHandle.Start;
            if (t >= 1 - grip && (point - end).Length <= 9) return BoxHandle.End;
            var nearest = start + line * Math.Clamp(t, 0, 1);
            return (point - nearest).Length <= Math.Max(8, mark.Size) ? BoxHandle.Move : BoxHandle.None;
        }

        var hit = BoxGeometry.Hit(box, point);
        if (mark.Kind is not ("spotlight" or "loupe") || hit == BoxHandle.None) return hit;
        if (selected && hit != BoxHandle.Move) return hit;
        if (mark.Kind == "loupe" || mark.Light.Shape != "rect")
        {
            double u = (point.X - box.Left - box.Width / 2) / (box.Width / 2 + 6);
            double v = (point.Y - box.Top - box.Height / 2) / (box.Height / 2 + 6);
            if (u * u + v * v > 1) return BoxHandle.None;
        }
        return BoxHandle.Move;
    }

    internal static Annotation Resize(Annotation mark, BoxHandle handle, Vector delta, double aspect, bool constrain)
    {
        var box = new Rect(mark.X - mark.Width * .5, mark.Y - mark.Height * .5, mark.Width, mark.Height);
        if (handle is BoxHandle.Start or BoxHandle.End)
        {
            var (start, end) = Endpoints(mark, box);
            var fixedPoint = handle == BoxHandle.Start ? end : start;
            var moved = (handle == BoxHandle.Start ? start : end) + delta;
            static double Limit(double value, double anchor)
            {
                // The midpoint must stay in the canvas and the span cannot exceed one axis.
                double margin = Math.Clamp(Math.Max(-anchor, anchor - 1), 0, .5);
                return Math.Clamp(value, margin, 1 - margin);
            }
            moved.X = Limit(moved.X, fixedPoint.X);
            moved.Y = Limit(moved.Y, fixedPoint.Y);
            return handle == BoxHandle.Start ? FromPoints(mark, moved, end) : FromPoints(mark, start, moved);
        }

        // Project onto the diagonal in canvas units rather than treating a
        // normalized horizontal and vertical distance as equally long.
        bool circle = mark.Kind == "loupe" || mark.Kind == "spotlight" && mark.Light.Shape == "circle";
        var rect = new Rect(box.Left * aspect, box.Top, box.Width * aspect, box.Height);
        double ratio = circle ? 1 : constrain ? rect.Width / rect.Height : 0;
        var size = new Size(aspect, 1);
        var minimum = new Size(Math.Min(rect.Width, .001 * aspect), Math.Min(rect.Height, .001));
        var result = BoxGeometry.Resize(rect, handle, new(delta.X * aspect, delta.Y), size, ratio, minimum);
        if (result.Width <= 0 || result.Height <= 0) return mark;
        return mark with
        {
            X = (float)((result.X + result.Width / 2) / aspect),
            Y = (float)(result.Y + result.Height / 2),
            Width = (float)(result.Width / aspect), Height = (float)result.Height
        };
    }

    internal static Annotation FromPoints(Annotation mark, Point from, Point to, float minimum = .000001f) =>
        mark with
        {
            X = (float)((from.X + to.X) / 2), Y = (float)((from.Y + to.Y) / 2),
            Width = Math.Max(minimum, (float)Math.Abs(to.X - from.X)),
            Height = Math.Max(minimum, (float)Math.Abs(to.Y - from.Y)),
            ReverseX = to.X < from.X, ReverseY = to.Y > from.Y
        };
}
