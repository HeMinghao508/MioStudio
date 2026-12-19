using System.Windows;
using MioStudio.Core;
using MioStudio.UI;

internal static class AnnotationGeometryTests
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static Rect Bounds(Annotation a) =>
        new(a.X - a.Width / 2d, a.Y - a.Height / 2d, a.Width, a.Height);

    static Point At(Rect r, int x, int y) =>
        new(r.Left + r.Width * (1 + x) / 2, r.Top + r.Height * (1 + y) / 2);

    internal static void Run()
    {
        var initial = new Annotation(0, 1, "rect", Width: .32f, Height: .24f);
        var original = Bounds(initial);
        var screen = new Rect(126, 84, 300, 124);
        (BoxHandle Id, int X, int Y)[] grips =
        [
            (BoxHandle.TopLeft, -1, -1), (BoxHandle.Top, 0, -1), (BoxHandle.TopRight, 1, -1),
            (BoxHandle.Right, 1, 0), (BoxHandle.BottomRight, 1, 1), (BoxHandle.Bottom, 0, 1),
            (BoxHandle.BottomLeft, -1, 1), (BoxHandle.Left, -1, 0)
        ];
        foreach (string kind in new[] { "rect", "ellipse", "dashed", "text", "blur", "spotlight" })
        foreach (var (id, x, y) in grips)
        {
            var mark = initial with { Kind = kind };
            Check(AnnotationGeometry.Hit(mark, screen, At(screen, x, y), true) == id, $"Hit {kind} {id}");
            var anchor = At(original, -x, -y);
            foreach (double aspect in new[] { 16d / 9, 1, 9d / 16 })
            foreach (bool locked in new[] { false, true })
            foreach (double motion in new[] { .07, -.03, 4, -4 })
            {
                var delta = new Vector(x == 0 ? .16 : x * motion, y == 0 ? .13 : y * motion);
                var result = Bounds(AnnotationGeometry.Resize(mark, id, delta, aspect, locked));
                Check((At(result, -x, -y) - anchor).Length < 1e-6, $"{kind} {id} anchor drift");
                Check(result.Left > -1e-6 && result.Top > -1e-6 && result.Bottom < 1.000001 && result.Right < 1.000001 &&
                    result.Width > 0 && result.Height > 0, $"{kind} {id} crossed a boundary");
                if (locked)
                    Check(Math.Abs(result.Width / result.Height - original.Width / original.Height) < 1e-6,
                        $"Shift changed ratio on {kind} {id}");
                else if (Math.Abs(motion) < 1)
                {
                    var travel = At(result, x, y) - At(original, x, y);
                    Check((travel - new Vector(x * motion, y * motion)).Length < 1e-6, $"{kind} {id} free drag");
                }
            }
        }
        var clipped = initial with { X = .07f };
        var reduced = AnnotationGeometry.Resize(clipped, BoxHandle.Right, new(-.31, 0), 1, false);
        Check(reduced.X >= 0 && Math.Abs(Bounds(clipped).Left - Bounds(reduced).Left) < 1e-6, "Offscreen anchor");
        var circle = initial with { Kind = "spotlight", Spot = new(), Height = initial.Width * 1.5f };
        var light = AnnotationGeometry.Resize(circle, BoxHandle.TopRight, new(.11, -.04), 1.5, false);
        Check(Math.Abs(light.Width * 1.5 - light.Height) < 1e-6 &&
            (Bounds(light).BottomLeft - Bounds(circle).BottomLeft).Length < 1e-6, "Round spotlight corner");
        Console.WriteLine("PASS Eight opposite anchors, side constraints, Shift, offscreen edges and circular spotlight");

        foreach (string kind in new[] { "line", "arrow" })
        foreach (bool rx in new[] { true, false })
        foreach (bool ry in new[] { true, false })
        foreach (var handle in new[] { BoxHandle.Start, BoxHandle.End })
        {
            var line = initial with { Kind = kind, ReverseX = rx, ReverseY = ry };
            var (a, b) = AnnotationGeometry.Endpoints(line, screen);
            bool head = handle == BoxHandle.End;
            Check(AnnotationGeometry.Hit(line, screen, head ? b : a, true) == handle, "Wrong endpoint");
            var (from, to) = AnnotationGeometry.Endpoints(line, original);
            var fixedPoint = head ? from : to;
            var delta = fixedPoint - (head ? to : from) + new Vector(.11, -.09);
            var moved = AnnotationGeometry.Resize(line, handle, delta, 1.7, false);
            var (tail, tip) = AnnotationGeometry.Endpoints(moved, Bounds(moved));
            Check(((head ? tail : tip) - fixedPoint).Length < 1e-6 &&
                ((head ? tip : tail) - fixedPoint - new Vector(.11, -.09)).Length < 1e-6, "Line endpoint drift");
        }
        Console.WriteLine("PASS Arrow and line endpoints, all directions and reversals");
    }
}
