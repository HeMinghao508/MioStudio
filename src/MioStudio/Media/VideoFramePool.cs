using SkiaSharp;

namespace MioStudio.Media;

// Never mutate an exposed SkPixelRef. Only the final Skia release, which
// may be on another thread or after disposal, can return its backing store.
internal sealed class VideoFramePool(SKImageInfo info) : IDisposable
{
    private readonly Lock _gate = new();
    private SKBitmap? _spare;
    private bool _closed;

    internal SKBitmap Rent()
    {
        // Keep at most one spare for HD/UHD, shared by the live and prefetch readers.
        if (info.BytesSize is < 4 * 1024 * 1024 or > 32 * 1024 * 1024) return new SKBitmap(info);
        SKBitmap? storage;
        lock (_gate)
        {
            storage = _spare;
            _spare = null;
        }
        storage ??= new SKBitmap(info);
        var frame = new SKBitmap();
        if (frame.InstallPixels(info, storage.GetPixels(), storage.RowBytes, Return, storage)) return frame;
        // Skia invokes the release callback even if installation fails.
        frame.Dispose();
        throw new InvalidDataException("Cannot allocate decoder frame");
    }

    private void Return(IntPtr address, object context)
    {
        var storage = (SKBitmap)context;
        lock (_gate)
        {
            if (!_closed && _spare == null)
            {
                _spare = storage;
                return;
            }
        }
        storage.Dispose();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _closed = true;
            _spare?.Dispose();
            _spare = null;
        }
    }
}
