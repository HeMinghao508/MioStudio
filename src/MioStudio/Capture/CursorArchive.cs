using System.Runtime.InteropServices;
using System.Security.Cryptography;
using MioStudio.Core;

namespace MioStudio.Capture;

// Handles can be reused or change when an application restores a system
// cursor. The key used on disk is the asset index, never a process handle.
internal sealed class CursorArchive
{
    private readonly record struct Signature(int Width, int Height, int X, int Y, string Pixels)
    {
        public static Signature Of(CursorPixels image) => new(image.Width, image.Height, image.HotX, image.HotY,
            Convert.ToHexString(SHA256.HashData(image.Bgra)));
    }

    private static readonly (int Id, string Shape)[] BuiltIns =
    [
        (32512, "arrow"), (32513, "text"), (32514, "busy"), (32515, "cross"), (32516, "up"),
        (32642, "sizenwse"), (32643, "sizenesw"), (32644, "sizewe"), (32645, "sizens"),
        (32646, "sizeall"), (32648, "forbidden"), (32649, "hand"), (32650, "busy"), (32651, "help")
    ];

    private readonly Dictionary<nint, string> _system = [];
    private readonly nint _arrow;
    private readonly Dictionary<Signature, string> _equivalent = [];
    private readonly Dictionary<Signature, int> _stored = [];
    private readonly List<CursorAsset> _assets = [];
    private int _encoded, _decoded;
    private nint _last;
    private double _refresh;
    private (string Shape, int Asset) _current = ("hidden", -1);

    public CursorArchive()
    {
        foreach (var (id, name) in BuiltIns)
        {
            var handle = LoadCursor(0, id);
            if (handle == 0) continue;
            if (name == "arrow") _arrow = handle;
            _system[handle] = name;
            if (CursorPixels.Read(handle) is { } image) _equivalent.TryAdd(Signature.Of(image), name);

            // CopyIcon can convert a shared alpha cursor to a masked one. Match
            // both exact renderings without heuristically replacing similar
            // drawing-tool cursors with a stock arrow.
            var copy = CopyIcon(handle);
            if (copy == 0 || copy == handle) continue;
            try
            {
                if (CursorPixels.Read(copy) is { } clone) _equivalent.TryAdd(Signature.Of(clone), name);
            }
            finally { DestroyCursor(copy); }
        }
    }

    public CursorAsset[] ToArray() => [.. _assets];
    internal (string Shape, int Asset) Arrow(double seconds) =>
        _arrow != 0 ? Observe(_arrow, seconds) : ("arrow", -1);
    public void Invalidate() => _last = 0;

    public (string Shape, int Asset) Observe(nint cursor, double seconds)
    {
        if (cursor == 0) return ("hidden", -1);
        if (cursor == _last && seconds < _refresh) return _current;
        _last = cursor;
        _system.TryGetValue(cursor, out var shape);
        // Re-probe in-place changes (brush size, theme, DPI) without rasterizing
        // the same cursor on every motion sample.
        _refresh = seconds + (shape == null ? .10 : 1);
        var image = CursorPixels.Read(cursor);
        if (image == null)
        {
            Invalidate();
            return (shape ?? "custom", -1);
        }
        var signature = Signature.Of(image);
        shape ??= _equivalent.GetValueOrDefault(signature, "custom");
        if (!_stored.TryGetValue(signature, out int index))
        {
            index = Add(image);
            if (index >= 0) _stored.Add(signature, index);
        }
        return _current = (shape, index);
    }

    private int Add(CursorPixels image)
    {
        if (_assets.Count >= ProjectStore.MaxTrackAssets ||
            _decoded + image.Bgra.Length > ProjectStore.MaxDecodedBytes) return -1;
        CursorAsset asset;
        try { asset = image.Encode(); }
        catch (Exception e) when (e is COMException or NotSupportedException or InvalidOperationException)
        {
            // A failed image is recoverable: keep the standard shape and all
            // motion data, and let the compositor use its vector fallback.
            return -1;
        }
        if (_encoded + asset.Png.Length > ProjectStore.MaxTrackBytes) return -1;
        _decoded += image.Bgra.Length;
        _encoded += asset.Png.Length;
        _assets.Add(asset);
        return _assets.Count - 1;
    }

    [DllImport("user32.dll", EntryPoint = "LoadCursorW")]
    private static extern nint LoadCursor(nint instance, nint id);
    [DllImport("user32.dll")] private static extern nint CopyIcon(nint handle);
    [DllImport("user32.dll")] private static extern bool DestroyCursor(nint cursor);
}
