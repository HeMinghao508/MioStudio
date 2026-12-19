using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using MioStudio.Core;
using SkiaSharp;

namespace MioStudio.Rendering;

internal sealed class CursorPainter : IDisposable
{
    internal EditedPointer Motion { get; } = new();
    readonly CursorAtlas atlas = new();
    readonly CursorShapes shapes = new();
    readonly SKPaint ink = new() { IsAntialias = true };
    readonly SKPaint mix = new() { IsAntialias = true, BlendMode = SKBlendMode.Plus };
    static readonly SKSamplingOptions Sampling = new(SKFilterMode.Linear);
    SKBitmap? scratch;
    SKCanvas? raster;
    const int MaxRaster = 1024;
    readonly Vector128<float>[] entering = new Vector128<float>[MaxRaster];
    readonly Vector128<float>[] leaving = new Vector128<float>[MaxRaster];

    public void Draw(SKCanvas canvas, SKRect frame, SKRect viewport, Project project, double t, VideoClip clip, double? editTime = null, SKMatrix? cameraSweep = null)
    {
        var style = project.Cursor;
        var track = project.Pointer;
        if (!style.Visible || track.Samples.Length == 0) return;
        // The frame already accounts for aspect fit and padding. The camera
        // transform will scale all icons and their hotspots together afterwards.
        double time = editTime ?? (t - clip.In) / clip.Speed;
        float unit = frame.Width / 1920f;
        float size = unit * Math.Clamp(style.Size, .5f, 10);
        if (style.Effect != "none")
        {
            for (int i = PointerMotion.ClickIndex(track, t); i >= 0; i--)
            {
                var hit = track.Clicks[i];
                double age = (t - hit.Time) / clip.Speed;
                if (age >= .6 || hit.Time < clip.In) break;
                var origin = Motion.Position(project, time - age);
                if (viewport.Contains(origin))
                    Feedback(canvas, frame.Map(viewport, origin), (float)(age / .6), size, style.Effect);
            }
        }

        if (shapes.At(track, style, clip, t) is not { } icon) return;
        var point = Motion.Position(project, time);
        if (!viewport.Contains(point)) return;
        // Scale the recorded image and its shadow around the saved hotspot.
        // This includes primary roles explicitly switched to recorded pixels.
        if (icon.Asset != null && icon.Origin != CursorOrigin.Library) size *= 1.4f;
        var sprite = atlas.Get(icon, style.Sharpness, style.Shadow);
        var center = frame.Map(viewport, point);
        float dx = frame.Width / viewport.Width, dy = frame.Height / viewport.Height;
        float roll = style.Sway <= 0 ? 0 : PointerMotion.Tilt(
            Motion.Velocity(project, time, .062 + .087 * style.Smooth, trailing: true), style.Sway, dx / unit, dy / unit);

        // Expose scale around the actual frame, with equal travel on each
        // side. At rest or on a reversal there is no one-sided trailing image.
        float shutter = .080f * Math.Clamp(style.Blur, 0, 2);
        float Scale(double at) => size * PointerMotion.ScaleAt(track, at, style.Press, clip, style.PressDurationMs);
        float middle = Scale(t), startScale = middle, endScale = middle;
        SKPoint incoming = default, outgoing = default;
        if (shutter > 0)
        {
            if (style.Press > 0 && middle < size)
            {
                double radius = Math.Min(.032, shutter * .5) * clip.Speed;
                float left = middle - Scale(Math.Max(clip.In, t - radius));
                float right = Scale(Math.Min(Math.BitDecrement(clip.Out), t + radius)) - middle;
                if (left * right > 0)
                {
                    float span = MathF.CopySign(Math.Min(Math.Abs(left), Math.Abs(right)), left);
                    startScale -= span;
                    endScale += span;
                }
            }
            // Opposite velocities can cancel over a full shutter. Retain
            // the two halves so a reversal never flashes a sharp sprite.
            double half = Math.Max(.012, shutter) * .5;
            var a = Motion.Velocity(project, time, half, trailing: true);
            var b = Motion.Velocity(project, time + half, half, trailing: true);
            if (a != b && (a == default || b == default))
                a = b = Motion.Velocity(project, time, half * 2);
            incoming = new(dx * a.X * shutter * .5f, dy * a.Y * shutter * .5f);
            outgoing = new(dx * b.X * shutter * .5f, dy * b.Y * shutter * .5f);
        }

        if (cameraSweep.HasValue)
        {
            var sweep = cameraSweep.Value.MapPoint(center);
            var half = new SKPoint(sweep.X * .5f, sweep.Y * .5f);
            incoming += half;
            outgoing += half;
        }
        var displacement = incoming + outgoing;
        int save = canvas.Save();
        try
        {
            canvas.Translate(center.X, center.Y);
            float zoom = Math.Abs(canvas.TotalMatrix.ScaleX);
            float opposition = -(incoming.X * outgoing.X + incoming.Y * outgoing.Y);
            float bend = 0;
            if (opposition > 0)
            {
                // Fade in as the return stroke grows. Angle alone would
                // move the entire trail as soon as a single pixel reverses.
                float longer = Math.Max(incoming.Length, outgoing.Length);
                bend = PointerMotion.Ease((opposition / longer - .75f / zoom) / longer);
            }
            if (bend > 0)
                Turn(canvas, sprite, endScale, startScale, roll, incoming, outgoing, zoom, bend);
            else if (displacement.Length * zoom > .75f)
                Expose(canvas, sprite, endScale, startScale, roll, displacement, zoom);
            else
            {
                canvas.RotateDegrees(roll);
                Paint(canvas, sprite, endScale, startScale, zoom);
            }
        }
        finally { canvas.RestoreToCount(save); }
    }

