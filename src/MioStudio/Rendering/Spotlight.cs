using MioStudio.Core;
using SkiaSharp;

namespace MioStudio.Rendering;

internal static class Spotlight
{
    // Transparent white interpolated towards black can produce a light halo.
    // Keep RGB black throughout the feather and ease coverage at both edges.
    private static readonly SKColor[] Falloff = Enumerable.Range(0, 10)
        .Select(i => SKColors.Black.WithAlpha((byte)Math.Round(255 * PointerMotion.Ease((i - 1) / 8d))))
        .ToArray();

    internal static Annotation Resolve(Annotation mark, Project p, double time, EditedPointer pointer, SKRect frame, SKRect crop)
    {
        if (mark.Kind != "spotlight") return mark;
        var style = mark.Light;
        if (!style.Follow || p.Pointer.Samples.Length == 0 || pointer.Follow(p, time, style.Speed) is not { } point)
            return mark;
        var center = frame.Map(crop, point);
        return mark with { X = Math.Clamp(center.X, frame.Left, frame.Right), Y = Math.Clamp(center.Y, frame.Top, frame.Bottom) };
    }

    internal static float Envelope(Annotation a, double time)
    {
        if (!a.Animate) return 1;
        double k = Math.Min(1, (a.End - a.Start) / .65);
        float t = (float)Math.Clamp(Math.Min((time - a.Start) / .35, (a.End - time) / .30) / k, 0, 1);
        return t * t * t * (10 + t * (6 * t - 15));
    }

    internal static void Draw(SKCanvas canvas, Project p, ReadOnlySpan<Annotation> marks,
        double time, EditedPointer pointer, CameraPose pose, int w, int h)
    {
        foreach (var mark in marks)
        {
            if (mark.Kind != "spotlight" || time < mark.Start || time >= mark.End) continue;
            var style = mark.Light;
            float amount = Envelope(mark, time);
            byte alpha = (byte)(255 * amount * Math.Clamp(style.Darkness, 0, 1));
            if (alpha == 0) continue;
            var a = Resolve(mark, p, time, pointer, pose.Frame, pose.Crop);
            // The mask is now in output pixels, while the aperture is anchored
            // in the scene. Project only the aperture, never the webcam.
            var center = pose.ToScreen(new(a.X, a.Y));
            float grow = (.4f + .1f * amount) * pose.Scale;
            float rx = Math.Clamp(a.Width, .001f, 1) * w * grow;
            float ry = style.Shape == "circle" ? rx : Math.Clamp(a.Height, .001f, 1) * h * grow;
            float x = center.X * w, y = center.Y * h;
            float feather = Math.Clamp(style.Feather, 0, .95f);
            using var paint = new SKPaint { Color = SKColors.Black.WithAlpha(alpha), IsAntialias = true };
            if (style.Shape == "rect")
            {
                using var path = SceneGeometry.Contour(new(x - rx, y - ry, x + rx, y + ry), Math.Min(rx, ry) * .28f);
                path.FillType = SKPathFillType.InverseEvenOdd;
                using var blur = feather > 0 ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, Math.Min(rx, ry) * feather * .45f) : null;
                paint.MaskFilter = blur;
                canvas.DrawPath(path, paint);
                continue;
            }
            // A gradient in unit-circle coordinates keeps the falloff smooth
            // even on a long ellipse, without a full-frame temporary layer.
            if (feather <= 0)
            {
                using var hole = new SKPath { FillType = SKPathFillType.InverseEvenOdd };
                hole.AddOval(new SKRect(x - rx, y - ry, x + rx, y + ry));
                canvas.DrawPath(hole, paint);
                continue;
            }
            float outer = 1 + feather * .5f;
            float inner = (1 - feather * .5f) / outer;
            var stops = new float[Falloff.Length];
            for (int i = 1; i < stops.Length; i++)
                stops[i] = float.Lerp(inner, 1, (i - 1f) / (stops.Length - 2));
            using var shader = SKShader.CreateRadialGradient(default, outer, Falloff, stops, SKShaderTileMode.Clamp);
            paint.Shader = shader;
            int saved = canvas.Save();
            try
            {
                canvas.Translate(x, y);
                canvas.Scale(rx, ry);
                canvas.DrawPaint(paint);
            }
            finally { canvas.RestoreToCount(saved); }
        }
    }
}
