using MioStudio.Rendering;
using SkiaSharp;

internal static class ShutterTests
{
    internal static void Run()
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        using var shutter = new CameraShutter();
        const int width = 513, center = width / 2;
        using var frame = new SKBitmap(width, 24, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var white = new SKPaint { Color = SKColors.White };
        int[] Line(float radius, int x, int thickness)
        {
            var box = SKRect.Create(0, 0, 8, 8);
            var a = SKRect.Create(-radius, 0, 8, 8);
            var b = SKRect.Create(radius, 0, 8, 8);
            var canvas = shutter.BeginInset(a, b, box, 2 * radius, frame);
            canvas.Clear(SKColors.Transparent);
            canvas.DrawRect(x, 0, thickness, frame.Height, white);
            shutter.Resolve(frame);
            return Enumerable.Range(0, width).Select(i => (int)frame.GetPixel(i, 3).Alpha).ToArray();
        }

        foreach (float distance in new[] { .5f, 3.5f, 12, 27, 48, 64, 86, 105 })
        {
            var line = Line(distance, center - 2, 5);
            int total = line.Sum(), peak = line.Max();
            int reverse = 0;
            for (int x = 1; x < center; x++)
            {
                Check(Math.Abs(line[center - x] - line[center + x]) <= 1, "Asymmetric exposure");
                reverse += Math.Max(0, line[center + x] - line[center + x - 1]);
            }
            Console.WriteLine($"radius {distance}: integrated alpha {total}, peak {peak}, ripple {reverse}");
            Check(Math.Abs(total - 5 * 255) < 5 * 255 * .02, "Exposure changed the energy of a thin stroke");
            Check(reverse <= Math.Max(4, peak / 12), "Repeated copies in the exposure");
        }
        foreach (float boundary in new[] { 2, 4, 8, 16, 32, 64 })
        {
            var a = Line(boundary - .001f, center - 2, 5);
            var b = Line(boundary + .001f, center - 2, 5);
            Check(a.Zip(b, (x, y) => Math.Abs(x - y)).Max() <= 2, "Abrupt change at a subdivision boundary");
        }
        Check(Line(64, 0, 1).Sum() < 400, "Edge pixel was stretched across the exposure");

        var filter = new ShutterFilter();
        foreach (var (w, h) in new[] { (2, 2), (3, 5), (4, 3), (17, 49), (259, 153), (751, 424) })
        {
            using var source = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque);
            using var target = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque);
            var a = SKRect.Create(1.1f, -1.3f, w * .971f, h * .971f);
            var b = SKRect.Create(-.7f, 1.7f, w * 1.03f, h * 1.03f);
            source.Erase(new SKColor(28, 31, 173, 255));
            filter.Apply(source, target, a, b);
            Check(source.GetPixelSpan().SequenceEqual(target.GetPixelSpan()), "Flat color changed");
            // Compare four-pixel blocks and the scalar tail with a floating-point reference.
            var pixels = source.GetPixelSpan();
            for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)((i * 73) ^ (i >> 2));
            filter.Apply(source, target, a, b);
            for (int y = 0; y < h; y += 5)
            for (int x = 0; x < w; x++)
            for (int ch = 0; ch < 4; ch++)
            {
                double Tap(SKRect r)
                {
                    static double Reflect(double p, int n) => Math.Clamp(Math.Min(Math.Abs(p), 2 * (n - 1) - Math.Abs(p)), 0, n - 1);
                    double u = Reflect((x + .5 - r.Left) * w / r.Width - .5, w);
                    double v = Reflect((y + .5 - r.Top) * h / r.Height - .5, h);
                    int i = Math.Min((int)u, w - 2), j = Math.Min((int)v, h - 2);
                    double Row(int row)
                    {
                        var bytes = source.GetPixelSpan();
                        int at = row * source.RowBytes + i * 4 + ch;
                        return double.Lerp(bytes[at], bytes[at + 4], u - i);
                    }
                    return double.Lerp(Row(j), Row(j + 1), v - j);
                }
                double expected = (Tap(a) + Tap(b)) * .5;
                Check(Math.Abs(expected - target.GetPixelSpan()[y * target.RowBytes + x * 4 + ch]) < 2.6, "Bilinear tap mismatch");
            }
        }
        Console.WriteLine("PASS shutter color, symmetry, edge, smooth transitions, subpixel and odd-size sampling");
    }
}
