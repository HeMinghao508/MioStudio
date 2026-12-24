using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MioStudio.Core;
using MioStudio.UI;

sealed partial class UiScenarios
{
    async Task CheckLightingAndInspectorAsync()
    {
        Tab("Scene");
        var inspector = Value<ContentControl>("inspector");
        TextBox? BorderInput() => Tree(inspector).OfType<TextBox>().SingleOrDefault(c =>
            Name(c) == "描边颜色");
        Slider? BorderSlider(string name) => Tree(inspector).OfType<Slider>().SingleOrDefault(c =>
            Name(c) == name);
        bool BorderControlsHidden() => BorderInput() == null && BorderSlider("描边粗细") == null &&
            BorderSlider("描边不透明度") == null;
        var plainScene = Project().Scene;
        CheckThat(plainScene is { Border: false, BorderColor: "#67676B", BorderWidth: 1.5f, BorderOpacity: 1 }
            && BorderControlsHidden(), "Legacy projects have the default border settings and hide their controls");
        Toggle("描边");
        var color = BorderInput()!;
        CheckThat(color.Text == "#67676B" && !Tree(inspector).OfType<AngleDial>().Any(),
            "The canvas border has a color input independent of physical lighting");
        var thickness = BorderSlider("描边粗细")!;
        var opacity = BorderSlider("描边不透明度")!;
        CheckThat(thickness is { Minimum: .5, Maximum: 12, Value: 1.5 } &&
            opacity is { Minimum: 0, Maximum: 1, Value: 1 }, "Border sliders expose their full ranges and defaults");
        await Save("CanvasBorder", inspector);
        color.Text = "#124";
        CheckThat(Project().Scene.BorderColor == "#67676B", "Partial hex input leaves the border unchanged");
        color.Text = "4983bc";
        CheckThat(Project().Scene.BorderColor == "#4983BC", "Bare lowercase hex is normalized");
        color.Text = "#4983BC";
        CheckThat(Project().Scene == (plainScene with { Border = true, BorderColor = "#4983BC" }),
            "Custom canvas border color applies immediately without changing other scene settings");
        thickness.Value = 4.5;
        opacity.Value = .5;
        CheckThat(Project().Scene is { BorderWidth: 4.5f, BorderOpacity: .5f }, "Both border sliders apply live");
        Toggle("描边");
        CheckThat(Project().Scene is { Border: false, BorderColor: "#4983BC", BorderWidth: 4.5f, BorderOpacity: .5f }
            && BorderControlsHidden(), "Disabling the border hides controls and retains all values");
        Toggle("描边");
        CheckThat(BorderInput()?.Text == "#4983BC" && BorderSlider("描边粗细")?.Value == 4.5 &&
            BorderSlider("描边不透明度")?.Value == .5, "Reopening the border restores color, thickness and opacity");
        Toggle("物理阴影");
        await Task.Delay(250);
        window.UpdateLayout();
        var lighting = Tree(inspector).OfType<System.Windows.Controls.Primitives.RangeBase>()
            .Where(c => !string.IsNullOrEmpty(Name(c)))
            .ToDictionary(c => Name(c));
        var dial = lighting["光源角度"];
        CheckThat(dial is not Slider && dial.ActualWidth == dial.ActualHeight && dial.ActualWidth > 60,
            "Canvas light is a circular control");
        var rotate = dial.GetType().GetMethod("Rotate", Flags)!;
        foreach (var (position, angle) in new[] { (new Point(40, 5), 0), (new Point(75, 40), 90),
            (new Point(40, 75), 180), (new Point(5, 40), 270), (new Point(8, 8), 315) })
        {
            rotate.Invoke(dial, [position]);
            CheckThat(Project().Scene.LightAngle == angle, $"Light dial {angle} degrees");
        }
        lighting["投影长度"].Value = 177;
        CheckThat(Project().Scene is { PhysicalShadow: true, LightAngle: 315, ShadowLength: 177,
            Border: true, BorderColor: "#4983BC", BorderWidth: 4.5f, BorderOpacity: .5f },
            "Live light angle and length leave the canvas border untouched");
        var row = (Grid)((StackPanel)((Grid)dial.Parent).Parent).Parent;
        await Task.Delay(100);
        var viewer = Tree(inspector).OfType<ScrollViewer>().First();
        var origin = row.TranslatePoint(new Point(), viewer);
        CheckThat(origin.Y >= -1 && origin.Y + row.ActualHeight <= viewer.ActualHeight + 1,
            "Physical controls are visible in a short window");
        foreach (int width in new[] { 230, 360 })
        {
            row.Width = width;
            row.Measure(new Size(width, double.PositiveInfinity));
            row.Arrange(new Rect(0, 0, width, row.DesiredSize.Height));
            var bmp = new RenderTargetBitmap(width, (int)Math.Ceiling(row.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bmp.Render(row);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using var output = File.Create(Path.Combine(folder, $"Lighting-{width}.png"));
            png.Save(output);
        }
        row.ClearValue(FrameworkElement.WidthProperty);
        await Save("Lighting");
        Toggle("选择描边颜色");
        await Save("BorderPicker", inspector);
        CheckThat(Tree(inspector).OfType<Grid>().Count(g => g.IsVisible && g.Cursor == Cursors.Cross) == 2,
            "Canvas border swatch opens a color plane and hue strip");
        var hue = Tree(inspector).OfType<Grid>().Single(g => g.IsVisible && g.Cursor == Cursors.Cross && g.Height == 14);
        var marker = hue.Children.OfType<Border>().Single(b => b.RenderTransform is TranslateTransform);
        CheckThat(marker.Width > marker.Height && marker.CornerRadius.TopLeft == marker.Height / 2,
            "The hue strip uses a capsule marker");
        var hex = BorderInput()!;
        var priorColor = hex.Text;
        hue.BringIntoView();
        foreach (var end in new[] { "#FF0000", "#FF0001" })
        {
            hex.Text = end;
            window.UpdateLayout();
            foreach (double x in new[] { 3, marker.Width / 2, marker.Width - 3 })
            {
                var point = marker.TranslatePoint(new Point(x, marker.Height / 2), window);
                CheckThat(window.InputHitTest(point) is DependencyObject hit && (hit == hue || hue.IsAncestorOf(hit)),
                    $"Hue handle is reachable across its width at {end}");
            }
        }
        hex.Text = priorColor;
        Toggle("选择描边颜色");
        Tab("Settings");
        var blur = Tree(inspector).OfType<Slider>().Single(c =>
            Name(c) == "镜头运动模糊");
        CheckThat(blur.Maximum == 5 && blur.Value == 2, "Extended camera blur range with original default");
        blur.Value = blur.Maximum;
        CheckThat(Project().Camera.Blur == 5, "Camera blur slider applies 5x");
        Tab("Cursor");
        window.UpdateLayout();
        var panelScroll = Tree(inspector).OfType<ScrollViewer>().Single();
        var fields = (StackPanel)panelScroll.Content;
        var bar = (ScrollBar)panelScroll.Template
            .FindName("PART_VerticalScrollBar", panelScroll);
        var expander = Buttons(fields).Single(b =>
            Name(b) == "点击效果");
        panelScroll.Height = Math.Ceiling(panelScroll.ExtentHeight) + 24;
        window.UpdateLayout();
        var sizes = new HashSet<(double Viewport, double Panel, double Left, double Width)>();
        void SampleLayout(object? sender, EventArgs args) => sizes.Add((panelScroll.ViewportWidth,
            fields.ActualWidth, expander.TranslatePoint(new Point(), panelScroll).X, expander.ActualWidth));
        SampleLayout(null, EventArgs.Empty);
        panelScroll.LayoutUpdated += SampleLayout;
        CheckThat(!bar.IsVisible, "Folded inspector fits without a scrollbar");
        foreach (string section in new[] { "点击效果", "移动效果" })
        {
            Toggle(section);
            await Task.Delay(350);
            window.UpdateLayout();
            CheckThat(bar.IsVisible && panelScroll.ScrollableHeight > 0 &&
                bar.TranslatePoint(new Point(), panelScroll).X >= fields.ActualWidth + fields.Margin.Left,
                $"{section} shows the scrollbar over the right inset");
            panelScroll.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
                { RoutedEvent = UIElement.MouseWheelEvent });
            window.UpdateLayout();
            CheckThat(panelScroll.VerticalOffset > 0 && Math.Abs(bar.Value - panelScroll.VerticalOffset) < .01,
                "Wheel scroll and thumb stay synchronized");
            if (section == "点击效果") await Save("InspectorScroll", inspector);
            var beforeDrag = panelScroll.VerticalOffset;
            var thumb = ((Track)bar.Template.FindName("PART_Track", bar)).Thumb;
            thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            thumb.RaiseEvent(new DragDeltaEventArgs(0, -12) { RoutedEvent = Thumb.DragDeltaEvent });
            thumb.RaiseEvent(new DragCompletedEventArgs(0, -12, false) { RoutedEvent = Thumb.DragCompletedEvent });
            window.UpdateLayout();
            CheckThat(panelScroll.VerticalOffset < beforeDrag, "Dragging the overlay thumb scrolls the content");
            Toggle(section);
            await Task.Delay(350);
            window.UpdateLayout();
            CheckThat(!bar.IsVisible && panelScroll.VerticalOffset == 0, "Folding hides the thumb and clamps the offset");
        }
        panelScroll.LayoutUpdated -= SampleLayout;
        CheckThat(sizes.Count == 1, $"Inspector widths and horizontal positions remain fixed across layout passes {string.Join(", ", sizes)}");
        var history = Value<History>("history");
        while (history.CanUndo) history.Undo();
    }
}
