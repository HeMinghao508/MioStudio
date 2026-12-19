using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Controls;
using MioStudio.Core;
using MioStudio.UI;

sealed partial class UiScenarios
{
    async Task CheckMarkStylesAsync()
    {
        AnnotationGeometryTests.Run();
        // Drag detection measures motion in on-screen pixels. Wait until
        // the first preview frame has given the image a measurable area.
        var stage = Value<Image>("screen");
        for (int i = 0; i < 100 && stage.Source == null; i++) await Task.Delay(50);
        window.UpdateLayout();
        CheckThat(stage.Source != null && stage.ActualWidth > 0 && stage.ActualHeight > 0, "Mark preview is ready");
        var startProject = Project();
        var markPanel = Value<ContentControl>("inspector");
        var host = System.Windows.Documents.AdornerLayer.GetAdornerLayer((FrameworkElement)window.Content)!;
        PressMenu? Active() => host.GetAdorners((FrameworkElement)window.Content)?.OfType<PressMenu>()
            .SingleOrDefault(m => m.IsHitTestVisible);
        Button Slot(int n) => Buttons(markPanel).Single(b => Name(b) == $"标注样式 {n}");
        void Adjust(string label, double value) => Tree(markPanel).OfType<Slider>().Single(s => Name(s) == label).Value = value;
        Annotation DrawMark(string kind)
        {
            int count = Project().Annotations.Length;
            var from = new Point(.2 + .03 * count, .27);
            Run("AddMark", kind);
            Run("BeginCanvas", from, false);
            Run("EndCanvas", kind == "text" ? from : new Point(.66, .58));
            CheckThat(Project().Annotations.Length == count + 1 && Project().Annotations[^1].Kind == kind, "Draw " + kind);
            return Project().Annotations[^1];
        }
        void DoubleClick(int slot)
        {
            window.UpdateLayout();
            var button = Slot(slot);
            var point = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), window);
            if (window.InputHitTest(point) is not UIElement target || !(button == target || button.IsAncestorOf(target)))
                throw new Exception("Cannot hit the selected style");
            // Route the second press through WPF's double-click recognizer and
            // the button template, without injecting input into the desktop.
            var press = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = UIElement.PreviewMouseDownEvent };
            typeof(MouseButtonEventArgs).GetProperty(nameof(press.ClickCount))!.SetValue(press, 2);
            target.RaiseEvent(press);
        }
        bool Stored(int slot, AnnotationLook? expected) =>
            Kit.Prefs.AnnotationStyles.GetValueOrDefault(slot) == expected &&
            ProjectStore.LoadPreferences().AnnotationStyles.GetValueOrDefault(slot) == expected;
        void SlotMenu(int slot, string? command = null, bool left = false)
        {
            window.UpdateLayout();
            var anchor = Slot(slot);
            string[] actions = Kit.Prefs.AnnotationStyles.ContainsKey(slot) ? ["应用", "覆盖", "清空"] : ["保存"];
            if (left) Hit(anchor);
            else anchor.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right)
                { RoutedEvent = UIElement.PreviewMouseRightButtonDownEvent });
            var menu = Active() ?? throw new Exception($"Missing menu for annotation slot {slot}");
            var rows = Buttons(VisualTreeHelper.GetChild(menu, 0)).Where(b => b.Tag is int).ToArray();
            CheckThat(rows.Length == actions.Length && rows.Zip(actions).All(pair => Name(pair.First).Contains(pair.Second)),
                $"Slot {slot} offers {string.Join(", ", actions)}");
            if (command == null)
                window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, Key.Escape)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            else
            {
                var row = rows[Array.IndexOf(actions, command)];
                menu.ReleaseAt(row.TranslatePoint(new Point(row.ActualWidth / 2, row.ActualHeight / 2), menu), true);
            }
            CheckThat(Active() == null, $"Slot menu closed after {command ?? "Escape"}");
        }

        var plainArrow = DrawMark("arrow");
        SlotMenu(2, left: true);
        SlotMenu(2);
        CheckThat(Stored(2, null) && Project().Annotations.Single() == plainArrow, "Empty slot menus never save implicitly");
        Adjust("线宽", 9);
        Adjust("发光", .73);
        Adjust("阴影", .6);
        Adjust("阴影柔和度", 11.5);
        Adjust("阴影距离", 18);
        Hit(Buttons(markPanel).Single(b => b.Content is Border swatch && swatch.Background == Kit.B("#649DFF")));
        Toggle("入场与退场动画");
        var styled = Project().Annotations.Single();
        var arrowLook = AnnotationLook.Take(styled);
        CheckThat(styled is { Size: 9, Glow: .73f, Shadow: .6f, ShadowSoftness: 11.5f, ShadowDistance: 18, Color: "#649DFF", Animate: false } &&
            AnnotationLook.Take(DrawMark("arrow")) == arrowLook, "A new arrow inherits the adjusted controls before any manual save");
        SlotMenu(2, "保存");
        CheckThat(Stored(2, arrowLook), "Only the save command persists the selected arrow style");
        await Save("MarkStyles", markPanel);

        Adjust("线宽", 4);
        Adjust("发光", .34);
        Adjust("阴影柔和度", 0);
        Adjust("阴影距离", 0);
        var beforeApply = Project();
        SlotMenu(2);
        CheckThat(Stored(2, arrowLook) && Project() == beforeApply, "Right-click then Escape neither overwrites nor applies");
        using (var locked = File.OpenRead(Path.Combine(ProjectStore.Home, "settings.json")))
            SlotMenu(2, "覆盖");
        CheckThat(Stored(2, arrowLook) && Tree(markPanel).OfType<TextBlock>().Any(t => t.Text.Contains("重试")),
            "A failed overwrite preserves both copies and offers a retry");
        DoubleClick(2);
        CheckThat(Project().Annotations[^1] == (beforeApply.Annotations[^1] with
            { Size = 9, Glow = .73f, ShadowSoftness = 11.5f, ShadowDistance = 18 }),
            "Double-click restores the saved stroke and shadow without moving or retiming the arrow");
        Run("Travel", false);
        CheckThat(Project() == beforeApply, "One undo reverses the entire slot application");
        Run("Travel", true);
        CheckThat(AnnotationLook.Take(DrawMark("arrow")) == arrowLook, "Applying a slot updates the next arrow's defaults");

        DrawMark("text");
        Adjust("字号", 85);
        Adjust("发光", .12);
        var textMark = Project().Annotations[^1];
        DoubleClick(2);
        CheckThat(Project().Annotations[^1] == (textMark with
            { Glow = .73f, Shadow = .6f, ShadowSoftness = 11.5f, ShadowDistance = 18, Color = "#649DFF", Animate = false }),
            "An arrow style preserves the text, font size, geometry and interval");
        SlotMenu(3, "保存");
        Adjust("字号", 36);
        DoubleClick(3);
        CheckThat(Project().Annotations[^1].Size == 85, "A text style restores the saved font size");
        DrawMark("line");
        Adjust("线宽", 6);
        Adjust("发光", .11);
        var lineMark = Project().Annotations[^1];
        SlotMenu(3, "应用");
        CheckThat(Project().Annotations[^1] == (lineMark with
            { Glow = .73f, Shadow = .6f, ShadowSoftness = 11.5f, ShadowDistance = 18, Color = "#649DFF", Animate = false }),
            "A text style preserves the line width and endpoints");
        SlotMenu(3, "覆盖");
        CheckThat(Stored(3, AnnotationLook.Take(Project().Annotations[^1])), "Explicit overwrite replaces the saved text style");
        SlotMenu(3, "清空");
        CheckThat(Stored(3, null) && Stored(2, arrowLook), "Clearing one slot keeps its neighbors");
        var firstBox = DrawMark("rect");
        Adjust("线宽", 5);
        Toggle("圆角");
        Run("AddMark", "rect");
        Run("BeginCanvas", new Point(.35, .52), false);
        Run("EndCanvas", new Point(.35, .52));
        var nextBox = Project().Annotations[^1];
        CheckThat(nextBox is { Size: 5, Rounded: true } && nextBox.Width == firstBox.Width &&
            nextBox.Height == firstBox.Height && nextBox.X != firstBox.X, "Click placement restores the previous box size at a new position");
        var dragged = DrawMark("rect");
        CheckThat(dragged.Width != firstBox.Width && dragged.Size == 5, "Dragging sets fresh bounds with the same stroke");
        CheckThat(DrawMark("ellipse") is { Size: Annotation.DefaultStroke, Glow: Annotation.DefaultGlow },
            "Untouched tools still use their original defaults");
        var markPrefs = Kit.Prefs;
        var originalTools = markPrefs.DrawingTools;
        markPrefs.DrawingTools = [];
        var demo = new Annotation(0, 2, "rect", Width: .4f, Height: .3f);
        Run("Commit", Project() with { Annotations = [demo], Zooms = [] }, null!, true);
        Run("Reveal", Lane.Mark, 0);
        window.UpdateLayout();
        var corner = new Point(.7, .35);
        var outward = new Point(.81, .24);
        Run("BeginCanvas", corner, false);
        Run("DragCanvas", outward);
        var resized = Value<Annotation>("draft");
        bool FixedCorner(Annotation m) => Math.Abs(m.X - m.Width / 2 - .3) < 1e-6 &&
            Math.Abs(m.Y + m.Height / 2 - .65) < 1e-6;
        CheckThat(FixedCorner(resized) && Math.Abs(resized.Width - .51) < 1e-6 &&
            Math.Abs(resized.Height - .41) < 1e-6 && Project().Annotations[0] == demo,
            "Preview top right drag keeps bottom left fixed until commit");
        Run("ConstrainDrawing", true);
        var lockedBox = Value<Annotation>("draft");
        CheckThat(FixedCorner(lockedBox) && Math.Abs(lockedBox.Width / lockedBox.Height - 4d / 3) < 1e-6,
            "Shift during a resize keeps the same anchor");
        Run("ConstrainDrawing", false);
        Run("EndCanvas", outward);
        CheckThat(Project().Annotations.Single() == resized, "Release commits the displayed bounds");
        await Save("MarkHandles", stage);
        Run("Travel", false);
        CheckThat(Project().Annotations.Single() == demo, "One undo restores position and size");
        Run("Reveal", Lane.Mark, 0);
        Run("BeginCanvas", new Point(.3, .5), false);
        Run("DragCanvas", new Point(.18, .4));
        var leftEdge = Value<Annotation>("draft");
        CheckThat(Math.Abs(leftEdge.X + leftEdge.Width / 2 - .7) < 1e-6 && leftEdge.Height == demo.Height &&
            leftEdge.Y == demo.Y, "Dragging the left edge ignores vertical motion");
        Run("CancelCanvas");
        CheckThat(Project().Annotations.Single() == demo, "Cancel discards the resize");
        var above = demo with { Kind = "ellipse", X = .7f, Y = .35f };
        Run("Commit", Project() with
        {
            Annotations = [demo, above], Zooms = [new ZoomClip(0, 3, 1.5f, Follow: false, Transition: .1f)]
        }, null!, true);
        Run("Reveal", Lane.Mark, 0);
        var pose = new MioStudio.Rendering.Camera().At(Project(), Value<double>("time"),
            (int)stage.Source!.Width, (int)stage.Source.Height);
        var projected = pose.ToScreen(new(.7f, .35f));
        var grab = new Point(projected.X - 3 / stage.ActualWidth, projected.Y + 3 / stage.ActualHeight);
        Run("BeginCanvas", grab, false);
        Run("EndCanvas", grab + new Vector(.05 * pose.Scale, -.04 * pose.Scale));
        var result = Project().Annotations[0];
        CheckThat(pose.Scale > 1.1 && FixedCorner(result) && Math.Abs(result.Width - .45) < 1e-6 &&
            Math.Abs(result.Height - .34) < 1e-6 && Project().Annotations[1] == above,
            "Zoomed selection handles retain the grab offset and take priority over other marks");
        TextBox ColorInput() => Tree(markPanel).OfType<TextBox>().Single(t => Name(t) == "标注颜色");
        foreach (var kind in new[] { "rect", "arrow", "text", "line", "dashed", "ellipse" })
        {
            var sample = demo with { Kind = kind, Size = kind == "text" ? 56 : 2, Text = "MioStudio" };
            Run("Commit", Project() with { Annotations = [sample] }, null!, true);
            Run("Reveal", Lane.Mark, 0);
            var input = ColorInput();
            input.Text = "nothex";
            CheckThat(Project().Annotations[0] == sample, $"Ignore incomplete {kind} color");
            input.Text = "35a0c2";
            CheckThat(Project().Annotations[0] == (sample with { Color = "#35A0C2" }), $"Custom {kind} color");
            if (kind != "ellipse") continue;
            Hit(Buttons(markPanel).Single(b => Name(b) == "选择标注颜色"));
            await Save("CustomColor", markPanel);
            SlotMenu(4, "保存");
            input = ColorInput();
            Hit(Buttons(markPanel).Single(b => Name(b) == "#649DFF"));
            CheckThat(input.Text == "#649DFF" && Project().Annotations[0].Color == input.Text,
                "Quick color keeps hex and preview in sync");
            DoubleClick(4);
            CheckThat(Project().Annotations[0].Color == "#35A0C2", "Custom color survives a style slot");
        }
        originalTools["ellipse"] = markPrefs.DrawingTools["ellipse"];
        markPrefs.DrawingTools = originalTools;
        while (Value<History>("history").CanUndo) Run("Travel", false);
        CheckThat(Project() == startProject, "The test tour is unchanged");
        window.Close();
        var defaults = ProjectStore.LoadPreferences().DrawingTools;
        CheckThat(defaults["rect"].Look is { Rounded: true, Stroke: 5 } && defaults["text"].Look.FontSize == 85 &&
            defaults["arrow"].Look == arrowLook, "Closing and reloading retains separate tool defaults");
        CheckThat(defaults["ellipse"].Look.Color == "#35A0C2", "Closing and reloading retains the custom color");
    }
}
