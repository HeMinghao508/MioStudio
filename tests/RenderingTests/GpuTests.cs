using MioStudio.Rendering;
using SkiaSharp;

internal static class GpuTests
{
    // Explicit opt-in: require a real device, and fail if it fell back.
    internal static void Run()
    {
        using var device = GpuShutter.TryReserve() ?? throw new InvalidOperationException();
        device.Initialize();
        using (var second = GpuShutter.TryReserve() ?? throw new InvalidOperationException())
            if (GpuShutter.TryReserve() != null) throw new Exception("Unbounded GPU sessions");
        using (var next = GpuShutter.TryReserve() ?? throw new InvalidOperationException()) { }
        var filter = new ShutterFilter();
        var random = new Random(702);
        foreach (var (w, h) in new[] { (2, 3), (193, 417), (1920, 1080), (3840, 2160), (57, 17) })
        {
            var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var frame = new SKBitmap(info, 4 * w + 16);
            using var actual = new SKBitmap(info, 4 * w + 32);
            using var one = new SKBitmap(info);
            using var two = new SKBitmap(info);
            random.NextBytes(frame.GetPixelSpan());
            var passes = new ExposurePass[13];
            for (int i = 0; i < passes.Length; i++)
            {
                float d = Math.Min(w, h) * .053f / (1 << (i / 2));
                float s = i % 3 == 0 ? 0 : .024f;
                passes[i] = new(SKRect.Create(-d, .42f * d, w * (1 + s), h * (1 + s)),
                    SKRect.Create(d, -.42f * d, w * (1 - s), h * (1 - s)));
            }
            var expected = frame;
            for (int i = 0; i < passes.Length; i++)
            {
                var next = i % 2 == 0 ? one : two;
                filter.Apply(expected, next, passes[i].Past, passes[i].Future);
                expected = next;
                if (i is not (0 or 4 or 12)) continue;
                device.Apply(frame, actual, passes.AsSpan(0, i + 1));
                for (int y = 0; y < h; y++)
                    if (!expected.GetPixelSpan().Slice(y * expected.RowBytes, w * 4).SequenceEqual(
                        actual.GetPixelSpan().Slice(y * actual.RowBytes, w * 4)))
                        throw new InvalidDataException($"GPU mismatch at {w}x{h}, pass {i + 1}, row {y}");
            }
            device.ReleaseTextures();
            Console.WriteLine($"PASS D3D11 {w}x{h} (1, 5, 13 passes, alpha and padded stride)");
        }
    }
}
