using System.Runtime.InteropServices;
using SkiaSharp;

namespace MioStudio.Rendering;

// The shadow fades with the distance to the object. The apparent angular
// interval of the object determines how much of the light it blocks.
internal static class PhysicalShadow
{
    internal static SKPoint Direction(float degrees)
    {
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
        return new(-sin, cos);
    }

    private static float Aperture(float t, float softness) => (.095f + .45f * t * t) * softness;

    // Bound the transparent inset layer, including motion-blur work. On
    // sides facing the entire light only the contact shadow can contribute.
    internal static SKRect Bounds(SKRect frame, SKPoint light, float reach, float contact, float softness)
    {
        float spread = Aperture(1, softness);
        float Pad(float component) => MathF.Ceiling(component < -spread ? contact : reach) + 2;
        return new(frame.Left - Pad(-light.X), frame.Top - Pad(-light.Y),
            frame.Right + Pad(light.X), frame.Bottom + Pad(light.Y));
    }

    // Sine of the angle between the light and one tangent of the corner
    // circle seen from a receiver. The two tangents bound the blocked arc.
    private static float Tangent(float x, float y, float r, float dx, float dy)
    {
        float square = x * x + y * y;
        float tangent = MathF.Sqrt(Math.Max(0, square - r * r));
        return (r * (x * dx + y * dy) + tangent * (x * dy - y * dx)) / Math.Max(square, .0001f);
    }

    internal static void Draw(SKCanvas canvas, SKRect frame, float radius, SKRect bounds,
        SKPoint light, float reach, float contact, float softness, float strength = 1)
    {
        // Resolve the light field once. The visible edge is still clipped
        // with the original continuous contour at the full output resolution.
        float scale = Math.Min(1, 960f / Math.Max(bounds.Width, bounds.Height));
        int w = (int)Math.Ceiling(bounds.Width * scale), h = (int)Math.Ceiling(bounds.Height * scale);
        float sx = bounds.Width / w, sy = bounds.Height / h;
        float r = Math.Min(radius, .5f * Math.Min(frame.Width, frame.Height));
        // Extend the mask underneath the antialiased video edge. The
        // continuous corner differs slightly from its circular tangent.
        float overlap = 2 * Math.Max(sx, sy) + .05f * r;
        float a = frame.Width * .5f - r, b = frame.Height * .5f - r;
        float density = 255 * .60f * Math.Clamp(strength, 0, 1);
        float inverseReach = 1 / reach;
        using var mask = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        var pixels = MemoryMarshal.Cast<byte, uint>(mask.GetPixelSpan());
        pixels.Clear();
        for (int y = 0; y < h; ++y)
        {
            float py = bounds.Top + (y + .5f) * sy - frame.MidY;
            float qy = Math.Abs(py) - b;
            if (qy >= r + reach) continue;
            float dy = py < 0 ? -light.Y : light.Y;
            float ry = Math.Max(qy, 0);
            var row = pixels.Slice(y * w, w);
            for (int x = 0; x < w; ++x)
            {
                float px = bounds.Left + (x + .5f) * sx - frame.MidX;
                float qx = Math.Abs(px) - a;
                if (qx >= r + reach) continue;
                if (qx < r - overlap && qy < r - overlap && (qx <= 0 || qy <= 0)) continue;
                float rx = Math.Max(qx, 0);
                float distance = MathF.Sqrt(rx * rx + ry * ry) - r;
                if (distance >= reach || distance < -overlap) continue;
                float dx = px < 0 ? -light.X : light.X;
                // Fold into the first quadrant. Beyond a straight edge the
                // far corner defines the opposite tangent.
                float t = Math.Max(0, distance) * inverseReach;
                float spread = Aperture(t, softness);
                if ((qx > r && dx < -spread || qy > r && dy < -spread) && distance >= contact) continue;
                float first = Tangent(qy > r || qx <= 0 ? qx + 2 * a : qx, qy, r, dx, dy);
                float last = Tangent(qx > r || qy <= 0 ? qy + 2 * b : qy, qx, r, dy, dx);
                float u = Math.Clamp(.5f + .5f * Math.Min(first, last) / spread, 0, 1);
                float blocked = u * u * (3 - 2 * u);
                float near = Math.Clamp(1 - distance / contact, 0, 1);
                float ambient = near * near * .24f;
                float opacity = (1 - t) * (1 - t) * float.Lerp(ambient, 1, blocked);
                row[x] = (uint)(opacity * density + .5f) << 24;
            }
        }
        mask.SetImmutable();
        using var image = SKImage.FromBitmap(mask);
        canvas.DrawImage(image, bounds, SceneGeometry.Linear);
    }
}
