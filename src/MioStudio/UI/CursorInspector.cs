using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using MioStudio.Core;
using MioStudio.Rendering;
using SkiaSharp;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    static string FamilyLabel(string key) => key switch
    {
        "macos" => "macOS",
        "tahoe-inverted" => L("反色 Tahoe", "Inverted Tahoe"),
        "dot" => L("圆点", "Dot"),
        "figma" => "Figma",
        "blue" => L("蓝色", "Blue"),
        _ => "Tahoe"
    };

    // Only built-in inspector thumbnails live across panel rebuilds.
    // Keep captured assets and full-resolution sprites out of this cache.
    readonly Dictionary<(string Family, string Role, bool Shadow), BitmapSource> cursorTiles = [];

    Image ThemeIcon(CursorAtlas atlas, string family, string role, int height)
    {
        var key = (family, role, P.Cursor.Shadow);
        if (!cursorTiles.TryGetValue(key, out var source))
        {
            var sprite = atlas.Get(new(CursorOrigin.Main, role, family), 0, P.Cursor.Shadow);
            source = cursorTiles[key] = CursorSource(sprite);
        }
        return CursorImage(source, height);
    }

    static BitmapSource CursorSource(CursorSprite sprite)
    {
        using var pixmap = sprite.Image.PeekPixels();
        var source = BitmapSource.Create(pixmap.Width, pixmap.Height, 96, 96, PixelFormats.Pbgra32, null,
            pixmap.GetPixels(), pixmap.RowBytes * pixmap.Height, pixmap.RowBytes);
        source.Freeze();
        return source;
    }

    static Image CursorImage(BitmapSource source, int height)
    {
        var image = new Image { Source = source, Height = height, MaxWidth = height, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    void CursorPanel(StackPanel c)
    {
        var track = P.Pointer;
        var current = P.Cursor;
        void Change(CursorStyle value, string? key = null) => Commit(P with { Cursor = value }, key, key == null);
        if (track.Samples.Length == 0 && track.Keys.Length == 0)
        {
            c.Children.Add(Note(L("这段素材没有独立光标数据。使用 MioStudio 录制后，可在这里调整指针、点击和快捷键。", "This video has no cursor data. Record in MioStudio to edit pointers, clicks and shortcuts.")));
            return;
        }
        if (track.Samples.Length > 0 && !track.Samples.All(s => s.Shape == "hidden"))
        {
            var defaults = new CursorStyle();
            var hasAssets = track.Assets.Length > 0;
            var switches = GridOf([0, -1, 12, -1]);
            var reset = Btn(Txt(L("重置", "Reset"), 11, "Muted"), () => Change(defaults with
            {
                Library = P.Cursor.Library,
                ShowKeys = P.Cursor.ShowKeys,
                UseReal = P.Cursor.UseReal
            }));
            reset.Padding = new(6, 0, 6, 0);
            switches.Children.Add(Row(Txt(L("光标", "Cursor"), 13, "Text", true), reset));
            switches.Children.Add(Toggle(L("显示光标", "Cursor"), current.Visible, on => Change(P.Cursor with { Visible = on }, "cursor")).At(1));
            var real = Toggle(L("真实光标", "Real cursor"), hasAssets && current.UseReal, on => Change(P.Cursor with { UseReal = on }));
            real.IsEnabled = hasAssets;
            if (!hasAssets) real.Opacity = .45;
            switches.Children.Add(real.At(3).Tip(L("保留主样式和库中的替换图，其他工具使用录制原图。", "Keep primary and library matches. Use captured images for other tools.")));
            c.Children.Add(switches);
            if (hasAssets && current.UseReal)
                c.Children.Add(Toggle(L("主样式使用录制原图", "Use recorded primary icons"), current.OriginalPrimary, on => Change(P.Cursor with { OriginalPrimary = on })));
            if (!hasAssets) c.Children.Add(Note(L("此轨迹没有录制原图，可用下方样式替换。", "No images were captured. Choose a style below.")));
            var styles = new UniformGrid { Rows = 1 };
            var family = CursorCatalog.Family(current.Style);
            using var atlas = new CursorAtlas(3);
            foreach (string key in CursorCatalog.Families)
            {
                string label = FamilyLabel(key);
                var selected = key == family && !(current.UseReal && current.OriginalPrimary && hasAssets);
                var caption = Txt(key == "tahoe-inverted" ? L("反色", "Inverse") : label, 10.5, selected ? "Bright" : "Muted");
                caption.HorizontalAlignment = HorizontalAlignment.Center;
                var image = ThemeIcon(atlas, key, "arrow", key == "dot" ? 27 : 36);
                var slot = new Grid { Height = 39, Children = { image } };
                var tile = Box(Stack(slot, caption.Pad(0, 0, 0, 5)), selected ? "Tint" : "Field", 10);
                tile.Stroke = B(selected ? "ActiveEdge" : "Line");
                var b = Btn(tile, () => Change(P.Cursor with { Style = key, OriginalPrimary = false })).Tip(label);
                b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                b.Padding = new(0);
                System.Windows.Automation.AutomationProperties.SetName(b, label);
                styles.Children.Add(b.Inset(2));
            }
            c.Children.Add(styles.Pad(-2, 3, -2, 1));
            var variants = Row();
            foreach (string shape in new[] { "arrow", "text", "hand", "cross", "sizewe" })
            {
                variants.Children.Add(ThemeIcon(atlas, family, shape, shape == "arrow" && family == "dot" ? 18 : 24).Pad(4, 0, 4, 0));
            }
            var browse = Btn(Pair(Row(Txt(L("光标库", "Library"), 12), Glyph("\uE76C", 10, "Muted").Pad(6, 0, 0, 0)), variants),
                CursorLibrary, "Field").Pad(0, 5, 0, 0);
            browse.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            browse.ToolTip = L($"查看 {FamilyLabel(family)} 的全部形态和 {track.Assets.Length} 张录制原图", $"Browse {FamilyLabel(family)} variants and {track.Assets.Length} captured assets");
            c.Children.Add(browse);
            c.Children.Add(Range(L("光标大小", "Cursor size"), .5, 10, current.Size, x => Change(P.Cursor with { Size = (float)x }, "size"), x => $"{x:0.00}×", .05, defaults.Size));
            c.Children.Add(Range(L("光标运动模糊", "Cursor motion blur"), 0, 2, current.Blur, x => Change(P.Cursor with { Blur = (float)x }, "blur"), x => $"{x:0.00}×", .05, defaults.Blur));

            c.Children.Add(Toggle(L("光标阴影", "Cursor shadow"), current.Shadow, on => Change(P.Cursor with { Shadow = on })));
            c.Children.Add(Toggle(L("过滤光标闪烁", "Filter cursor flicker"), current.FilterChanges,
                on => CommitAppearance(P with { Cursor = P.Cursor with { FilterChanges = on } }))
                .Tip(L("略过移动时的短暂样式变化，保留点击和稳定停留的指针。", "Skip brief icon changes while moving. Keep deliberate clicks and sustained changes.")));

            string[] effects = ["none", "ripple", "halo"];
            var click = Stack(
                Choices([L("无光效", "None"), L("涟漪", "Ripple"), L("光晕", "Halo")], Array.IndexOf(effects, current.Effect), i => Change(P.Cursor with { Effect = effects[i] })).Pad(-2, 7, -2, 0),
                Range(L("按下与回弹", "Click bounce"), 0, 1, current.Press, x => Change(P.Cursor with { Press = (float)x }, "press"), Percent, .01, defaults.Press),
                Range(L("回弹时长", "Bounce duration"), 60, 500, current.PressDurationMs, x => Change(P.Cursor with { PressDurationMs = (int)x }, "duration"), x => $"{x:0} ms", 5, defaults.PressDurationMs));
            c.Children.Add(Section(L("点击效果", "Click effects"), L("外观与回弹", "Appearance and bounce"), click, expandClick, on => expandClick = on));
            var motion = Stack(
                Range(L("轨迹平滑", "Smoothing"), 0, 1, current.Smooth, x => Change(P.Cursor with { Smooth = (float)x }, "smooth"), Percent, .01, defaults.Smooth),
                Range(L("方向摆动", "Sway"), 0, 1, current.Sway, x => Change(P.Cursor with { Sway = (float)x }, "sway"), Percent, .01, defaults.Sway));
            c.Children.Add(Section(L("移动效果", "Movement"), L("平滑与摆动", "Smoothing and sway"), motion, expandMotion, on => expandMotion = on));
            if (current.UseReal && hasAssets)
                c.Children.Add(Range(L("原图清晰度", "Image detail"), 0, 1, current.Sharpness, x => Change(P.Cursor with { Sharpness = (float)x }, "detail"), Percent, .01, defaults.Sharpness));
        }
        else c.Children.Add(Note(L("没有可替换的指针。旧录制中写入视频的指针无法分离。", "No editable pointer. Cursors embedded in older videos cannot be separated.")));
        c.Children.Add(Separator());
        c.Children.Add(ActionButton("\uE765", Label(Tab.Input), () => OpenTab(Tab.Input)));
    }
    bool expandClick, expandMotion;

    static StackPanel Section(string label, string hint, StackPanel content, bool expanded, Action<bool> remember)
    {
        var rotation = new RotateTransform(expanded ? 90 : 0);
        var icon = Glyph("\uE76C", 10, "Muted").Pad(1, 0, 8, 0);
        icon.RenderTransform = rotation;
        icon.RenderTransformOrigin = new(.5, .5);
        var head = Pair(Row(icon, Txt(label, 12)), Txt(hint, 11, "Muted"));
        var clip = new Border { Child = content, ClipToBounds = true, Height = expanded ? double.NaN : 0 };
        var button = Btn(head, () =>
        {
            expanded = !expanded;
            remember(expanded);
            content.Measure(new Size(Math.Max(1, clip.ActualWidth), double.PositiveInfinity));
            double target = expanded ? content.DesiredSize.Height : 0;
            var duration = TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 260 : 0);
            var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
            var grow = new DoubleAnimation(clip.ActualHeight, target, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
            clip.Height = expanded ? double.NaN : 0;
            clip.BeginAnimation(HeightProperty, grow);
            rotation.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(expanded ? 90 : 0, duration) { EasingFunction = ease });
        }, "Field").Pad(0, 7, 0, 0);
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        button.Height = 36; button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        return Stack(button, clip);
    }
    void CursorLibrary()
    {
        Pause();
        var track = P.Pointer;
        using var atlas = new CursorAtlas(3);
        string family = CursorCatalog.Family(P.Cursor.Style);
        var gallery = new UniformGrid { Rows = 2 };
        string[] titles = [L("箭头", "Arrow"), L("文字", "Text"), L("手形", "Hand"), L("十字", "Crosshair"), L("移动", "Move"),
            L("水平", "Horizontal"), L("垂直", "Vertical"), "↖ ↘", "↙ ↗", L("向上", "Up")];
        int index = 0;
        foreach (var role in CursorCatalog.Primary.Concat(CursorCatalog.Tools))
        {
            var icon = atlas.Get(new(CursorOrigin.Library, role, family), 0, P.Cursor.Shadow);
            var label = Txt(titles[index++], 10.5, "Muted");
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var tile = Stack(CursorImage(CursorSource(icon), 36), label);
            gallery.Children.Add(Box(tile.Inset(3), "Field", 9, false).Inset(2).Tip(label.Text));
        }
        var panel = Stack(Txt(FamilyLabel(family), 13, "Text", true).Pad(0, 0, 0, 6), gallery, Separator(),
            Txt(L("录制的工具光标", "Captured tools"), 13, "Text", true));
        var rows = Stack();
        var scroller = Scroll(rows);
        scroller.MaxHeight = 228;
        panel.Children.Add(scroller);
        var dialog = Dialog(L("光标库", "Cursor library"), panel, 456);
        var ids = track.Samples.Where(s => s.Asset >= 0 && !CursorCatalog.IsMain(s.Shape) &&
                !CursorCatalog.LibraryShape(s.Shape) && !CursorCatalog.UseArrow(s.Shape))
            .Select(s => s.Asset).Distinct().ToArray();
        void Build()
        {
            rows.Children.Clear();
            if (ids.Length == 0)
            {
                rows.Children.Add(Note(L("工程没有额外的工具指针。绘图、笔刷等应用自定义的指针会出现在这里。", "There are no custom tool cursors in this project. Application-specific tools such as brush tips appear here.")).Pad(0, 9, 0, 0));
                return;
            }
            rows.Children.Add(Note(L("可用自己的透明 PNG 替换工具指针。匹配图和热点随工程保存，始终优先于原图。", "Replace tools with your own PNGs. Matches and hotspots are stored in the project and take priority over captured pixels.")).Pad(0, 7, 0, 8));
            foreach (var id in ids)
            {
                var raw = track.Assets[id];
                var hash = CursorCatalog.Id(raw);
                var entry = P.Cursor.Library.FirstOrDefault(e => e.Fingerprint == hash);
                var shown = entry?.Image ?? raw;
                var icon = atlas.Get(new(CursorOrigin.Captured, "custom", "png", shown), P.Cursor.Sharpness, P.Cursor.Shadow);
                var label = Stack(Txt(L($"工具 {id + 1}", $"Tool {id + 1}"), 13, "Text", true), Txt($"{shown.Width} × {shown.Height}    ·    {shown.HotX}, {shown.HotY}", 11, "Muted"));
                var buttons = Row();
                void Apply(CursorAsset? asset)
                {
                    var list = P.Cursor.Library.Where(e => e.Fingerprint != hash).ToList();
                    if (asset != null) list.Add(new(hash, asset));
                    if (list.Count > ProjectStore.MaxLibraryItems || list.Sum(e => e.Image.Png.Length) > ProjectStore.MaxLibraryBytes)
                    {
                        MessageBox.Show(dialog, L("光标库已满，最多 64 张，共 6 MiB。", "Library limit reached (64 images / 6 MiB)."), "MioStudio");
                        return;
                    }
                    Commit(P with { Cursor = P.Cursor with { Library = [.. list] } });
                    Build();
                }
                if (entry != null) buttons.Children.Add(Tool("\uE72C", L("恢复原图", "Restore"), () => Apply(null)));
                buttons.Children.Add(Btn(entry == null ? L("替换…", "Replace…") : L("更换…", "Change…"), () =>
                {
                    var pick = new Microsoft.Win32.OpenFileDialog { Filter = "PNG|*.png", CheckFileExists = true };
                    if (pick.ShowDialog(dialog) != true) return;
                    try
                    {
                        if (new FileInfo(pick.FileName).Length > 2 * 1024 * 1024) throw new InvalidDataException("PNG > 2 MiB");
                        byte[] data = File.ReadAllBytes(pick.FileName);
                        using var codec = SKCodec.Create(new SKMemoryStream(data));
                        if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Png || codec.Info.Width > ProjectStore.MaxCursorEdge || codec.Info.Height > ProjectStore.MaxCursorEdge)
                            throw new InvalidDataException(L("请选择不超过 512 × 512 的 PNG。", "Choose a PNG up to 512 × 512 px."));
                        using var image = SKBitmap.Decode(codec) ?? throw new InvalidDataException("Invalid PNG");
                        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
                        var asset = new CursorAsset(image.Width, image.Height, raw.HotX * image.Width / raw.Width, raw.HotY * image.Height / raw.Height, png.ToArray());
                        SetHotspot(dialog, asset, Apply);
                    }
                    catch (Exception ex) { MessageBox.Show(dialog, ex.Message, "MioStudio"); }
                }, "Field"));
                buttons.Children.Add(Tool("\uE81D", L("调整热点", "Set hotspot"), () => SetHotspot(dialog, shown, Apply)));
                rows.Children.Add(Pair(Row(Box(CursorImage(CursorSource(icon), 33).Inset(5), "Field", 9, false).Pad(0, 0, 9, 0), label), buttons).Pad(0, 4, 0, 3));
            }
        }
        Build();
        dialog.ShowDialog();
        Inspect();
    }

    void SetHotspot(Window owner, CursorAsset asset, Action<CursorAsset?> apply)
    {
        var img = new BitmapImage();
        using var memory = new MemoryStream(asset.Png);
        img.BeginInit(); img.CacheOption = BitmapCacheOption.OnLoad; img.StreamSource = memory; img.EndInit();
        var scale = 196d / Math.Max(asset.Width, asset.Height);
        var box = new Canvas { Width = scale * asset.Width, Height = scale * asset.Height, Background = B("#48484E"), Cursor = System.Windows.Input.Cursors.Cross };
        var marker = Glyph("\uE81D", 19, "#FFCA58");
        box.Children.Add(new Image { Source = img, Width = box.Width, Height = box.Height, Stretch = Stretch.Fill });
        box.Children.Add(marker);
        void Update()
        {
            Canvas.SetLeft(marker, (asset.HotX + .5) * scale - 9.5);
            Canvas.SetTop(marker, (asset.HotY + .5) * scale - 9.5);
        }
        Update();
        box.MouseLeftButtonDown += (_, e) =>
        {
            var p = e.GetPosition(box);
            asset = asset with { HotX = Math.Clamp((int)(p.X / scale), 0, asset.Width - 1), HotY = Math.Clamp((int)(p.Y / scale), 0, asset.Height - 1) };
            Update();
        };
        var content = Stack(box.Inset(13));
        var dialog = Dialog(L("点击图像设置热点", "Click to set hotspot"), content, 310);
        dialog.Owner = owner;
        content.Children.Add(Btn(L("使用此光标", "Apply cursor"), () => { dialog.Close(); apply(asset); }, "Text", "Base").Pad(0, 12, 0, 0));
        dialog.ShowDialog();
    }
}
