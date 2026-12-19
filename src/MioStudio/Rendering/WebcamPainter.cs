using MioStudio.Core;
using SkiaSharp;
using static MioStudio.Rendering.SceneGeometry;

namespace MioStudio.Rendering;

// X and Y are fractions of the free travel, not fractions of the picture.
// Resizing a corner placement therefore preserves its anchor. A centered
// placement stays centered, and there are no jumps between anchor regions.
internal readonly record struct WebcamLayout(float Width, float Height, float Size, float Progress = 0, float Shrink = .2f,
    float BaseMargin = WebcamTrack.DefaultMargin)
{
    internal WebcamLayout(float width, float height, WebcamPlacement p, float progress, WebcamTrack track)
        : this(width, height, p.Size, progress, track.Shrink, track.Margin) { }

    private float ShortEdge => Math.Min(Width, Height);
    internal float Side => ShortEdge * Size * (1 - Shrink * Progress);
    internal float Margin => ShortEdge * float.Lerp(BaseMargin, BaseMargin * (32f / WebcamTrack.DefaultMargin),
        Progress * Math.Min(1, Shrink / .20f)) / 1080;
    private float TravelX => Width - Side - 2 * Margin;
    private float TravelY => Height - Side - 2 * Margin;

    internal SKRect Box(WebcamPlacement p) =>
        SKRect.Create(Margin + p.X * TravelX, Margin + p.Y * TravelY, Side, Side);

    internal WebcamPlacement Place(float left, float top) => new(
        Math.Clamp((left - Margin) / TravelX, 0, 1),
        Math.Clamp((top - Margin) / TravelY, 0, 1), Size);
}

internal sealed partial class WebcamPainter : IDisposable
{
    // Rasterize the penumbra once per renderer, independent of zoom and DPI.
    private const int Tile = 384;
    private SKPath contour = WebcamContour(Tile, WebcamTrack.DefaultRoundness);
    private float roundness = WebcamTrack.DefaultRoundness;
    private SKImage? shadow;
    private (bool Physical, float Angle, float Softness) shadowKey;
    private SKRect shadowBounds;
    private readonly SKPaint shade = new();
    private readonly BorderStroke border = new();
    private readonly SKPaint fade = new();
    private readonly CameraShutter shutter = new();
    private SKBitmap? layer;
    private SKCanvas? layerCanvas;

    private void PrepareContour(float value)
    {
        if (roundness == value) return;
        roundness = value;
        contour.Dispose();
        contour = WebcamContour(Tile, roundness);
        shadow?.Dispose();
        shadow = null;
    }

