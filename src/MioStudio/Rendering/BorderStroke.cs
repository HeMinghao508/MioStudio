using MioStudio.Core;
using SkiaSharp;

namespace MioStudio.Rendering;

// The caller clips the video to this same path. Only the inside half of
// the stroke remains, so the outer silhouette and shadow never move.
internal sealed class BorderStroke : IDisposable
{
    private SKPaint? paint;
    private FrameBorder? last;

    public void Draw(SKCanvas canvas, SKPath contour, FrameBorder border, float unit)
    {
        if (!border.Enabled || border.Opacity <= 0) return;
        paint ??= new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke };
        if (last != border)
        {
            paint.Color = SKColor.Parse(border.Color).WithAlpha((byte)MathF.Round(255 * border.Opacity));
            last = border;
        }
        paint.StrokeWidth = 2 * border.Width * unit;
        canvas.DrawPath(contour, paint);
    }

    public void Dispose() => paint?.Dispose();
}
