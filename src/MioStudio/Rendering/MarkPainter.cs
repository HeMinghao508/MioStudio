using MioStudio.Core;
using SkiaSharp;
using static MioStudio.Rendering.SceneGeometry;

namespace MioStudio.Rendering;

internal sealed partial class MarkPainter : IDisposable
{
    private readonly SKPaint _pen = new() { IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
    private readonly SKPaint _blur = new();

    internal MarkPainter()
    {
        using var filter = SKImageFilter.CreateBlur(2.5f, 2.5f, SKShaderTileMode.Clamp);
        _blur.ImageFilter = filter;
    }

    private static SKRect Bounds(Annotation a, float width, float height) =>
        SKRect.Create(width * (a.X - a.Width / 2), height * (a.Y - a.Height / 2), width * a.Width, height * a.Height);

    public void DrawRegions(SKCanvas canvas, ReadOnlySpan<Annotation> marks, double t, int w, int h,
        SKImage video, SKRect viewport, SKRect frame)
    {
        // Magnify before blurring. A blur covers its entire rectangle throughout
        // the interval, including the first and last frames of an animated cut.
        for (int pass = 0; pass < 2; pass++)
            foreach (var mark in marks)
            {
                if (t < mark.Start || t >= mark.End || mark.Kind != (pass == 0 ? "magnify" : "blur")) continue;
                var destination = SKRect.Intersect(frame, Bounds(mark, w, h));
                if (destination.IsEmpty) continue;
                float sx = viewport.Width * video.Width / frame.Width;
                float sy = viewport.Height * video.Height / frame.Height;
                var sample = SKRect.Create(viewport.Left * video.Width + (destination.Left - frame.Left) * sx,
                    viewport.Top * video.Height + (destination.Top - frame.Top) * sy, destination.Width * sx, destination.Height * sy);
                if (mark.Kind == "magnify")
                {
                    using var ring = Contour(destination, Math.Min(destination.Width, destination.Height) * .5f);
                    canvas.Save();
                    canvas.ClipPath(ring, SKClipOperation.Intersect, true);
                    sample.Inflate(-sample.Width * .23f, -sample.Height * .23f);
                    canvas.DrawImage(video, sample, destination, Linear);
                    canvas.Restore();
                    _pen.Color = Color(mark.Color, SKColors.White);
                    _pen.Style = SKPaintStyle.Stroke;
                    _pen.StrokeWidth = Annotation.DefaultStroke * Math.Min(w, h) / 1080f;
                    canvas.DrawPath(ring, _pen);
                }
                else
                {
                    float down = 1080f / Math.Min(w, h) / 9;
                    var info = new SKImageInfo(Math.Clamp((int)(destination.Width * down), 1, 512),
                                               Math.Clamp((int)(destination.Height * down), 1, 512));
                    using var surface = SKSurface.Create(info);
                    surface.Canvas.DrawImage(video, sample, info.Rect, Linear, _blur);
                    using var blurred = surface.Snapshot();
                    canvas.DrawImage(blurred, destination, Linear);
                }
            }
    }

    internal static (float Scale, float Opacity, float Blur) Appearance(Annotation mark, double time)
    {
        if (!mark.Animate) return (1, 1, 0);
        // Mirror the entrance around the hold. Even short marks get a
        // fully legible section, and seeking needs no previous frame.
        double ramp = Math.Min(.24, (mark.End - mark.Start) * .4);
        double edge = Math.Min(time - mark.Start, mark.End - time);
        float amount = PointerMotion.Ease(edge / ramp);
        return (float.Lerp(.92f, 1, amount), amount, (1 - amount) * 12);
    }

    public void DrawShapes(SKCanvas canvas, ReadOnlySpan<Annotation> marks, double t,
        float width, float height, float unit, TypePainter text)
    {
        _lightingFrame++;
        if (marks.Length == 0) return;
        width /= unit;
        height /= unit;
        canvas.Save();
        canvas.Scale(unit);
        foreach (var a in marks)
        {
            if (t < a.Start || t >= a.End || !Annotation.SupportsStyle(a.Kind)) continue;
            var motion = Appearance(a, t);
            if (motion.Opacity <= 0) continue;
            var box = Bounds(a, width, height);
            if (box.IsEmpty) continue;
            TypePainter.Block? label = null;
            if (a.Kind == "text")
            {
                if (string.IsNullOrWhiteSpace(a.Text)) continue;
                (label, box) = text.Measure(a.Text, a.Size, box, width, height);
            }
            _pen.Color = Color(a.Color, SKColors.White).WithAlpha(255);
            _pen.Style = SKPaintStyle.Stroke;
            _pen.StrokeWidth = Math.Clamp(a.Size, 1, 48);
            int saved = canvas.Save();
            if (motion.Scale != 1) canvas.Scale(motion.Scale, motion.Scale, box.MidX, box.MidY);
            float glowRadius = a.Glow > 0 ? 3.5f * Spread(label?.Size ?? _pen.StrokeWidth) : 0;
            float padding = (a.Kind == "arrow" ? 3.2f : 1f) * (label == null ? _pen.StrokeWidth : 0)
                + 4 * motion.Blur + 4;
            var region = SKRect.Inflate(box, padding + glowRadius, padding + glowRadius);
            if (a.Shadow > 0)
            {
                float radius = padding + 3.5f * a.ShadowSoftness;
                var shadow = SKRect.Inflate(box, radius, radius);
                shadow.Offset(ShadowOffset(a.ShadowDistance));
                region = SKRect.Union(region, shadow);
            }
            if (!canvas.QuickReject(region))
            {
                if (motion.Opacity < 1) Fade(canvas, region, motion.Opacity, motion.Blur);
                if (a.Shadow > 0 || a.Glow > 0)
                    DrawLighting(canvas, box, a, label, text);
                DrawInk(canvas, box, a, label, text);
            }
            canvas.RestoreToCount(saved);
        }
        canvas.Restore();
    }

    private void DrawInk(SKCanvas canvas, SKRect box, Annotation a, TypePainter.Block? label, TypePainter text)
    {
        switch (a.Kind)
        {
            case "text":
                text.Draw(canvas, label!, box, _pen.Color);
                break;
            case "line":
            case "arrow":
                DrawLine(canvas, box, a);
                break;
            case "ellipse":
                canvas.DrawOval(box, _pen);
                break;
            case "rect":
            case "dashed":
                using (var shape = Contour(box, a.Rounded ? 12 : 0))
                using (var dash = a.Kind == "dashed" ? SKPathEffect.CreateDash([19, 14], 0) : null)
                {
                    _pen.StrokeJoin = a.Rounded ? SKStrokeJoin.Round : SKStrokeJoin.Miter;
                    _pen.StrokeCap = a.Rounded ? SKStrokeCap.Round : SKStrokeCap.Butt;
                    _pen.PathEffect = dash;
                    canvas.DrawPath(shape, _pen);
                    _pen.PathEffect = null;
                    _pen.StrokeCap = SKStrokeCap.Round;
                    _pen.StrokeJoin = SKStrokeJoin.Round;
                }
                break;
        }
    }

    private static void Fade(SKCanvas canvas, SKRect region, float opacity, float blur)
    {
        using var defocus = blur < .05f ? null : SKImageFilter.CreateBlur(blur, blur, SKShaderTileMode.Decal);
        using var paint = new SKPaint
        {
            Color = SKColors.White.WithAlpha((byte)Math.Round(255 * opacity)),
            ImageFilter = defocus
        };
        canvas.ClipRect(region);
        canvas.SaveLayer(paint);
    }

    private void DrawLine(SKCanvas canvas, SKRect box, Annotation a)
    {
        float x0 = a.ReverseX ? box.Right : box.Left, y0 = a.ReverseY ? box.Top : box.Bottom;
        float dx = a.ReverseX ? -box.Width : box.Width, dy = a.ReverseY ? box.Height : -box.Height;
        float x = x0 + dx, y = y0 + dy;
        canvas.DrawLine(x0, y0, x, y, _pen);
        if (a.Kind != "arrow") return;
        canvas.Translate(x, y);
        canvas.RotateRadians(MathF.Atan2(dy, dx));
        float tip = Math.Min(_pen.StrokeWidth * 4.5f, Math.Max(box.Width, box.Height) * .44f);
        canvas.DrawLine(0, 0, -tip, tip * .56f, _pen);
        canvas.DrawLine(0, 0, -tip, -tip * .56f, _pen);
    }

    public void Dispose()
    {
        _blur.Dispose();
        _pen.Dispose();
        DisposeLighting();
    }
}
