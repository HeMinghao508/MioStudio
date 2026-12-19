using MioStudio.Rendering;
using SkiaSharp;

internal static class VideoRasterTests
{
    internal static void Run(bool stress)
    {
        const ulong mib = 1024 * 1024;
        if (GpuShutter.FitsBudget(3840, 2160, 256 * mib, 257 * mib) ||
            GpuShutter.FitsBudget(3840, 2160, 256 * mib, 192 * mib) ||
            !GpuShutter.FitsBudget(3840, 2160, 256 * mib, 128 * mib))
            throw new Exception("GPU reservation exceeded local budget");
        var bands = new VideoRaster();
        var random = new Random(816);
        using var input = new SKBitmap(1457, 839, SKColorType.Bgra8888, SKAlphaType.Opaque);
        random.NextBytes(input.GetPixelSpan());
        var pixels = input.GetPixelSpan();
        for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        using var video = SKImage.FromPixels(input.Info, input.GetPixels(), input.RowBytes);
        const int w = 1321, h = 731;
        using var target = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var serial = new SKBitmap(target.Info);
        using var views = new VideoRaster.Views(target);
        using var canvas = new SKCanvas(serial);
        int checkedFrames = 0;
        for (int n = 0; n < (stress ? 4096 : 37); n++)
        {
            float radius = n < 37 ? n * 5.1f : random.NextSingle() * 180;
            var frame = new SKRect(95.4f, 14 + n % 37 * 3.17f, 1225.7f, 687.91f);
            using var path = SceneGeometry.Contour(frame, radius);
            var crop = new SKRect(.127f, .03f, .921f, .93f);
            float zoom = random.NextSingle() * (n % 3 == 0 ? .08f : 2);
            var pose = n < 37 ? new CameraPose(1f + (n % 7) * .071f, new(-n * .004f, -n * .002f), frame, crop)
                : new CameraPose(1 + zoom, new(-(n % 5 == 0 ? 1 : random.NextSingle()) * zoom,
                    -random.NextSingle() * zoom), frame, crop);
            target.Erase(SKColors.Purple);
            serial.Erase(SKColors.Purple);
            var contour = n % 4 == 0 ? null : path;
            if (!bands.TryDraw(target, video, pose, frame, contour, radius * SceneGeometry.CornerExtent,
                n % 2 == 0 ? views : null)) continue;
            int save = canvas.Save();
            pose.Apply(canvas, w, h);
            if (contour != null) canvas.ClipPath(contour, SKClipOperation.Intersect, true);
            canvas.DrawImage(video, crop.Pixels(video), frame, SceneGeometry.Linear);
            canvas.RestoreToCount(save);
            checkedFrames++;
            int common = target.GetPixelSpan().CommonPrefixLength(serial.GetPixelSpan());
            if (common < target.ByteCount)
                throw new InvalidDataException($"Frame {n} changed at ({common / 4 % w},{common / 4 / w}), {pose}, radius {radius}.");
        }
        GC.KeepAlive(input);
        Console.WriteLine($"PASS parallel vs serial raster, {checkedFrames} frames");
    }
}

