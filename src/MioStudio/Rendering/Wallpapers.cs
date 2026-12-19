using MioStudio.Core;
using SkiaSharp;

namespace MioStudio.Rendering;

// Only the stable key is persisted. Neither the original download directory nor
// the current installation path belongs in a project file.
internal sealed record Wallpaper(string Key, string Chinese, string English)
{
    internal static readonly Wallpaper[] All =
    [
        new(SceneStyle.DefaultWallpaper, "深海", "Deep Sea"),
        new("Midnight", "夜幕", "Midnight"),
        new("BlueSilk", "蓝绸", "Blue Silk"),
        new("Aurora", "极光", "Aurora"),
        new("Daybreak", "晨光", "Dawn"),
        new("Sunrise", "暖阳", "Sunrise"),
        new("Afterglow", "晚霞", "Dusk"),
        new("NightDunes", "月沙", "Dunes"),
        new("VioletVale", "紫谷", "Violet"),
        new("RoseMist", "粉雾", "Rose")
    ];

    internal static Wallpaper Find(string? key) => Array.Find(All, item => item.Key == key) ?? All[0];

    internal Stream Open(bool thumbnail = false) => typeof(Wallpaper).Assembly.GetManifestResourceStream(
        $"MioStudio.{(thumbnail ? "Thumbs" : "Wallpapers")}.{Key}.jpg")
        ?? throw new InvalidDataException($"Missing wallpaper: {Key}");
}

// Keep one decoded image per renderer; framing edits can reuse it.
internal sealed class BackgroundImageCache : IDisposable
{
    private (string? File, string? Key, int Width, int Height) current;
    private SKImage? image;

    internal SKImage? Get(SceneStyle scene, int width, int height)
    {
        if (scene.Background is not ("wallpaper" or "image"))
        {
            Clear();
            return null;
        }
        var paper = scene.Background == "wallpaper" ? Wallpaper.Find(scene.Wallpaper) : null;
        var key = (paper == null ? scene.ImagePath : null, paper?.Key, width, height);
        if (image != null && current == key) return image;
        Clear();
        current = key;
        if (paper == null) return image = OpenFile(scene.ImagePath, width, height);
        using var stream = paper.Open();
        return image = Decode(stream, width, height, out _);
    }

    internal static SKImage? OpenFile(string? path, int width, int height) =>
        OpenFile(path, width, height, out _);

    internal static SKImage? OpenFile(string? path, int width, int height, out SKEncodedOrigin origin)
    {
        origin = SKEncodedOrigin.TopLeft;
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            path[1] != ':' || !File.Exists(path)) return null;
        try
        {
            using var file = File.OpenRead(path);
            return file.Length > 64L * 1024 * 1024 ? null : Decode(file, width, height, out origin);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    static SKImage? Decode(Stream stream, int width, int height, out SKEncodedOrigin origin)
    {
        using var codec = SKCodec.Create(stream);
        origin = codec?.EncodedOrigin ?? SKEncodedOrigin.TopLeft;
        if (codec == null || (long)codec.Info.Width * codec.Info.Height > 40_000_000) return null;
        float cover = Math.Max((float)width / codec.Info.Width, (float)height / codec.Info.Height);
        var size = codec.GetScaledDimensions(Math.Min(1, MathF.Ceiling(cover * 8) / 8));
        var alpha = codec.Info.IsOpaque ? SKAlphaType.Opaque : SKAlphaType.Premul;
        using var pixels = new SKBitmap(size.Width, size.Height, SKColorType.Bgra8888, alpha);
        if (codec.GetPixels(pixels.Info, pixels.GetPixels()) != SKCodecResult.Success) return null;
        pixels.SetImmutable();
        return SKImage.FromBitmap(pixels);
    }

    public void Dispose() => Clear();

    internal void Clear()
    {
        image?.Dispose();
        image = null;
    }
}
