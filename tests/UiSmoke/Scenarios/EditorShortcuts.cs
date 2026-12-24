using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using MioStudio.Core;
using MioStudio.UI;

sealed partial class UiScenarios
{
    async Task CheckShortcutsAndPreviewMenuAsync()
    {
        window.UpdateLayout();
        var keys = Dialog("ShortcutDialog");
        Button Binding(string name) => Buttons(keys).Single(b => Name(b) == name);
        Button Command(string name) => Buttons(keys).Single(b => Equals(b.Content, name));
        Hit(Binding("分割"));
        Press(keys, Key.A);
        CheckThat(Equals(Binding("分割").Content, "等待按键…"), "Conflicting key does not replace arrow");
        Press(keys, Key.K);
        Hit(Binding("文字"));
        Press(keys, Key.T);
        keys.UpdateLayout();
        var keyView = (FrameworkElement)keys.Content;
        var keyBitmap = new RenderTargetBitmap((int)keyView.ActualWidth, (int)keyView.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        keyBitmap.Render(keyView);
        var keyPng = new PngBitmapEncoder();
        keyPng.Frames.Add(BitmapFrame.Create(keyBitmap));
        using (var output = File.Create(Path.Combine(folder,"Keys.png"))) keyPng.Save(output);
        Hit(Command("保存"));
        CheckThat(ProjectStore.LoadPreferences().EditorShortcuts["Split"] == "K", "Binding saved");
        keys = Dialog("ShortcutDialog");
        Hit(Command("全部恢复默认"));
        Hit(Command("取消"));
        Press(window, Key.T);
        CheckThat(Value<string>("drawTool") == "text", "Custom text shortcut armed without saving a cancelled reset");
        bool ToolList() => Buttons(Value<ContentControl>("inspector")).Any(b => b.Content is TextBlock { Text:"箭头" });
        Run("BeginCanvas",new Point(.48,.38),false);
        Run("EndCanvas",new Point(.48,.38));
        CheckThat(!ToolList() && Project().Annotations.Single().Kind == "text", "Selected text hides the palette");
        await Save("TextMark");
        Run("Seek", 1.0, true);
        if (Keyboard.FocusedElement is TextBox)
        {
            Press(window, Key.K);
            CheckThat(Project().Annotations.Length == 1 && Project().Clips.Length == 1, "Typing in a text field never splits a clip");
        }
        Run("Travel",false);
        Tab("Mark");
        CheckThat(ToolList() && !Buttons(Value<ContentControl>("inspector")).Any(b => b.Content is TextBlock { Text:"放大镜" }),
            "Idle palette without legacy lens");
        Run("AddMark", "magnify");
        CheckThat(Value<string?>("drawTool") == null, "Legacy lens cannot be created");
        var beforeMenu = Project();
        var previewImage = Value<Image>("screen");
        var shell = (FrameworkElement)window.Content;
        var adorners = System.Windows.Documents.AdornerLayer.GetAdornerLayer(shell)!;
        PressMenu? ActiveMenu() => adorners.GetAdorners(shell)?.OfType<PressMenu>().SingleOrDefault(m => m.IsHitTestVisible);
        string[] PreviewActions()
        {
            var rightClick = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right)
                { RoutedEvent = UIElement.PreviewMouseRightButtonDownEvent };
            previewImage.RaiseEvent(rightClick);
            var opened = ActiveMenu();
            CheckThat(rightClick.Handled && opened != null, "Right-clicking the preview opens a tool menu");
            return Buttons(VisualTreeHelper.GetChild(opened!, 0))
                .Select(b => Name(b)).ToArray();
        }
        void ChooseMark(string kind)
        {
            int index = Array.IndexOf(PreviewActions(), Kit.MarkName(kind));
            CheckThat(index >= 0, $"Preview menu offers {kind}");
            Press(window, Key.Home);
            for (int i = 0; i < index; i++) Press(window, Key.Down);
            Press(window, Key.Enter);
            CheckThat(ActiveMenu() == null, "Picking a preview tool closes the menu");
        }
        string[] kinds = ["text", "arrow", "line", "rect", "ellipse", "dashed", "blur", "spotlight", "loupe"];
        CheckThat(PreviewActions().Order().SequenceEqual(kinds.Select(Kit.MarkName).Order()),
            "Preview menu contains exactly all nine supported annotation tools");
        Press(window, Key.Escape);
        CheckThat(ActiveMenu() == null && Project() == beforeMenu && Value<string?>("drawTool") == null,
            "Escape dismisses the preview menu without choosing a tool");
        Press(previewImage, Key.Apps);
        var toolsMenu = ActiveMenu()!;
        var toolPanel = VisualTreeHelper.GetChild(toolsMenu, 0);
        var arrowButton = Buttons(toolPanel).Single(b => Name(b) == "箭头");
        CheckThat(Tree(toolPanel).OfType<TextBlock>().Any(t => t.Text == "T"), "Preview menu follows the custom text shortcut");
        Press(window, Key.Down);
        await Save("PreviewMenu");
        toolsMenu.ReleaseAt(arrowButton.TranslatePoint(new Point(12, arrowButton.ActualHeight / 2), toolsMenu), true);
        CheckThat(ActiveMenu() == null && Value<string?>("drawTool") == "arrow" && Project() == beforeMenu,
            "Releasing on the icon arms the arrow without inserting anything");
        Press(window, Key.Escape);
        ChooseMark("text");
        CheckThat(Project() == beforeMenu && Value<string?>("drawTool") == "text",
            "Preview text tool waits for canvas placement");
        Run("BeginCanvas", new Point(.46, .52), false);
        Run("EndCanvas", new Point(.46, .52));
        CheckThat(Project().Annotations is [{ Kind: "text" }], "Canvas click places one menu-selected text annotation");
        Run("Travel", false);
        ChooseMark("loupe");
        CheckThat(Project().Annotations is [{ Kind: "loupe", Loupe.Zoom: 2, Loupe.Follow: false }]
            && Value<string?>("drawTool") == null && Slots() == 0, "New glass loupe starts pinned with no color palette");
        var insertedLens = Project();
        window.UpdateLayout();
        Slider SliderFor(string name) => Tree(Value<ContentControl>("inspector")).OfType<Slider>().Single(s => Name(s) == name);
        SliderFor("放大倍率").Value = 3;
        SliderFor("直径").Value = .42;
        SliderFor("边缘折射").Value = .6;
        Toggle("跟随光标");
        var adjusted = Project().Annotations.Single();
        CheckThat(adjusted.Glass is { Zoom: 3, Refraction: .6f, Follow: true } &&
            Math.Abs(adjusted.Height - adjusted.Width * Project().Aspect) < .00001 &&
            insertedLens.Annotations.Single().Glass.Zoom == 2, "Lens edits preserve circles and the previous snapshot");
        await Save("GlassLoupe");
        for (int change = 0; change < 5; change++) Run("Travel", false);
        CheckThat(Project() == beforeMenu, "Undo restores the project before the glass loupe");
        ChooseMark("spotlight");
        CheckThat(Project().Annotations is [{ Kind: "spotlight", Spot.Follow: true }] && Value<string?>("drawTool") == null,
            "Preview spotlight inserts immediately and follows the cursor");
        Run("Travel", false);
        CheckThat(Project() == beforeMenu && ToolList(), "Undo restores the unmodified tour and idle tool palette");
        foreach (string tool in new[] { "rect", "ellipse", "dashed", "blur" })
        {
            Run("AddMark", tool);
            Run("BeginCanvas",new Point(.73,.7),false);
            Run("DragCanvas",new Point(.51,.59));
            Run("ConstrainDrawing", true);
            var square = Value<Annotation>("draft");
            CheckThat(Math.Abs(square.Width * Project().Aspect - square.Height) < .00001, $"Shift locks {tool} in canvas pixels");
            Run("ConstrainDrawing", false);
            CheckThat(Value<Annotation>("draft").Height != square.Height, "Releasing Shift restores free drawing");
            Run("ConstrainDrawing", true);
            Run("EndCanvas",new Point(.51,.59));
            CheckThat(Project().Annotations.Single() == square, "Final shape keeps constrained preview");
            Run("Travel",false);
        }
        Run("Seek", 4.0, true);
        Press(window, Key.K);
        CheckThat(Project().Clips.Length == 2, "New shortcut splits the timeline");
        Run("Travel",false);
        keys = Dialog("ShortcutDialog");
        Hit(Command("全部恢复默认"));
        Hit(Command("保存"));
        CheckThat(ProjectStore.LoadPreferences().EditorShortcuts.Count == 0, "Reset restored default bindings");
    }
}
