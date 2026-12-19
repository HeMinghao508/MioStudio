using System.Diagnostics;
using SkiaSharp;

namespace MioStudio.Rendering;

// Device creation/driver startup never stalls a frame. A pending or unsupported
// backend uses the same immutable plan on the CPU, including the very first frame.
internal sealed class ShutterAcceleration : IDisposable
{
    private Task<GpuShutter?>? _pending;
    private GpuShutter? _gpu;
    private bool _disabled;
    internal long Frames { get; private set; }

    internal bool TryApply(SKBitmap source, SKBitmap output, ReadOnlySpan<ExposurePass> passes)
    {
        long pixels = (long)source.Width * source.Height;
        if (_disabled || pixels is < 3_000_000 or > GpuShutter.MaxPixels || passes.Length < 5) return false;
        if (_gpu == null)
        {
            if (_pending == null)
            {
                if (Environment.GetEnvironmentVariable("MIO_CPU_SHUTTER") == "1")
                {
                    _disabled = true;
                    return false;
                }
                var reserved = GpuShutter.TryReserve();
                if (reserved == null) return false;
                _pending = Task.Run(() => Create(reserved));
            }
            if (!_pending.IsCompleted) return false;
            _gpu = _pending.Result;
            _pending = null;
            if (_gpu == null) { _disabled = true; return false; }
        }

        try
        {
            _gpu.Apply(source, output, passes);
            Frames++;
            return true;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Shutter fallback: {0}", ex.Message);
            Dispose();
            return false;
        }
    }

    private static GpuShutter? Create(GpuShutter reserved)
    {
        try { reserved.Initialize(); return reserved; }
        catch (Exception ex)
        {
            reserved.Dispose();
            Trace.TraceInformation("CPU shutter: {0}", ex.Message);
            return null;
        }
    }

    internal void Trim()
    {
        _gpu?.ReleaseTextures();
        if (_pending != null) ReleasePending();
    }

    public void Dispose()
    {
        _disabled = true;
        _gpu?.Dispose();
        _gpu = null;
        if (_pending != null) ReleasePending();
    }

    private void ReleasePending()
    {
        _ = _pending!.ContinueWith(static t => t.Result?.Dispose(), TaskScheduler.Default);
        _pending = null;
    }
}
