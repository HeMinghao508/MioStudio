using System.Windows;
using MioStudio.UI;

internal static class CropGeometryTests
{
    internal static void Run()
    {
        static bool Near(double a, double b) => Math.Abs(a - b) < 1e-7;
        static Point Center(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
        static bool Inside(Rect r, Size s) => r.Width > 0 && r.Height > 0 &&
            r.Left >= 0 && r.Top >= 0 && r.Right <= s.Width + 1e-7 && r.Bottom <= s.Height + 1e-7;
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
            Console.WriteLine("PASS " + message);
        }

        var source = new Size(1920, 1080);
        var crop = new Rect(620, 280, 640, 360);
        var square = CropGeometry.Fit(crop, source, 1);
        Check(square == new Rect(700, 220, 480, 480) && CropGeometry.Fit(square, source, 0) == square,
            "Aspect change keeps the crop center and area, unlocking preserves the result");
        var portrait = CropGeometry.Fit(new Rect(source), source, 9d / 16);
        Check(Inside(portrait, source) && Near(portrait.Height, source.Height) &&
            Near(portrait.Width / portrait.Height, 9d / 16), "Portrait crop fits a landscape source");
        var repeated = portrait;
        for (int i = 0; i < 30; i++)
            foreach (var ratio in new[] { 1d, 4d / 3, 16d / 9, 9d / 16 })
                repeated = CropGeometry.Fit(repeated, source, ratio);
        Check((Center(repeated) - Center(portrait)).Length < 1e-7 && Near(repeated.Width, portrait.Width) &&
            Near(repeated.Height, portrait.Height), "Repeated aspect changes do not shrink or move the crop");
        var edge = CropGeometry.Fit(new Rect(0, 0, 640, 360), source, 1);
        Check(edge == new Rect(80, 0, 480, 480), "Edge fit only shifts the center on the constrained axis");
        Check(CropGeometry.Drag(crop, BoxHandle.Move, new(5000, -5000), source, 16d / 9) == new Rect(1280, 0, 640, 360) &&
            CropGeometry.Drag(crop, BoxHandle.None, new(80, 40), source, 0) == crop,
            "Moving clamps the crop as a unit and an empty hit does nothing");
        var reopened = new Rect(0, 0, 1920.00001, 1080);
        Check(CropGeometry.Drag(reopened, BoxHandle.Move, new(40, 0), source, 0) == new Rect(source),
            "Rounding in reopened crop dimensions cannot move a full-width frame off the source");
        Check(CropGeometry.Drag(crop, BoxHandle.TopLeft, new(50, -20), source, 0) == new Rect(670, 260, 590, 380) &&
            CropGeometry.Drag(crop, BoxHandle.Right, new(50, -20), source, 0) == new Rect(620, 280, 690, 360),
            "Free corner and edge drags change only the requested sides");

        // Table entries are independent of the handle enum's numeric order.
        (BoxHandle Handle, Vector Outward, Func<Rect, Point> Fixed)[] cases =
        [
            (BoxHandle.TopLeft, new(-32, -18), r => r.BottomRight),
            (BoxHandle.Top, new(90, -18), r => new(Center(r).X, r.Bottom)),
            (BoxHandle.TopRight, new(32, -18), r => r.BottomLeft),
            (BoxHandle.Right, new(32, 90), r => new(r.Left, Center(r).Y)),
            (BoxHandle.BottomRight, new(32, 18), r => r.TopLeft),
            (BoxHandle.Bottom, new(90, 18), r => new(Center(r).X, r.Top)),
            (BoxHandle.BottomLeft, new(-32, 18), r => r.TopRight),
            (BoxHandle.Left, new(-32, 90), r => new(r.Right, Center(r).Y))
        ];
        foreach (var (handle, outward, fixedPoint) in cases)
        {
            var grown = CropGeometry.Drag(crop, handle, outward, source, 16d / 9);
            bool valid = Near(grown.Width, 672) && Near(grown.Height, 378);
            foreach (double factor in new[] { 1d, -1000d, 1000d })
            {
                var rect = CropGeometry.Drag(crop, handle, outward * factor, source, 16d / 9);
                valid &= Inside(rect, source) && Near(rect.Width / rect.Height, 16d / 9) &&
                    rect.Width >= 38.4 - 1e-7 && rect.Height >= 21.6 - 1e-7 &&
                    (fixedPoint(crop) - fixedPoint(rect)).Length < 1e-7;
            }
            Check(valid, $"Locked {handle} drag keeps the opposite anchor and respects both limits");
        }
        var tiny = new Size(4, 3);
        var tinySquare = CropGeometry.Fit(new Rect(tiny), tiny, 1);
        var small = CropGeometry.Drag(tinySquare, BoxHandle.Bottom, new(0, -99), tiny, 1);
        Check(Inside(small, tiny) && Near(small.Width, small.Height) &&
            CropGeometry.Drag(new Rect(tiny), BoxHandle.TopRight, new(-99, 99), tiny, 0) == new Rect(tiny),
            "Minimum crop is feasible even for a source smaller than eight pixels");
    }
}