    private void PrepareShape(WebcamTrack track)
    {
        PrepareContour(track.Roundness);
        if (track.Shadow == 0) return;
        var key = (track.PhysicalShadow, Angle: track.PhysicalShadow ? track.LightAngle : 0f, track.Softness);
        if (shadow != null && shadowKey == key) return;

        // Keep the inset's footprint steady when the light aperture changes.
        const float reach = Tile * .35f, contact = Tile * .055f;
        const float offset = Tile * .045f;
        float sigma = Tile * .064f * track.Softness;
        var direction = PhysicalShadow.Direction(key.Angle);
        var frame = SKRect.Create(Tile, Tile);
        if (track.PhysicalShadow)
            shadowBounds = PhysicalShadow.Bounds(frame, direction, reach, contact, track.Softness);
        else
        {
            float pad = MathF.Ceiling(6 + 3 * sigma);
            shadowBounds = SKRect.Inflate(frame, pad, pad);
            shadowBounds.Bottom += MathF.Ceiling(offset);
        }
        using var surface = SKSurface.Create(new SKImageInfo((int)shadowBounds.Width, (int)shadowBounds.Height));
        var c = surface.Canvas;
        c.Clear(SKColors.Transparent);
        c.Translate(-shadowBounds.Left, -shadowBounds.Top);
        if (track.PhysicalShadow)
            PhysicalShadow.Draw(c, frame, Tile * .5f * roundness, shadowBounds, direction, reach, contact, track.Softness);
        else
        {
            using var ink = new SKPaint { IsAntialias = true };
            using var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, sigma);
            ink.MaskFilter = blur;
            ink.Color = SKColors.Black.WithAlpha(206);
            c.Save();
            c.Translate(0, offset);
            c.DrawPath(contour, ink);
            c.Restore();
            ink.MaskFilter = null;
            ink.BlendMode = SKBlendMode.Clear;
            c.DrawPath(contour, ink);
        }
        shadow?.Dispose();
        shadow = surface.Snapshot();
        shadowKey = key;
    }

    private void Paint(SKCanvas c, SKImage image, SKRect box, WebcamTrack track, float unit)
    {
        int save = c.Save();
        c.Translate(box.Left, box.Top);
        c.Scale(box.Width / Tile);
        if (shadow != null && shade.ColorF.Alpha > 0) c.DrawImage(shadow, shadowBounds, Linear, shade);
        c.ClipPath(contour, SKClipOperation.Intersect, true);
        if (track.Mirror)
        {
            c.Translate(Tile, 0);
            c.Scale(-1, 1);
        }
        c.DrawImage(image, SKRect.Create(Tile, Tile), Linear);
        // Convert canvas pixels to local tile units before the shutter and fade.
        border.Draw(c, contour, track.Outline, unit * Tile / box.Width);
        c.RestoreToCount(save);
    }

    internal void Draw(SKCanvas c, SKBitmap video, WebcamTrack track, Camera camera,
        double time, double sourceTime, VideoClip clip, SKBitmap output, float opacity = 1)
    {
        if (opacity <= 0) return;
        PrepareShape(track);
        float dissolve = 1 - opacity;
        SKRect At(double t)
        {
            double source = Math.Clamp(sourceTime + (t - time) * clip.Speed, clip.In, Math.BitDecrement(clip.Out));
            var p = track.At(source);
            var box = new WebcamLayout(output.Width, output.Height, p, camera.WebcamProgress(t), track).Box(p);
            float swell = box.Width * .04f * dissolve;
            box.Inflate(swell, swell);
            return box;
        }
        using var image = SKImage.FromPixels(video.Info, video.GetPixels(), video.RowBytes);
        var frame = At(time);
        double half = track.Blur / 100d;
        var a = half > 0 ? At(time - half) : frame;
        var b = half > 0 ? At(time + half) : frame;
        float distance = Math.Max(Math.Abs(a.Left - b.Left), Math.Abs(a.Right - b.Right));
        distance = Math.Max(distance, Math.Max(Math.Abs(a.Top - b.Top), Math.Abs(a.Bottom - b.Bottom)));
        shade.ColorF = new SKColorF(1, 1, 1, track.Shadow);
        bool moving = distance >= .85f;
        float unit = Math.Min(output.Width, output.Height) / 1080f;
        if (!moving && dissolve == 0) Paint(c, image, frame, track, unit);
        else
        {
            // Draw the whole inset just once. A small transparent gutter keeps
            // the clamped texture transparent at the limits of the exposure.
            SKRect Extent(SKRect box) => track.Shadow == 0 ? box : SKRect.Create(
                box.Left + shadowBounds.Left * box.Width / Tile, box.Top + shadowBounds.Top * box.Width / Tile,
                shadowBounds.Width * box.Width / Tile, shadowBounds.Height * box.Width / Tile);
            var bounds = SKRect.Union(Extent(frame), SKRect.Union(Extent(a), Extent(b)));
            bounds.Inflate(5, 5);
            int left = (int)Math.Floor(bounds.Left), top = (int)Math.Floor(bounds.Top);
            // Bucket allocations so a fractional zoom step can reuse both buffers.
            static int Bucket(float side) => ((int)Math.Ceiling(side) + 64) & ~63;
            int width = Bucket(bounds.Width), height = Bucket(bounds.Height);
            if (layer == null || layer.Width != width || layer.Height != height)
            {
                layerCanvas?.Dispose();
                layer?.Dispose();
                layer = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
                layerCanvas = new SKCanvas(layer);
            }
            frame.Offset(-left, -top);
            var canvas = moving ? shutter.BeginInset(a, b, frame, distance, layer) : layerCanvas!;
            canvas.Clear(SKColors.Transparent);
            Paint(canvas, image, frame, track, unit);
            if (moving) shutter.Resolve(layer);
            using var result = SKImage.FromPixels(layer.Info, layer.GetPixels(), layer.RowBytes);
            if (dissolve == 0) c.DrawImage(result, left, top);
            else
            {
                // Blur the masked image and shadow together, never the screen behind it.
                // Defocus peaks late in the fade, then goes to zero at both ends.
                float sigma = frame.Width * .043f * (6.75f * dissolve * dissolve * opacity);
                using var filter = sigma < .1f ? null : SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Decal);
                fade.ImageFilter = filter;
                fade.ColorF = new SKColorF(1, 1, 1, opacity);
                c.DrawImage(result, left, top, fade);
                fade.ImageFilter = null;
            }
        }
        GC.KeepAlive(video);
    }

    public void Dispose()
    {
        contour.Dispose();
        shadow?.Dispose();
        shade.Dispose();
        border.Dispose();
        fade.Dispose();
        shutter.Dispose();
        layerCanvas?.Dispose();
        layer?.Dispose();
    }
}
