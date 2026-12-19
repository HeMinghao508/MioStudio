using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MioStudio.Core;
using MioStudio.Rendering;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    FrameworkElement PresetPreview(StylePreset style)
    {
        // Only built-in wallpaper keys are safe to open. Keep arbitrary preset
        // colors out of the shared theme brush cache.
        static Color Swatch(string? value, string fallback) =>
            (Color)ColorConverter.ConvertFromString(FrameBorder.ParseColor(value) ?? fallback);

        var scene = style.Scene;
        Brush background = scene?.Background switch
        {
            "wallpaper" => WallpaperPreview(Wallpaper.Find(scene.Wallpaper)),
            "gradient" => new LinearGradientBrush(Swatch(scene.Color, "#2E2B34"), Swatch(scene.Color2, "#F79C90"),
                new Point(.09, 0), new Point(.91, 1)),
            "solid" => new SolidColorBrush(Swatch(scene.Color, "#2E2B34")),
            _ => B("Track")
        };
        var composition = new Grid();
        composition.Children.Add(new Border
        {
            Margin = new(8, 5, 8, 5), CornerRadius = new(scene?.Radius > 0 ? 3 : 0),
            Background = B("#66141A26"), BorderThickness = new(1),
            BorderBrush = scene is { Border: true }
                ? new SolidColorBrush(Swatch(scene.BorderColor, FrameBorder.DefaultColor)) { Opacity = scene.BorderOpacity }
                : B("#70FFFFFF")
        });
        if (style.Webcam is { Valid: true } camera)
        {
            var place = camera.Fixed ?? WebcamPlacement.Default;
            var size = Math.Max(8, 36 * (camera.Size ?? place.Size));
            var edge = Math.Max(2, camera.Margin / 30);
            composition.Children.Add(new Border
            {
                Width = size, Height = size, CornerRadius = new(camera.Roundness * size / 2),
                Background = B("#ECF4FAFF"), BorderThickness = new(1), BorderBrush = B("#80000000"),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new(edge + place.X * (58 - size - 2 * edge), edge + place.Y * (36 - size - 2 * edge), 0, 0)
            });
        }
        return new Border
        {
            Width = 60, Height = 38, CornerRadius = new(6), IsHitTestVisible = false,
            BorderThickness = new(1), BorderBrush = B("MenuLine"), Background = background, Child = composition
        };
    }

    static string PresetSummary(StylePreset style)
    {
        var scene = style.Scene;
        var paper = Wallpaper.Find(scene?.Wallpaper);
        var name = scene?.Background switch
        {
            "wallpaper" => L(paper.Chinese, paper.English),
            "gradient" => L("渐变", "Blend"),
            "solid" => L("纯色", "Solid"),
            "blur" => L("虚化", "Blur"),
            _ => L("保留背景", "Keep background")
        };
        if (style.Webcam is { Valid: true } camera && (camera.Size ?? camera.Fixed?.Size) is { } size)
            return $"{name} · {L("小窗", "Cam")} {size * 100:0}%";
        if (!style.IncludesFraming || scene == null) return name;
        var ratio = SceneStyle.FixedRatios.FirstOrDefault(r => Math.Abs(r.Ratio - scene.Aspect) < .001).Name;
        return name + " · " + (ratio ?? (scene.Aspect == 0 ? L("原始画幅", "Original") : L("自定义", "Custom")));
    }
}
