using MioStudio.Core;
using SkiaSharp;

namespace MioStudio.Rendering;

internal readonly record struct ExposurePass(SKRect Past, SKRect Future);

/// <summary>
/// Reproject this scene along the instantaneous affine camera path. Each pair
/// doubles the temporal sample count without redrawing the layers or reading
/// video from another cut. Both sides carry equal exposure, with no extra
/// center sample. The HUD is composited separately after the shutter closes.
/// </summary>
internal sealed class CameraShutter : IDisposable
{
    private SKBitmap? _buffer;
    internal VideoRaster.Views? Views { get; private set; }
    private SKCanvas? _canvas;
    private float _dx, _dy, _logScale;
    private float _radius;
    private readonly ShutterFilter _filter = new();
    private readonly ShutterAcceleration _acceleration = new();
    internal long AcceleratedFrames => _acceleration.Frames;

    internal SKCanvas? Begin(Camera camera, CameraPose pose, double time, int width, int height, float amount)
    {
        if (amount <= 0 || pose.Scale <= 1 || width < 2 || height < 2)
        {
            Release();
            return null;
        }

        // The default 2x covers 97.6% of a 60 Hz frame. Estimate velocity in edit time, so
        // pausing a preview and writing a 30/60 fps file yield the same pose.
        amount = Math.Min(amount, CameraStyle.MaxBlur);
        float half = amount * .976f / 240;
        // Measure the actual sweep for long shutters, including acceleration
        // and braking. Keep a minimum baseline for sub-pixel motion.
        double step = Math.Max(half, 1d / 240);
        var a = camera.Evaluate(time - step);
        var b = camera.Evaluate(time + step);
        float gain = half / (float)(step * 2);
        _logScale = MathF.Log(b.Scale / a.Scale) * gain;
        _dx = width * ((b.Offset.X - a.Offset.X) * gain - pose.Offset.X * _logScale);
        _dy = height * ((b.Offset.Y - a.Offset.Y) * gain - pose.Offset.Y * _logScale);

        float x = Math.Max(Math.Abs(_dx), Math.Abs(_dx + width * _logScale));
        float y = Math.Max(Math.Abs(_dy), Math.Abs(_dy + height * _logScale));
        float distance = MathF.Sqrt(x * x + y * y);
        if (distance < .33f)
        {
            Release();
            return null;
        }
        // Keep the original limit up to 2x, then extend it with the exposure.
        float limit = 42f * Math.Max(1, amount / 2);
        float cap = Math.Min(1, limit * Math.Min(width, height) / (1080 * distance));
        _dx *= cap;
        _dy *= cap;
        _logScale *= cap;
        distance *= cap;
        _radius = distance;

        return Surface(width, height, SKAlphaType.Opaque);
    }

    // The inset and its shadow form one transparent layer with an independent
    // exposure. Estimate velocity at its own origin instead of the screen origin.
    internal SKCanvas BeginInset(SKRect start, SKRect end, SKRect center, float travel, SKBitmap output)
    {
        _logScale = MathF.Log(end.Width / start.Width) * .5f;
        _dx = (end.Left - start.Left) * .5f - center.Left * _logScale;
        _dy = (end.Top - start.Top) * .5f - center.Top * _logScale;
        _radius = travel * .5f;
        return Surface(output.Width, output.Height, SKAlphaType.Premul);
    }

    private SKCanvas Surface(int width, int height, SKAlphaType alpha)
    {
        if (_buffer == null || _buffer.Width != width || _buffer.Height != height || _buffer.AlphaType != alpha)
        {
            Release();
            _buffer = new SKBitmap(width, height, SKColorType.Bgra8888, alpha);
            _canvas = new SKCanvas(_buffer);
            if (alpha == SKAlphaType.Opaque) Views = new(_buffer);
        }
        return _canvas!;
    }

    // Screen-space blur of the hotspot, expressed in unzoomed canvas
    // pixels so the foreground cursor can use its own single exposure pass.
    internal SKMatrix CursorSweep(CameraPose pose, int width, int height) =>
        SKMatrix.CreateScaleTranslation(2 * _logScale, 2 * _logScale,
            2 * (_dx + width * pose.Offset.X * _logScale) / pose.Scale,
            2 * (_dy + height * pose.Offset.Y * _logScale) / pose.Scale);

    internal void Resolve(SKBitmap output)
    {
        // Convolution on an affine flow. The half-step pairs commute, since
        // every sample has the same zoom pivot. An odd count leaves the final
        // pixels in the caller's bitmap, with one reusable scratch surface.
        var source = _buffer!;
        var target = output;
        var info = source.Info;
        // Convolving two uniform shutters (5/8 and 3/8 of the interval)
        // gives an even center with gently tapered tails. Each subdivision
        // adds two half-steps and fades in at pixel scale to avoid a pop.
        int depth = Math.Max(0, (int)MathF.Ceiling(MathF.Log2(_radius)) - 1);
        Span<ExposurePass> passes = stackalloc ExposurePass[2 * depth + 1];
        for (int i = 2 * depth; i >= 0; i--)
        {
            int level = (i + 1) / 2;
            float u = ((i & 1) == 0 ? .3125f : .375f) / (1 << level);
            float fade = i == 0 ? (_radius - .33f) / .67f : 2 * (_radius / (1 << level) - 1);
            u *= Math.Clamp(fade, 0, 1);
            passes[2 * depth - i] = new(Projection(-u, info), Projection(u, info));
        }
        if (info.AlphaType == SKAlphaType.Opaque && _acceleration.TryApply(source, output, passes)) return;
        foreach (var pass in passes)
        {
            _filter.Apply(source, target, pass.Past, pass.Future);
            (source, target) = (target, source);
        }
    }

    private SKRect Projection(float fraction, SKImageInfo info)
    {
        float log = _logScale * fraction;
        float scale = MathF.Exp(log);
        float motion = MathF.Abs(log) < .0001f ? fraction * (1 + .5f * log) : (scale - 1) / _logScale;
        return SKRect.Create(_dx * motion, _dy * motion, info.Width * scale, info.Height * scale);
    }

    private void Release()
    {
        _acceleration.Trim();
        Views?.Dispose();
        Views = null;
        _canvas?.Dispose();
        _canvas = null;
        _buffer?.Dispose();
        _buffer = null;
    }
    public void Dispose()
    {
        Release();
        _acceleration.Dispose();
    }
}
