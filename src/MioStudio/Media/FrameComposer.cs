using MioStudio.Core;
using MioStudio.Rendering;
using SkiaSharp;

namespace MioStudio.Media;

// A surface belongs to one worker until its pixel consumer has finished.
internal sealed class FrameSurface : IDisposable
{
    internal SKBitmap Pixels { get; }
    internal SKCanvas Canvas { get; }

    internal FrameSurface(int width, int height, SKAlphaType alpha)
        : this(new SKBitmap(width, height, SKColorType.Bgra8888, alpha)) { }

    // The owner keeps this PBGRA back buffer locked until the worker has
    // released the Skia view. InstallPixels never takes ownership of the bytes.
    internal static FrameSurface Borrow(int width, int height, IntPtr pixels, int stride)
    {
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        if (pixels == IntPtr.Zero || stride < info.RowBytes) throw new ArgumentException("Invalid raster");
        var view = new SKBitmap();
        if (view.InstallPixels(info, pixels, stride)) return new(view);
        view.Dispose();
        throw new InvalidOperationException("Cannot attach preview buffer");
    }

    private FrameSurface(SKBitmap pixels)
    {
        Pixels = pixels;
        try { Canvas = new(Pixels); }
        catch { Pixels.Dispose(); throw; }
    }

    public void Dispose()
    {
        Canvas.Dispose();
        Pixels.Dispose();
    }
}

// Preview and export share the same source clock, inset and compositing path.
internal sealed class FrameComposer(int cameraWidth, int fps = 0) : IDisposable
{
    private readonly WebcamSource _camera = new(cameraWidth, fps);
    private readonly SceneRenderer _renderer = new();

    internal void Draw(FrameSurface surface, SKBitmap input, Project project, double time,
        CancellationToken token, bool playing = false)
    {
        var inset = _camera.Frame(project, time, token, playing);
        token.ThrowIfCancellationRequested();
        _renderer.Draw(surface.Canvas, input, surface.Pixels, project, time, preview: fps == 0, webcam: inset);
        surface.Canvas.Flush();
    }

    public void Dispose()
    {
        _camera.Dispose();
        _renderer.Dispose();
    }
}
