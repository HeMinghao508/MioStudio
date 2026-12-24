using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using MioStudio.Core;

namespace MioStudio.UI;

internal static partial class Kit
{
    public static Preferences Prefs { get; } = ProjectStore.LoadPreferences();
    public static string L(string zh, string en) => Prefs.English ? en : zh;
    public static string MarkName(string kind) => kind switch
    {
        "text" => L("文字", "Text"),
        "rect" => L("矩形", "Box"),
        "ellipse" => L("椭圆", "Oval"),
        "arrow" => L("箭头", "Arrow"),
        "line" => L("线条", "Line"),
        "dashed" => L("虚线框", "Dash"),
        "blur" => L("模糊", "Blur"),
        "spotlight" => L("聚光灯", "Spotlight"),
        "loupe" => L("玻璃放大", "Glass Loupe"),
        "magnify" => L("旧版局部放大", "Legacy lens"),
        _ => L("标注", "Mark")
    };
    public static bool Dark { get; private set; }
    static readonly Dictionary<string, SolidColorBrush> Colors = [];
    public static SolidColorBrush B(string key)
    {
        if (Colors.TryGetValue(key, out var b)) return b;
        b = new((Color)ColorConverter.ConvertFromString(key));
        b.Freeze();
        return Colors[key] = b;
    }
    public static void SetTheme()
    {
        Dark = Prefs.Theme switch
        {
            "light" => false,
            "system" => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) as int? != 1,
            _ => true
        };
        void Apply(string key, string dark, string light)
        {
            var value = B(Dark ? dark : light);
            Colors[key] = value;
            Application.Current.Resources[key] = value;
        }
        Apply("Base", "#101010", "#E8E8E8");
        Apply("Stage", "#0D0D0D", "#F6F6F6");
        Apply("Timeline", "#121213", "#EEEEF1");
        Apply("Panel", "#1B1B1B", "#F9F9F9");
        Apply("Menu", "#1E1E1E", "#F9F9F9");
        Apply("MenuLine", "#3B3B3B", "#D4D4D4");
        Apply("Field", "#242424", "#EFEFEF");
        Apply("Line", "#343434", "#D7D7D7");
        Apply("Track", "#383838", "#DADADA");
        Apply("Text", "#F1F1F1", "#202020");
        Apply("Muted", "#BDBDBD", "#585858");
        Apply("Dim", "#85858D", "#77777F");
        Apply("Accent", "#135CBE", "#1267D5");
        Apply("Tint", "#0644A1", "#CDE2FF");
        Apply("Bright", "#DAEBFF", "#003F99");
        Apply("ActiveEdge", "#5290EA", "#64A3FF");
        Apply("Hover", "#18FFFFFF", "#11000000");
        Apply("Red", "#FF695E", "#DF3F38");
    }
    public static void SavePrefs()
    {
        try { ProjectStore.SavePreferences(Prefs); }
        catch (Exception e) { App.Log(e); }
    }

    public static string Clock(double t, bool fraction = false)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, t));
        return (time.TotalHours >= 1 ? $"{(int)time.TotalHours}:" : "") + $"{time.Minutes:00}:{time.Seconds:00}" + (fraction ? $".{time.Milliseconds / 10:00}" : "");
    }

    public static T At<T>(this T element, int col, int row = 0) where T : UIElement
    { Grid.SetColumn(element, col); Grid.SetRow(element, row); return element; }
    public static T Pad<T>(this T element, double l, double t, double r, double b) where T : FrameworkElement
    { element.Margin = new(l, t, r, b); return element; }
    public static T Inset<T>(this T element, double pad) where T : FrameworkElement => element.Pad(pad, pad, pad, pad);
    public static T Tip<T>(this T element, string tip) where T : FrameworkElement
    { element.ToolTip = tip; ToolTipService.SetInitialShowDelay(element, 400); return element; }
    public static Grid GridOf(double[] cols, params double[] rows)
    {
        static GridLength Unit(double n) => n switch { -1 => GridLength.Auto, 0 => new(1, GridUnitType.Star), _ => new(n) };
        Grid g = new();
        foreach (var n in cols) g.ColumnDefinitions.Add(new() { Width = Unit(n) });
        foreach (var n in rows) g.RowDefinitions.Add(new() { Height = Unit(n) });
        return g;
    }
    public static StackPanel Stack(params UIElement[] parts)
    {
        var panel = new StackPanel();
        foreach (var part in parts) panel.Children.Add(part);
        return panel;
    }
    public static StackPanel Row(params UIElement[] parts)
    {
        var panel = Stack(parts);
        panel.Orientation = Orientation.Horizontal;
        panel.VerticalAlignment = VerticalAlignment.Center;
        return panel;
    }
    public static Grid Pair(UIElement left, UIElement right)
    {
        var g = GridOf([0, -1]);
        g.Children.Add(left);
        g.Children.Add(right.At(1));
        return g;
    }
    public static Surface Box(UIElement child, string bg = "Panel", double radius = 14, bool line = true) =>
        new() { Child = child, Fill = B(bg), Stroke = line ? B("Line") : null, Radius = radius };
    public static TextBlock Txt(string text, double size = 13, string color = "Text", bool bold = false) =>
        new()
        {
            Text = text,
            FontSize = size,
            Foreground = B(color),
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
    public static TextBlock Note(string text)
    {
        var label = Txt(text, 12, "Muted");
        label.TextWrapping = TextWrapping.Wrap;
        label.LineHeight = 20;
        return label;
    }
    public static TextBlock Glyph(string code, double size = 16, string color = "Text")
    {
        var icon = Txt(code, size, color);
        icon.FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets");
        return icon;
    }
    public static Button Btn(object content, Action action, string bg = "Transparent", string fg = "Text")
    {
        Button b = new() { Content = content, Background = B(bg), Foreground = B(fg), VerticalAlignment = VerticalAlignment.Center };
        b.Click += (_, _) => action();
        return b;
    }
    static readonly Dictionary<string, Geometry> Icons = [];
    public static FrameworkElement ToolIcon(string code, string color = "Text")
    {
        var shape = code switch
        {
            "pointer" => "M2 2 L15 8 L9 9 L7 15 Z",
            "line" => "M2 14 L14 2",
            "fast" => "M1 3 L6 8 1 13 M8 3 L13 8 8 13",
            "smooth" => "M1 13 C11 13 5 3 15 3 M1 10 V13 H4 M12 3 H15 V6",
            "responsive" => "M1 9 H4 L6 3 10 14 12 7 H15",
            "loupe" => "M12 6.6 A5.4 5.4 0 1 1 1.2 6.6 A5.4 5.4 0 1 1 12 6.6 Z M10.5 10.5 L15 15 M3.7 6.4 A3.1 3.1 0 0 1 6.5 3.7",
            "spotlight" => "M1 8 A7 7 0 1 0 15 8 A7 7 0 1 0 1 8 Z M4 8 A4 4 0 0 1 8 4 M7 8 A1 1 0 1 0 9 8 A1 1 0 1 0 7 8 Z",
            "arrow" => "M2 14 L14 2 M5 2 H14 V11",
            "rect" or "dashed" => "M4 2 H13 Q15 2 15 4 V12 Q15 14 13 14 H4 Q2 14 2 12 V4 Q2 2 4 2 Z",
            "ellipse" => "M1 8 A7 7 0 1 0 15 8 A7 7 0 1 0 1 8 Z",
            "blur" => "M2 5 V2 H5 M11 2 H14 V5 M14 11 V14 H11 M5 14 H2 V11 M4 9 L9 4 M7 12 L12 7",
            _ => null
        };
        if (shape == null) return Glyph(code == "text" ? "\uE8D2" : code, 15, color);
        if (!Icons.TryGetValue(shape, out var geometry))
        {
            geometry = Geometry.Parse(shape);
            geometry.Freeze();
            Icons.Add(shape, geometry);
        }
        var icon = new System.Windows.Shapes.Path
        {
            Data = geometry,
            Width = 14,
            Height = 14,
            Stretch = Stretch.Uniform,
            Stroke = B(color),
            StrokeThickness = 1.35,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Fill = code == "pointer" ? B(color) : null
        };
        if (code == "dashed") icon.StrokeDashArray = new DoubleCollection { 2, 2 };
        return icon;
    }
    public static Button Tool(string code, string hint, Action action, bool selected = false, double width = 31)
    {
        var icon = ToolIcon(code, selected ? "Bright" : "Text");
        var b = Btn(icon, action, selected ? "Tint" : "Transparent").Tip(hint);
        b.Width = width;
        b.Height = width;
        b.Padding = new(0);
        System.Windows.Automation.AutomationProperties.SetName(b, hint);
        return b;
    }
    public static Button ActionButton(string code, string title, Action action, bool primary = false)
    {
        var color = primary ? "Base" : "Text";
        return Btn(Row(Glyph(code, 15, color).Pad(0, 0, 7, 0), Txt(title, 13, color, primary)), action, primary ? "Text" : "Field");
    }
    public static FrameworkElement Separator(bool vertical = false) => vertical
        ? new Border { Width = 1, Height = 18, Background = B("Line") }.Pad(8, 0, 8, 0)
        : new Border { Height = 1, Background = B("Line") }.Pad(0, 11, 0, 11);
    public static ScrollViewer Scroll(UIElement child) => new() { Content = child, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    public static Button MenuButton(string label, Func<IEnumerable<(string Label, Action Action)>> options, double max = 200, string icon = "") =>
        MenuButton(label, () => PressMenu.Items(options()), max, icon);

    public static Button MenuButton(string label, Func<IEnumerable<PressMenu.Item>> options, double max = 200, string icon = "")
    {
        var button = MenuTrigger(label, max, icon);
        PressMenu.Attach(button, options, label);
        return button;
    }

    public static Button MenuTrigger(string label, double max, string icon)
    {
        var text = Txt(label);
        text.MaxWidth = max;
        var b = Btn(Row(Glyph(icon, 15, "Muted").Pad(0, 0, icon == "" ? 0 : 8, 0), text, Glyph("\uE70D", 10, "Muted").Pad(9, 1, 0, 0)), () => { }, "Field");
        System.Windows.Automation.AutomationProperties.SetName(b, label);
        return b;
    }

    public static Grid Toggle(string label, bool value, Action<bool> set)
    {
        var dot = new Ellipse { Fill = Brushes.White, Width = 15, Height = 15, Margin = new(2, 0, 2, 0), HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = new TranslateTransform() };
        var bg = new Border { Width = 33, Height = 19, CornerRadius = new(11), Child = dot };
        void Refresh(bool animate = true)
        {
            var offset = (TranslateTransform)dot.RenderTransform;
            if (animate) offset.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(value ? 14 : 0, TimeSpan.FromMilliseconds(135)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            else offset.X = value ? 14 : 0;
            bg.Background = B(value ? "Accent" : "Track");
        }
        Refresh(false);
        var b = Btn(bg, () => { value = !value; Refresh(); set(value); });
        b.Padding = new(0);
        System.Windows.Automation.AutomationProperties.SetName(b, label);
        return Pair(Txt(label, 12), b.Pad(7, 0, 0, 0));
    }
    public static StackPanel Range(string label, double min, double max, double value, Action<double> action,
        Func<double, string>? format = null, double step = 0, double? reset = null) =>
        ValueControl.Create(label, min, max, value, action, format, step, reset, out _);
    public static void Fade(UIElement e) => e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(.45, 1, TimeSpan.FromMilliseconds(140)) { FillBehavior = FillBehavior.Stop });
    private static readonly Lazy<BitmapFrame> Brand = new(() =>
    {
        var icon = BitmapDecoder.Create(new Uri("pack://application:,,,/MioStudio;component/MioStudio.ico"),
            BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        return icon.Frames.MaxBy(f => f.PixelWidth)!;
    });
    public static StackPanel Wordmark(double size, double fontSize)
    {
        var logo = new Image { Width = size, Height = size, Source = Brand.Value };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        return Row(logo, Txt("MioStudio", fontSize, "Text", true).Pad(size / 3, 0, 0, 0));
    }
}
