using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using SkiaSharp;

namespace MioStudio.Rendering;

// A fast move can span tens of source pixels in one exposure. Integrate the
// affine velocity field once per source pixel, before magnification, so thin
// strokes leave a continuous trail. Keep the glass surface itself in focus.
internal sealed class LoupeExposure : IDisposable
{
    private readonly RowWorkers rows = new();
    private SKBitmap? scratch;

    internal SKShader Integrate(SKBitmap input, LoupePose lens, SKPoint drift, float expansion)
    {
        float power = 1 / lens.Zoom - expansion;
        var center = lens.Center - drift;
        // Refraction always folds inward. Include the bilinear footprint and
        // clamp even a partially off-screen lens to valid source texels.
        float radius = lens.Radius * power + 3;
        int left = Math.Clamp((int)MathF.Floor(center.X - radius), 0, input.Width - 1);
        int top = Math.Clamp((int)MathF.Floor(center.Y - radius), 0, input.Height - 1);
        int width = Math.Clamp((int)MathF.Ceiling(center.X + radius), left + 1, input.Width) - left;
        int height = Math.Clamp((int)MathF.Ceiling(center.Y + radius), top + 1, input.Height) - top;

        // Retain at most one working patch, never larger than the output.
        if (scratch == null || scratch.Width < width || scratch.Height < height ||
            scratch.Width > input.Width || scratch.Height > input.Height)
        {
            int w = Math.Min(input.Width, Math.Max(scratch?.Width ?? 0, (width + 127) & ~127));
            int h = Math.Min(input.Height, Math.Max(scratch?.Height ?? 0, (height + 127) & ~127));
            scratch?.Dispose();
            scratch = new(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque);
        }
        var patch = scratch;
        int count = Math.Clamp(height / 32, 1, Math.Clamp(Environment.ProcessorCount / 2, 1, 12));
        ThreadPool.GetAvailableThreads(out int available, out _);
        if (available < count) count = 1;
        int sw = input.Width, sh = input.Height, stride = input.RowBytes / 4, dest = patch.RowBytes / 4;
        float scale = expansion / power;
        rows.Run(count, part =>
        {
            var src = MemoryMarshal.Cast<byte, uint>(input.GetPixelSpan());
            var dst = MemoryMarshal.Cast<byte, uint>(patch.GetPixelSpan());
            int end = height * (part + 1) / count;
            for (int y = height * part / count; y < end; y++)
            {
                float dy = drift.Y + (top + y + .5f - center.Y) * scale;
                for (int x = 0; x < width; x++)
                {
                    float dx = drift.X + (left + x + .5f - center.X) * scale;
                    dst[y * dest + x] = Expose(src, stride, sw, sh, left + x, top + y, dx, dy);
                }
            }
        });
        patch.NotifyPixelsChanged();
        // The caller draws synchronously before any other lens reuses the patch.
        using var image = SKImage.FromPixels(patch.Info.WithSize(width, height), patch.GetPixels(), patch.RowBytes);
        return image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, SceneGeometry.Linear,
            SKMatrix.CreateTranslation(left, top));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector4 Read(uint p)
    {
        // Expand BGRA together. Every byte is exactly representable in float,
        // and the fourth lane never contributes to the opaque RGB result.
        if (Sse41.IsSupported)
        {
            var bytes = Vector128.CreateScalarUnsafe(p).AsByte();
            return Sse2.ConvertToVector128Single(Sse41.ConvertToVector128Int32(bytes)).AsVector4();
        }
        return new((byte)p, (byte)(p >> 8), (byte)(p >> 16), 0);
    }

    private static uint Expose(ReadOnlySpan<uint> src, int stride, int w, int h, int x, int y, float dx, float dy)
    {
        // At least one sample per source pixel along the dominant axis.
        // Bound work for extreme jumps in imported pointer tracks.
        int count = Math.Clamp((int)MathF.Ceiling(2 * Math.Max(Math.Abs(dx), Math.Abs(dy))) + 1, 13, 192);
        // The whole sweep has |t| < 1. Reserve one more texel to the
        // right and below so all four bilinear reads stay in the raster.
        if (Math.Abs(dx) <= Math.Min(x, w - 2 - x) && Math.Abs(dy) <= Math.Min(y, h - 2 - y))
            return IntegratePixel(src, stride, w, h, x, y, dx, dy, count, clamp: false);
        return IntegratePixel(src, stride, w, h, x, y, dx, dy, count, clamp: true);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint IntegratePixel(ReadOnlySpan<uint> src, int stride, int w, int h, int x, int y,
        float dx, float dy, int count, bool clamp)
    {
        Vector4 sum = default;
        float step = 2f / count;
        for (int i = 0; i < count; i++)
        {
            float t = (i + .5f) * step - 1;
            float sx = x + t * dx, sy = y + t * dy;
            if (clamp)
            {
                sx = Math.Clamp(sx, 0, w - 1);
                sy = Math.Clamp(sy, 0, h - 1);
            }
            int u = (int)sx, v = (int)sy;
            int a = v * stride + u, b = !clamp || v < h - 1 ? a + stride : a;
            int right = !clamp || u < w - 1 ? 1 : 0;
            float fx = sx - u;
            var upper = Vector4.Lerp(Read(src[a]), Read(src[a + right]), fx);
            var lower = Vector4.Lerp(Read(src[b]), Read(src[b + right]), fx);
            var color = Vector4.Lerp(upper, lower, sy - v);
            sum += color * color;
        }
        var c = Vector4.SquareRoot(sum / count) + new Vector4(.5f);
        return 0xff000000u | (uint)c.X | ((uint)c.Y << 8) | ((uint)c.Z << 16);
    }

    public void Dispose() => scratch?.Dispose();
}
