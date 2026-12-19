using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using MioStudio.Core;
using SkiaSharp;

namespace MioStudio.Rendering;

internal enum CursorOrigin { Main, Library, Captured }
internal readonly record struct CursorIcon(CursorOrigin Origin, string Shape, string Style, CursorAsset? Asset = null, int SourceEdge = 0);

// System status icons use the family arrow, even if their old PNGs are still
// in the recording. Custom tools retain their library and captured image fallback.
internal static class CursorCatalog
{
    static readonly ConditionalWeakTable<CursorAsset, string> Identifiers = new();
    internal static string Id(CursorAsset asset) => Identifiers.GetValue(asset, static x => Convert.ToHexString(SHA256.HashData(x.Png)));
    internal static readonly string[] Families = ["macos", "tahoe", "tahoe-inverted", "dot", "figma"];
    internal static readonly string[] Primary = ["arrow", "text", "hand"];
    internal static readonly string[] Tools = ["cross", "sizeall", "sizewe", "sizens", "sizenwse", "sizenesw", "up"];
    internal static bool IsMain(string shape) => Primary.Contains(shape);
    internal static bool LibraryShape(string shape) => Tools.Contains(shape);
    internal static bool UseArrow(string shape) => shape is "busy" or "forbidden" or "help";

    // Opening an older project does not alter the saved style or replace its PNG library.
    internal static string Family(string key) => key switch
    {
        "black" => "macos",
        "white" => "tahoe-inverted",
        "minimal" => "figma",
        "blue" => "blue",
        _ => Families.Contains(key) ? key : "tahoe"
    };

    internal static CursorIcon Resolve(CursorStyle style, PointerTrack track, PointerSample s)
    {
        var png = (uint)s.Asset < (uint)track.Assets.Length ? track.Assets[s.Asset] : null;
        string primary = Family(style.Style);
        if (IsMain(s.Shape))
        {
            if (style.OriginalPrimary && style.UseReal && png != null)
                return new(CursorOrigin.Main, s.Shape, "system", png);
            return new(CursorOrigin.Main, s.Shape, primary);
        }
        if (LibraryShape(s.Shape)) return new(CursorOrigin.Library, s.Shape, primary);
        if (png != null && !UseArrow(s.Shape))
        {
            foreach (var item in style.Library)
                if (string.Equals(item.Fingerprint, Id(png), StringComparison.OrdinalIgnoreCase))
                    return new(CursorOrigin.Library, "custom", "png", item.Image, Math.Max(png.Width, png.Height));
            if (style.UseReal) return new(CursorOrigin.Captured, "custom", "png", png);
        }
        return new(CursorOrigin.Main, "arrow", primary);
    }
}

// The same icons are used in the inspector and the compositor. Each sprite is
// anchored at the hotspot (0,0), including the transparent margin for its shadow.
internal sealed record CursorSprite(SKImage Image, SKRect Rect) : IDisposable
{
    public void Dispose() => Image.Dispose();
}

internal sealed class CursorAtlas(int density = 8) : IDisposable
{
    private readonly record struct CacheKey(CursorIcon Icon, int Detail, bool Shadow);
    readonly Dictionary<CacheKey, CursorSprite> sprites = [];
    readonly Queue<CacheKey> inserted = [];

    internal CursorSprite Get(CursorIcon icon, float sharpness, bool shadow = true)
    {
        var detail = icon.Asset == null ? 0 : Math.Clamp((int)MathF.Round(sharpness * 24), 0, 24);
        var key = new CacheKey(icon, detail, shadow);
        if (sprites.TryGetValue(key, out var sprite)) return sprite;
        // Bound native raster storage even for animated or frequently changing tools.
        if (sprites.Count >= 36)
        {
            sprites.Remove(inserted.Dequeue(), out var evicted);
            evicted!.Dispose();
        }
        if (icon.Asset != null) sprite = Raster(icon.Asset, detail / 24f, icon.SourceEdge);
        sprite ??= CursorGlyphs.Create(icon, density);
        if (shadow)
        {
            using var ink = sprite;
            sprite = AddShadow(ink);
        }
        sprites.Add(key, sprite);
        inserted.Enqueue(key);
        return sprite;
    }

