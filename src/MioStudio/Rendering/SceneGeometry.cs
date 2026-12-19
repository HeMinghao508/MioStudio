using MioStudio.Core;
using SkiaSharp;

namespace MioStudio.Rendering;

internal static class SceneGeometry
{
    internal static readonly SKSamplingOptions Linear = new(SKFilterMode.Linear);

    internal static SKColor Color(string value, SKColor fallback) =>
        !string.IsNullOrWhiteSpace(value) && SKColor.TryParse(value, out var color) ? color : fallback;

    internal static SKColor SlideBackground(CaptionLook look)
    {
        if (look.BackgroundColor is { } fill && SKColor.TryParse(fill, out var chosen)) return chosen;
        var text = Color(look.Color, SKColors.Black);
        return .299 * text.Red + .587 * text.Green + .114 * text.Blue > 145
            ? new SKColor(14, 14, 16) : SKColors.White;
    }

    internal static SKRect Pixels(this SKRect rect, SKImage source) =>
        new(rect.Left * source.Width, rect.Top * source.Height, rect.Right * source.Width, rect.Bottom * source.Height);

    internal static SKPoint Map(this SKRect frame, SKRect viewport, SKPoint point) =>
        new(frame.Left + (point.X - viewport.Left) * frame.Width / viewport.Width,
            frame.Top + (point.Y - viewport.Top) * frame.Height / viewport.Height);

    internal static SKRect Cover(SKRect source, float aspect)
    {
        float w = Math.Min(source.Width, source.Height * aspect);
        float h = Math.Min(source.Height, source.Width / aspect);
        return SKRect.Create(source.MidX - w / 2, source.MidY - h / 2, w, h);
    }

    internal const float CornerExtent = 1.62f;

    // The standard continuous corner eventually consumes the entire straight
    // edge. Continue towards two 45-degree arcs instead of clamping the slider.
    internal static SKPath WebcamContour(float side, float roundness)
    {
        if (roundness >= 1)
        {
            var circle = new SKPath();
            circle.AddCircle(side * .5f, side * .5f, side * .5f);
            return circle;
        }
        float arc = Math.Max(0, (roundness * CornerExtent - 1) / (CornerExtent - 1));
        return Contour(SKRect.Create(side, side), side * .5f * roundness, arc);
    }

    // Two mirrored cubics per corner. At the standard profile the first two
    // controls are collinear with the edge, giving zero curvature at the join.
    internal static SKPath Contour(SKRect rect, float radius, float arc = 0)
    {
        var path = new SKPath();
        if (radius <= 0)
        {
            path.AddRect(rect);
            return path;
        }
        float distance = Math.Min(CornerExtent * radius, Math.Min(rect.Width, rect.Height) * .5f);
        const float diagonal = .70710678f, tangent = .26521649f; // cos(π/4), 4/3 tan(π/16)
        float mid = distance * float.Lerp(.18f, 1 - diagonal, arc);
        float control = distance * float.Lerp(.60f, 1 - tangent, arc);
        float reach = distance * float.Lerp(.18f, diagonal * tangent, arc);
        float near = mid - reach, far = mid + reach;
        float l = rect.Left, t = rect.Top, r = rect.Right, b = rect.Bottom;
        path.MoveTo(l + distance, t);
        path.LineTo(r - distance, t);
        path.CubicTo(r - control, t, r - far, t + near, r - mid, t + mid);
        path.CubicTo(r - near, t + far, r, t + control, r, t + distance);
        path.LineTo(r, b - distance);
        path.CubicTo(r, b - control, r - near, b - far, r - mid, b - mid);
        path.CubicTo(r - far, b - near, r - control, b, r - distance, b);
        path.LineTo(l + distance, b);
        path.CubicTo(l + control, b, l + far, b - near, l + mid, b - mid);
        path.CubicTo(l + near, b - far, l, b - control, l, b - distance);
        path.LineTo(l, t + distance);
        path.CubicTo(l, t + control, l + near, t + far, l + mid, t + mid);
        path.CubicTo(l + far, t + near, l + control, t, l + distance, t);
        path.Close();
        return path;
    }
}