    // Blend the two swept spans in premultiplied color. Gradually bend
    // away from the straight shutter, sharing coverage by distance so a
    // very short segment cannot become an opaque duplicate at the hotspot.
    void Turn(SKCanvas target, CursorSprite sprite, float size, float past, float roll, SKPoint a, SKPoint b, float zoom, float bend)
    {
        var travel = a + b;
        a = new(float.Lerp(travel.X * .5f, a.X, bend), float.Lerp(travel.Y * .5f, a.Y, bend));
        b = travel - a;
        float length = a.Length + b.Length;
        if (travel.Length * zoom < .5f && past == size)
        {
            target.Translate(-a.X * .5f, -a.Y * .5f);
            Expose(target, sprite, size, past, roll, a, zoom);
            return;
        }
        var r = SKMatrix.CreateRotationDegrees(roll).MapRect(sprite.Rect);
        float scale = Math.Max(size, past);
        target.ClipRect(new(Math.Min(0, Math.Min(-a.X, b.X)) + r.Left * scale - 2,
            Math.Min(0, Math.Min(-a.Y, b.Y)) + r.Top * scale - 2,
            Math.Max(0, Math.Max(-a.X, b.X)) + r.Right * scale + 2,
            Math.Max(0, Math.Max(-a.Y, b.Y)) + r.Bottom * scale + 2));
        target.SaveLayer();
        float mid = (size + past) * .5f;
        int save = target.Save();
        target.Translate(-a.X * .5f, -a.Y * .5f);
        Expose(target, sprite, mid, past, roll, a, zoom, a.Length / length);
        target.RestoreToCount(save);
        target.Translate(b.X * .5f, b.Y * .5f);
        Expose(target, sprite, size, mid, roll, b, zoom, b.Length / length);
    }

    // Uniform exposure over press/release scale. All samples use the same
    // hotspot at local (0,0), also for captured PNGs with asymmetric margins.
    void Paint(SKCanvas target, CursorSprite sprite, float size, float past, float density)
    {
        var r = sprite.Rect;
        SKRect Bounds(float factor) => new(r.Left * factor, r.Top * factor, r.Right * factor, r.Bottom * factor);
        // The farthest edge moves by its distance from the hotspot, not
        // by the full diameter. Sample at output resolution, not at the
        // oversampling rate of the translation pass.
        float reach = Math.Max(Math.Max(-r.Left, r.Right), Math.Max(-r.Top, r.Bottom));
        float distance = Math.Abs(size - past) * reach * density;
        if (distance < .5f)
        {
            target.DrawImage(sprite.Image, Bounds((size + past) * .5f), Sampling);
            return;
        }
        int save = target.Save();
        target.ClipRect(Bounds(Math.Max(size, past)));
        var layer = new SKCanvasSaveLayerRec { Flags = SKCanvasSaveLayerRecFlags.F16ColorType };
        target.SaveLayer(in layer);
        int count = Math.Clamp((int)MathF.Ceiling(distance), 2, 32);
        mix.ColorF = new SKColorF(1, 1, 1, 1f / count);
        for (int i = 0; i < count; i++)
        {
            float scale = float.Lerp(past, size, (i + .5f) / count);
            target.DrawImage(sprite.Image, Bounds(scale), Sampling, mix);
        }
        target.RestoreToCount(save);
    }