    // Composite exactly once per cache entry. Pixel-aligned padding preserves
    // the original scale, mask and hotspot even for asymmetric captured images.
    static CursorSprite AddShadow(CursorSprite ink)
    {
        var src = ink.Image;
        float dx = ink.Rect.Width / src.Width, dy = ink.Rect.Height / src.Height;
        float scale = Math.Min(1, Math.Max(ink.Rect.Width, ink.Rect.Height) / 22);
        float sigma = 1.28f * scale, drop = 1.55f * scale;
        int x = (int)MathF.Ceiling(sigma * 3.5f / dx);
        int y = (int)MathF.Ceiling((sigma * 3.5f + drop) / dy);
        using var surface = SKSurface.Create(new SKImageInfo(src.Width + 2 * x, src.Height + 2 * y));
        using var shadow = SKImageFilter.CreateDropShadow(0, drop / dy, sigma / dx, sigma / dy, new(0, 0, 0, 121));
        using var effect = new SKPaint { ImageFilter = shadow };
        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.DrawImage(src, x, y, effect);
        return new(surface.Snapshot(), SKRect.Inflate(ink.Rect, x * dx, y * dy));
    }

    static CursorSprite? Raster(CursorAsset sprite, float strength, int sourceEdge)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(sprite.Png));
        if (codec == null || codec.Info.Width != sprite.Width || codec.Info.Height != sprite.Height ||
            sprite.Width is < 1 or > 512 || sprite.Height is < 1 or > 512) return null;
        using var original = SKBitmap.Decode(codec);
        if (original == null) return null;
        // The target resolution is independent of preview quality. Cubic magnification
        // and edge-limited detail recovery happen just once per unique sprite.
        var factor = Math.Clamp(192f / Math.Max(sprite.Width, sprite.Height), 1, 8);
        int width = (int)Math.Round(sprite.Width * factor), height = (int)Math.Round(sprite.Height * factor);
        using var large = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var surface = new SKCanvas(large))
        {
            surface.Clear(SKColors.Transparent);
            using var img = SKImage.FromBitmap(original);
            surface.DrawImage(img, new SKRect(0, 0, width, height), new SKSamplingOptions(SKCubicResampler.Mitchell));
        }
        if (strength > 0) Sharpen(large, strength, Math.Max(1, (int)Math.Round(factor * .44)));
        // A replacement can have many more pixels than the icon it represents.
        // Keep the original physical extent. User magnification is applied once at draw time.
        int edge = Math.Max(sprite.Width, sprite.Height);
        float unit = .60f * Math.Min(96, sourceEdge > 0 ? sourceEdge : edge) / edge;
        return new(SKImage.FromBitmap(large), SKRect.Create(-sprite.HotX * unit, -sprite.HotY * unit, sprite.Width * unit, sprite.Height * unit));
    }

    static void Sharpen(SKBitmap bitmap, float strength, int offset)
    {
        int width = bitmap.Width, height = bitmap.Height;
        var input = bitmap.Pixels;
        var output = new SKColor[input.Length];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var i = y * width + x;
                var pixel = input[i];
                if (pixel.Alpha == 0) continue;
                var a = input[y * width + Math.Max(0, x - offset)];
                var b = input[y * width + Math.Min(width - 1, x + offset)];
                var c = input[Math.Max(0, y - offset) * width + x];
                var d = input[Math.Min(height - 1, y + offset) * width + x];
                float unit = 1f / Math.Max(1, a.Alpha + b.Alpha + c.Alpha + d.Alpha);
                byte Recover(byte center, byte l, byte r, byte u, byte v)
                {
                    float detail = center - (l * a.Alpha + r * b.Alpha + u * c.Alpha + v * d.Alpha) * unit;
                    return (byte)Math.Clamp(center + Math.Clamp(detail * strength, -26, 26), 0, 255);
                }
                float edge = pixel.Alpha - (a.Alpha + b.Alpha + c.Alpha + d.Alpha) * .25f;
                byte opacity = (byte)Math.Clamp(pixel.Alpha + edge * strength * 1.25f, 0, 255);
                output[i] = new(Recover(pixel.Red, a.Red, b.Red, c.Red, d.Red), Recover(pixel.Green, a.Green, b.Green, c.Green, d.Green),
                    Recover(pixel.Blue, a.Blue, b.Blue, c.Blue, d.Blue), opacity);
            }
        bitmap.Pixels = output;
    }

    public void Dispose()
    {
        foreach (var sprite in sprites.Values) sprite.Dispose();
        sprites.Clear();
        inserted.Clear();
    }
}
