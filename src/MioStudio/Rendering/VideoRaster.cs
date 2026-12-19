using SkiaSharp;

namespace MioStudio.Rendering;

// The video is the only layer drawn across disjoint bands. Every canvas sees
// the original full-sized matrix and sampling rectangle. Moving the origin
// or clipping the source rectangle would change bilinear rounding at a seam.
internal sealed class VideoRaster
{
    private readonly RowWorkers _rows = new();
    private const int MaxBands = 8;

    // These views borrow a single shutter raster. Their owner must dispose
    // them before replacing that bitmap. Never retain a WPF or caller buffer.
    internal sealed class Views(SKBitmap target) : IDisposable
    {
        private readonly SKSurface?[] _surfaces = new SKSurface?[MaxBands];
        internal SKBitmap Target => target;
        internal SKSurface Get(int part) => _surfaces[part] ??=
            SKSurface.Create(target.Info, target.GetPixels(), target.RowBytes);
        public void Dispose()
        {
            foreach (var view in _surfaces) view?.Dispose();
        }
    }

    internal bool TryDraw(SKBitmap target, SKImage video, CameraPose pose, SKRect frame, SKPath? contour,
        float cornerHeight, Views? views = null)
    {
        int width = target.Width, height = target.Height;
        if ((long)width * height < 800_000 || height < 256 || target.IsImmutable ||
            (pose.Scale == 1 && pose.Crop == SKRect.Create(1, 1) &&
             frame == SKRect.Create(video.Width, video.Height))) return false;
        int count = Math.Min(Environment.ProcessorCount / 2, MaxBands);
        ThreadPool.GetAvailableThreads(out int available, out _);
        if (count < 2 || available < count) return false;

        var crop = pose.Crop.Pixels(video);
        // For a partially off-screen contour the rasterizer may switch
        // sampling kernels when a band happens to be wholly inside the path.
        if (contour != null)
        {
            float left = frame.Left * pose.Scale + pose.Offset.X * width;
            float right = width - (frame.Right * pose.Scale + pose.Offset.X * width);
            // Keep at least one fractional vertical edge in every nonempty
            // band. A nearly integral edge can quantize to a hard rectangle,
            // so the corners and the middle would use different samplers.
            static bool SoftEdge(float d) => d >= 2 && Math.Abs(d - MathF.Round(d)) >= .25f;
            if (!SoftEdge(left) && !SoftEdge(right)) return false;
        }
        // Clipping a cubic before Skia computes antialiasing can change edge
        // pixels. Keep the full corners in the outer bands, with a small guard.
        float radius = contour == null ? 0 : cornerHeight;
        int low = (int)Math.Max(0, Math.Ceiling((frame.Top + radius) * pose.Scale + pose.Offset.Y * height + 4));
        int high = (int)Math.Min(height, Math.Floor((frame.Bottom - radius) * pose.Scale + pose.Offset.Y * height - 4));
        if (high - low < height / 4) return false;
        int Cut(int i) => i == 0 ? 0 : i == count ? height : low + (high - low) * i / count;
        using var temporary = views == null ? new Views(target) : null;
        views ??= temporary!;
        if (views.Target != target) throw new InvalidOperationException("Mismatched raster views");
        _rows.Run(count, part =>
        {
            var canvas = views.Get(part).Canvas;
            int save = canvas.Save();
            try
            {
                canvas.ClipRect(new(0, Cut(part), width, Cut(part + 1)));
                pose.Apply(canvas, width, height);
                if (contour != null) canvas.ClipPath(contour, SKClipOperation.Intersect, true);
                canvas.DrawImage(video, crop, frame, SceneGeometry.Linear);
            }
            finally { canvas.RestoreToCount(save); }
        });
        target.NotifyPixelsChanged();
        return true;
    }
}
