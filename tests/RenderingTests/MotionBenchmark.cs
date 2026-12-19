using System.Diagnostics;
using MioStudio.Core;
using MioStudio.Rendering;
using SkiaSharp;

internal static class MotionBenchmark
{
    internal static void Run()
    {
        const int width = 1920, height = 1080;
        var baseProject = new Project
        {
            Source = "synthetic", Width = width, Height = height, Fps = 60, SourceDuration = 5,
            Clips = [new(0, 5)], Scene = new() { Padding = 0, Radius = 0, Shadow = 0, Background = "solid" },
            Cursor = new() { Visible = false }
        };
        var project = baseProject with
        {
            Zooms = [new(0, 4, 3, .5f, .5f, Follow: false, Transition: .58f)]
        };
        var slide = baseProject with
        {
            Zooms = [new(0, 5, 4, 0, .5f)],
            Pointer = new(Enumerable.Range(0, 121).Select(i => new PointerSample(1 + i / 120d, i / 120f, .5f)).ToArray(), [], [])
        };
        using var source = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var ink = new SKPaint { IsAntialias = true, Color = SKColors.White };
        using var font = new SKFont(SKTypeface.Default, 17);
        using (var c = new SKCanvas(source))
        {
            c.Clear(new SKColor(28, 31, 38));
            for (int y = 0; y < height; y += 64)
            for (int x = 0; x < width; x += 168)
            {
                ink.Color = new SKColor(93, 173, 255);
                c.DrawRoundRect(x + 8, y + 10, 26, 26, 6, 6, ink);
                ink.Color = SKColors.White;
                c.DrawText("MioStudio", x + 42, y + 30, SKTextAlign.Left, font, ink);
                c.DrawRect(x + 8, y + 45, 106, 1, ink);
                c.DrawRect(x + 130, y, 1, 51, ink);
            }
        }

        using var renderer = new SceneRenderer();
        string? output = Environment.GetEnvironmentVariable("MIO_MOTION_PROOF");
        if (output != null) Directory.CreateDirectory(output);
        foreach (var (w,h) in new[] { (1280, 720), (1920, 1080) })
        {
            using var buffer = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(buffer);
            foreach (var (name, scene, t) in new[] { ("zoom", project, .16), ("pan", slide, 1.5) })
            foreach (float amount in new[] { 0f, 2f, 5f })
            {
                var model = scene with { Camera = scene.Camera with { Blur = amount } };
                void Draw(int i) => renderer.Draw(canvas, source, buffer, model, t + (i % 14 - 7) / 100d, true);
                for (int i = 0; i < 8; i++) Draw(i);
                if (w == 1280 && output != null)
                {
                    using var data = buffer.Encode(SKEncodedImageFormat.Png, 100);
                    File.WriteAllBytes(Path.Combine(output, $"{name}-{amount}.png"), data.ToArray());
                }
                var times = new double[42];
                long before = GC.GetTotalAllocatedBytes(true);
                for (int i = 0; i < times.Length; i++)
                {
                    long start = Stopwatch.GetTimestamp();
                    Draw(i);
                    times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                }
                long allocated = (GC.GetTotalAllocatedBytes(true) - before) / times.Length;
                Array.Sort(times);
                Console.WriteLine($"{h}p {name} {amount}x median {times[21]:F2}, p95 {times[39]:F2}, mean {times.Average():F2} ms, {allocated} B/frame");
            }
        }
    }
}
