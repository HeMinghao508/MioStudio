using MioStudio.Core;
using SkiaSharp;
using static MioStudio.Rendering.SceneGeometry;

namespace MioStudio.Rendering;

/// <summary>
/// Unzoomed set dressing. Camera motion transforms this layer along with the
/// source, without re-rasterizing the gradient or shadow per frame.
/// </summary>
internal sealed class Backdrop : IDisposable
{
    private readonly SKImage? _art;
    private readonly SKRect _bounds, _covered;
    private readonly SKSurface? _blur;
    private readonly SKPaint? _blurPaint;
    private readonly BorderStroke _border = new();
    internal SKPath ContourPath { get; }
    internal float CornerHeight { get; }
    internal SKRect Frame { get; }
    private SceneStyle Style { get; set; }
    internal int Width { get; }
    internal int Height { get; }

    internal Backdrop(int width, int height, SKRect frame, SceneStyle style, BackgroundImageCache backgrounds)
    {
        Width = width;
        Height = height;
        Frame = frame;
        Style = style;
        _bounds = SKRect.Create(width, height);
        float unit = Math.Min(width, height) / 1080f;
        float radius = Math.Min(Math.Max(style.Radius, 0) * unit, Math.Min(frame.Width, frame.Height) * .5f / CornerExtent);
        ContourPath = Contour(frame, radius);
        CornerHeight = radius * CornerExtent;
        if (frame == _bounds && radius == 0)
        {
            backgrounds.Clear();
            return;
        }
        var image = backgrounds.Get(style, width, height);
        _covered = SKRect.Inflate(frame, -2, -Math.Min(radius * CornerExtent + 2, frame.Height / 2));
        // Only the photographed background benefits from native resolution.
        // Soft artwork is bounded in memory even on an 8K export canvas.
        float ratio = style.Background is "image" or "wallpaper" ? 1 : Math.Min(1, 1600f / Math.Max(width, height));
        int aw = (int)Math.Ceiling(width * ratio), ah = (int)Math.Ceiling(height * ratio);
        using var surface = SKSurface.Create(new SKImageInfo(aw, ah));
        var canvas = surface.Canvas;
        canvas.Scale(aw / (float)width, ah / (float)height);
        if (style.Background == "blur")
        {
            float down = Math.Min(1, 220f / Math.Max(width, height));
            _blur = SKSurface.Create(new SKImageInfo(Math.Max(1, (int)(width * down)), Math.Max(1, (int)(height * down))));
            using var filter = SKImageFilter.CreateBlur(5, 5, SKShaderTileMode.Clamp);
            _blurPaint = new() { ImageFilter = filter };
            canvas.Clear(new SKColor(12, 10, 16, 68));
        }
        else
        {
            DrawBackground(canvas, style, image);
        }
        if (style.PhysicalShadow && style.Shadow > 0)
        {
            var direction = PhysicalShadow.Direction(style.LightAngle);
            float softness = Math.Clamp(style.Softness, .1f, 2);
            float length = Math.Clamp(style.ShadowLength, 0, SceneStyle.MaxShadowLength);
            // The canvas length is the throw before the soft outer edge.
            float reach = unit * Math.Max(12, length * (1 + .8f * softness));
            PhysicalShadow.Draw(canvas, frame, radius, _bounds, direction, reach, unit * 12, softness, style.Shadow);
        }
        else if (style.Shadow > 0)
        {
            DrawShadow(canvas, unit * 30, unit * 19, style.Shadow * .69f);
            DrawShadow(canvas, unit * 6, unit * 3, style.Shadow * .5f);
        }
        _art = surface.Snapshot();
    }

    private void DrawShadow(SKCanvas canvas, float sigma, float offset, float amount)
    {
        using var mask = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, sigma);
        using var paint = new SKPaint
        {
            Color = SKColors.Black.WithAlpha((byte)Math.Clamp(255 * amount, 0, 255)),
            IsAntialias = true,
            MaskFilter = mask
        };
        canvas.Save();
        canvas.Translate(0, offset);
        canvas.DrawPath(ContourPath, paint);
        canvas.Restore();
    }

    private void DrawBackground(SKCanvas canvas, SceneStyle style, SKImage? image)
    {
        var baseColor = Color(style.Color, new SKColor(46, 43, 52));
        canvas.Clear(baseColor.WithAlpha(255));
        if (style.Background is "image" or "wallpaper")
        {
            if (image != null)
                canvas.DrawImage(image, Cover(SKRect.Create(image.Width, image.Height), Width / (float)Height), _bounds, Linear);
        }
        else if (style.Background == "gradient")
        {
            var accent = Color(style.Color2, new SKColor(247, 156, 144));
            using var gradient = SKShader.CreateLinearGradient(new(Width * .09f, 0), new(Width * .91f, Height),
                [baseColor, accent], SKShaderTileMode.Clamp);
            using var light = SKShader.CreateRadialGradient(new(Width * .87f, -Height * .12f), Width * .72f,
                [new SKColor(255, 236, 229, 82), new SKColor(255, 236, 229, 0)], SKShaderTileMode.Clamp);
            using var paint = new SKPaint { Shader = gradient, IsDither = true };
            canvas.DrawRect(_bounds, paint);
            paint.Shader = light;
            canvas.DrawRect(_bounds, paint);
        }
    }

    /// <returns>False if the movie completely covers the output, making the contour clip unnecessary.</returns>
    internal bool Draw(SKCanvas canvas, SKImage video, CameraPose pose)
    {
        if (_art == null) return false;
        var low = pose.ToScene(default);
        var high = pose.ToScene(new SKPoint(1, 1));
        var visible = new SKRect(Width * low.X, Height * low.Y, Width * high.X, Height * high.Y);
        if (_covered.Contains(visible)) return false;
        canvas.Save();
        if (!_covered.IsEmpty) canvas.ClipRect(_covered, SKClipOperation.Difference);
        if (_blur != null)
        {
            var source = Cover(Camera.Crop(Style).Pixels(video), Width / (float)Height);
            _blur.Canvas.DrawImage(video, source, _blur.Canvas.DeviceClipBounds, Linear, _blurPaint);
            using var blurred = _blur.Snapshot();
            canvas.DrawImage(blurred, _bounds, Linear);
        }
        canvas.DrawImage(_art, _bounds, Linear);
        canvas.Restore();
        return true;
    }

    // Reuse the wallpaper and shadow during live border edits.
    internal bool TryReuse(SceneStyle next)
    {
        if (Style == next) return true;
        if ((Style with { Outline = next.Outline }) != next) return false;
        Style = next;
        return true;
    }

    internal void DrawBorder(SKCanvas canvas, float unit) => _border.Draw(canvas, ContourPath, Style.Outline, unit);

    public void Dispose()
    {
        _art?.Dispose();
        _blur?.Dispose();
        _blurPaint?.Dispose();
        _border.Dispose();
        ContourPath.Dispose();
    }
}
