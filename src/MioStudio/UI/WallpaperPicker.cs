using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MioStudio.Core;
using MioStudio.Rendering;
using SkiaSharp;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    private readonly Dictionary<string, ImageBrush> wallpaperThumbnails = [];

    ImageBrush WallpaperPreview(Wallpaper paper)
    {
        if (wallpaperThumbnails.TryGetValue(paper.Key, out var brush)) return brush;
        using var stream = paper.Open(thumbnail: true);
        var thumbnail = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        brush = new ImageBrush(thumbnail) { Stretch = Stretch.UniformToFill };
        brush.Freeze();
        return wallpaperThumbnails[paper.Key] = brush;
    }

    (string? Path, ImageBrush? Brush) customThumbnail;

    static ImageBrush? CustomPreview(string path)
    {
        const int width = 144, height = 88;
        using var image = BackgroundImageCache.OpenFile(path, width, height);
        if (image == null) return null;
        using var pixels = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(pixels);
        canvas.Clear(SKColors.Transparent);
        var source = SceneGeometry.Cover(SKRect.Create(image.Width, image.Height), width / (float)height);
        canvas.DrawImage(image, source, SKRect.Create(width, height), SceneGeometry.Linear);
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null,
            pixels.GetPixels(), pixels.ByteCount, pixels.RowBytes);
        var brush = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
        brush.Freeze();
        return brush;
    }

    StackPanel WallpaperPicker(SceneStyle scene, Action<SceneStyle> choose)
    {
        var selected = scene.Background == "wallpaper" ? Wallpaper.Find(scene.Wallpaper) : null;
        var grid = new UniformGrid { Columns = 5 };
        foreach (var paper in Wallpaper.All)
        {
            string name = L(paper.Chinese, paper.English);
            bool active = selected == paper;
            var tile = new Surface
            {
                Height = 44, Radius = 8, Fill = WallpaperPreview(paper),
                Stroke = B(active ? "Bright" : "Line")
            };
            if (active)
            {
                var check = Glyph("\uE73E", 10, "#FFFFFF");
                check.HorizontalAlignment = HorizontalAlignment.Center;
                tile.Child = new Border
                {
                    Width = 16, Height = 16, CornerRadius = new(8), Child = check,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Background = B("Accent"), Margin = new(4)
                };
            }
            var button = Btn(tile, () =>
            {
                if (!active) choose(P.Scene with { Background = "wallpaper", Wallpaper = paper.Key, ImagePath = null });
            }, active ? "Tint" : "Transparent");
            button.Padding = new(3);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            System.Windows.Automation.AutomationProperties.SetName(button, name);
            grid.Children.Add(button);
        }

        void Import()
        {
            if (Pick(ImageFilter) is not { } file) return;
            if (CustomPreview(file) is not { } brush)
            {
                Info(L("无法读取图片", "Cannot open image"), L("请选择有效图片，最大 64 MiB、4000 万像素。", "Choose a valid image up to 64 MiB and 40 megapixels."));
                return;
            }
            customThumbnail = (file, brush);
            choose(P.Scene with { Background = "image", ImagePath = file });
        }
        if (selected == null && scene.ImagePath is { } path && path != customThumbnail.Path)
            customThumbnail = (path, CustomPreview(path));
        string label = selected == null ? L("更换图片", "Replace image") : L("导入图片", "Import image");
        FrameworkElement icon = selected == null && customThumbnail.Brush is { } preview && scene.ImagePath == customThumbnail.Path
            ? new Surface { Width = 39, Height = 24, Radius = 6, Fill = preview, Stroke = B("Bright") }
            : Glyph("\uE710", 14);
        var import = Btn(Row(icon.Pad(0, 0, 7, 0), Txt(label, 12)), Import, "Field");
        System.Windows.Automation.AutomationProperties.SetName(import, label);
        return Stack(grid.Pad(-3, -3, -3, 0), import.Pad(0, 4, 0, 0));
    }
}