    // Work in a coordinate system whose X axis is the velocity vector. A
    // sliding line integral then covers the whole shutter with no special
    // center tap, no separated copies and no changing sample count at speed.
    void Expose(SKCanvas target, CursorSprite sprite, float size, float past, float roll, SKPoint travel, float zoom, float? weight = null)
    {
        float angle = MathF.Atan2(travel.Y, travel.X) * 180 / MathF.PI;
        var rect = SKMatrix.CreateRotationDegrees(roll - angle).MapRect(sprite.Rect);
        float scale = Math.Max(size, past);
        float length = travel.Length;
        float w = rect.Width * scale, h = rect.Height * scale;
        // A long shutter may reduce sampling along the sweep. Keep detail
        // across it, and don't change subpixel phase as the margins grow.
        float density = Math.Clamp(180 / Math.Max(w, h), Math.Clamp(zoom, 1, 2), 2);
        float sx = Math.Min(density, (MaxRaster - 8) / (w + length));
        float sy = Math.Min(density, (MaxRaster - 6) / h);
        int margin = (int)MathF.Ceiling(.5f * length * sx) + 2;
        int width = (int)MathF.Ceiling(w * sx) + 2 * margin;
        int height = (int)MathF.Ceiling(h * sy) + 4;
        if (scratch == null || scratch.Width < width || scratch.Height < height)
        {
            int W = Math.Max(scratch?.Width ?? 0, (width + 63) & ~63);
            int H = Math.Max(scratch?.Height ?? 0, (height + 63) & ~63);
            raster?.Dispose();
            scratch?.Dispose();
            scratch = new SKBitmap(W, H, SKColorType.Bgra8888, SKAlphaType.Premul);
            raster = new SKCanvas(scratch);
        }

        float x = margin - rect.Left * scale * sx;
        float y = 2 - rect.Top * scale * sy;
        int save = raster!.Save();
        raster.ClipRect(SKRect.Create(width, height));
        raster.Clear(SKColors.Transparent);
        raster.Translate(x, y);
        raster.Scale(sx, sy);
        raster.RotateDegrees(roll - angle);
        Paint(raster, sprite, size, past, Math.Min(zoom, Math.Max(sx, sy)));
        raster.RestoreToCount(save);
        Integrate(scratch, width, height, length * sx);
        target.RotateDegrees(angle);
        target.Scale(1 / sx, 1 / sy);
        // The CPU canvas consumes the buffer synchronously. Avoid copying the
        // full allocation or uploading unused space from a previous long sweep.
        using var image = SKImage.FromPixels(scratch.Info.WithSize(width, height), scratch.GetPixels(), scratch.RowBytes);
        if (weight.HasValue) mix.ColorF = new(1, 1, 1, weight.Value);
        target.DrawImage(image, -x, -y, Sampling, weight.HasValue ? mix : null);
        GC.KeepAlive(scratch);
    }

    void Integrate(SKBitmap image, int width, int height, float distance)
    {
        if (distance <= 1) return;
        var pixels = MemoryMarshal.Cast<byte, uint>(image.GetPixelSpan());
        // Only pixels at a shutter boundary need fractional coverage. Precompute
        // both partial integrals while visiting each non-empty row just once.
        float radius = (distance - 1) * .5f;
        int inner = (int)radius;
        var edge = Vector128.Create(radius - inner);
        var gain = Vector128.Create(1 / distance);
        var bias = Vector128.Create(.5f);
        int stride = image.RowBytes / 4;
        uint Pack(Vector128<float> color)
        {
            var channels = Vector128.ConvertToInt32(color * gain + bias).AsUInt32();
            var words = Vector128.Narrow(channels, channels);
            return Vector128.Narrow(words, words).AsUInt32().ToScalar();
        }
        for (int y = 0; y < height; y++)
        {
            var row = pixels.Slice(y * stride, width);
            int first = row.IndexOfAnyExcept(0u);
            if (first < 0) continue;
            int last = row.LastIndexOfAnyExcept(0u);
            var total = Vector128<float>.Zero;
            for (int x = first; x <= last; x++)
            {
                var bytes = Vector128.CreateScalar(row[x]).AsByte();
                var color = Vector128.ConvertToSingle(Vector128.WidenLower(Vector128.WidenLower(bytes)).AsInt32());
                var partial = color * edge;
                entering[x] = total + partial;
                total += color;
                leaving[x] = total - partial;
            }
            // The entire sprite fits inside the shutter across a long sweep.
            // The middle is then a constant row, independent of travel length.
            int start = Math.Max(0, first - inner - 1);
            int end = Math.Min(width, last + inner + 2);
            int a = Math.Clamp(last - inner, start, end);
            int b = Math.Clamp(first + inner + 1, start, end);
            for (int x = start; x < Math.Min(a, b); x++)
                row[x] = Pack(entering[x + inner + 1]);
            if (a < b)
                row[a..b].Fill(Pack(total));
            else
            {
                for (int x = b; x < a; x++)
                    row[x] = Pack(entering[x + inner + 1] - leaving[x - inner - 1]);
            }
            for (int x = Math.Max(a, b); x < end; x++)
                row[x] = Pack(total - leaving[x - inner - 1]);
        }
        image.NotifyPixelsChanged();
    }

    void Feedback(SKCanvas canvas, SKPoint center, float u, float size, string effect)
    {
        float fade = MathF.Pow(1 - u, 3);
        bool halo = effect == "halo";
        ink.Style = halo ? SKPaintStyle.Fill : SKPaintStyle.Stroke;
        ink.Color = new SKColor(37, 99, 235, (byte)((halo ? 105 : 153) * fade));
        ink.StrokeWidth = Math.Max(1, 2 * fade);
        canvas.DrawCircle(center, Math.Max(.5f, 28 * size * (halo ? .45f + u : 1.95f * (1 - fade))), ink);
    }

    public void Dispose()
    {
        atlas.Dispose();
        ink.Dispose();
        mix.Dispose();
        raster?.Dispose();
        scratch?.Dispose();
    }
}
