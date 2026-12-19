using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using MioStudio.Core;
using MioStudio.UI;

sealed partial class UiScenarios
{
    async Task CheckLayersAndCropAsync()
    {
        // Inspect the clip rims and multiple simultaneous effects in a real editor layout.
        Kit.Prefs.TimelineHeight = 307;
        window.Height = 976;
        var accent = new Annotation(0, 4.65, "rect", X: .792f, Y: .094f, Width: .068f, Height: .056f,
            Size: 4, Color: "#FF6275") { Glow = .75f, Shadow = .8f, Rounded = true };
        Run("Commit", Project() with { Annotations = [
            accent,
            accent with { Kind = "arrow", End = 3.45, X = .748f, Y = .18f, Width = .077f, Height = .092f, Size = 6 },
            accent with { Kind = "ellipse", End = 2.25, X = .4f, Y = .095f, Width = .045f, Height = .072f, Color = "#6E61FF" },
            accent with { Kind = "line", End = 3.9, X = .333f, Y = .527f, Width = .126f, Height = .004f, Size = 6, Color = "#FFCE53" }
        ] }, null!, true);
        Run("Reveal", Lane.Mark, 1);
        var lanes = Value<FrameworkElement>("timeline");
        for (int i = 0; i < 40 && ((Array)lanes.GetType().GetProperty("Frames")!.GetValue(lanes)!).Length == 0; i++)
            await Task.Delay(100);
        await Save("Layers");
        await Save("Timeline", (FrameworkElement)lanes.Parent);
        var originalCanvas = Project();
        Tab("Scene");
        var scene = Value<ContentControl>("inspector");
        var padding = Tree(scene).OfType<Slider>().Single(s => Name(s) == "留白");
        padding.Value = .16;
        padding.Value = .24;
        var padded = Project();
        double scale = padded.FittedVideo(padded.Aspect, 1).Width / originalCanvas.FittedVideo(originalCanvas.Aspect, 1).Width;
        CheckThat(scale < 1 && originalCanvas.Annotations.Zip(padded.Annotations).All(pair =>
            Math.Abs(pair.Second.X - .5 - (pair.First.X - .5) * scale) < 1e-6 &&
            Math.Abs(pair.Second.Y - .5 - (pair.First.Y - .5) * scale) < 1e-6 &&
            Math.Abs(pair.Second.Width - pair.First.Width * scale) < 1e-6 &&
            Math.Abs(pair.Second.Height - pair.First.Height * scale) < 1e-6),
            "The padding slider keeps all four shapes on their video targets");
        await Save("PaddedMarks");
        Hit(Buttons(scene).Single(b => Equals(b.Content, "重置")));
        CheckThat(Project().Scene.Padding == new SceneStyle().Padding &&
            Project().Annotations.SequenceEqual(new StylePreset(Scene: new()).Apply(originalCanvas).Annotations),
            "Reset reframes annotations with the scene");
        Run("Travel", false);
        CheckThat(Project() == padded, "Undoing reset restores the padded annotations");
        Run("Travel", false);
        CheckThat(Project() == originalCanvas, "One undo restores the whole padding drag");
        Run("SetAspect", 9d / 16);
        var portrait = Project();
        CheckThat(portrait.Aspect == 9d / 16 && portrait.Annotations.Zip(originalCanvas.Annotations).All(pair =>
            Math.Abs(pair.First.Width * portrait.Aspect / pair.First.Height -
                     pair.Second.Width * originalCanvas.Aspect / pair.Second.Height) < .00001),
            "Aspect menu preserves annotation proportions");
        await Save("PortraitMarks");
        CropGeometryTests.Run();
        async Task<(Window, CropCanvas)> OpenCrop()
        {
            var popup = Dialog("CropDialog");
            var editor = Tree(popup).OfType<CropCanvas>().Single();
            for (int i = 0; i < 100 && !editor.Ready; i++) await Task.Delay(50);
            CheckThat(editor.Ready && Math.Abs(editor.View.Width / editor.View.Height -
                (double)portrait.Width / portrait.Height) < .00001, "Crop dialog loads the raw video, independent of canvas aspect");
            return (popup, editor);
        }
        var (cropWindow, crop) = await OpenCrop();
        Button CropCommand(string name) => Buttons(cropWindow).Single(b => Equals(b.Content, name));
        void DragCrop(Point from, Point to)
        {
            if (!crop.Begin(from)) throw new Exception("No crop handle");
            crop.Drag(to);
            crop.End();
        }
        var full = crop.View;
        var center = new Point(full.Left + full.Width / 2, full.Top + full.Height / 2);
        CheckThat(crop.Hit(full.TopLeft) == BoxHandle.TopLeft && crop.Hit(full.BottomRight) == BoxHandle.BottomRight &&
            crop.Hit(new Point(center.X, full.Top)) == BoxHandle.Top && crop.Hit(center) == BoxHandle.Move,
            "Crop handles and interior use the displayed frame");
        var right = new Point(full.Right, center.Y);
        DragCrop(right, right - new Vector(full.Width * .2, 0));
        CheckThat(Math.Abs(crop.Selection.Width / portrait.Width - .8) < .00001 && crop.Selection.Height == portrait.Height,
            "Free edge resizing maps to source pixels");
        var ratio = Buttons(cropWindow).Single(b => Name(b) == "自由比例");
        Hit(ratio);
        Press(cropWindow, Key.Home);
        for (int i = 0; i < 5; i++) Press(cropWindow, Key.Down);
        Press(cropWindow, Key.Enter);
        CheckThat(crop.Aspect == 1 && crop.Selection.Width == crop.Selection.Height, "Ratio menu locks a square");
        var squareCrop = crop.Selection;
        crop.Begin(center);
        crop.Drag(center + new Vector(40, 10));
        Press(cropWindow, Key.Escape);
        CheckThat(cropWindow.IsVisible && squareCrop == crop.Selection, "Escape rolls back the active drag");
        DragCrop(center, center + new Vector(full.Width * .14, 0));
        await Save("Crop", cropWindow);
        CheckThat(crop.Selection.Left > squareCrop.Left && Project() == portrait, "Crop draft stays local until confirmed");
        Hit(CropCommand("确认"));
        var lockedCrop = Project();
        (cropWindow, crop) = await OpenCrop();
        CheckThat(lockedCrop.Scene.CropAspect == 1 && crop.Aspect == 1 &&
            Buttons(cropWindow).Any(b => Tree(b).OfType<TextBlock>().Any(t => t.Text == "1:1")),
            "Reopening the crop editor restores the square lock and its menu label");
        Hit(CropCommand("重置"));
        CheckThat(crop.Selection == new Rect(0, 0, portrait.Width, portrait.Height) && crop.Aspect == 0, "Reset restores free full-frame selection");
        DragCrop(full.TopLeft, full.TopLeft + new Vector(.71 * full.Width, .66 * full.Height));
        Hit(CropCommand("确认"));
        var applied = Project();
        CheckThat(!cropWindow.IsVisible && applied.Scene.CropAspect == null && applied.Scene.CropLeft > .7 && applied.Scene.CropTop > .65 &&
            applied with { Scene = portrait.Scene } == portrait && applied.Aspect == portrait.Aspect,
            "Apply changes only the source crop and preserves the portrait canvas and marks");
        (cropWindow, crop) = await OpenCrop();
        CheckThat(Math.Abs(crop.Selection.Left / portrait.Width - .71) < .00001, "Reopening restores an off-center crop");
        Hit(CropCommand("重置"));
        Hit(CropCommand("取消"));
        CheckThat(Project() == applied && !cropWindow.IsVisible, "Cancel discards the reset");
        Run("Travel", false);
        CheckThat(Project() == lockedCrop, "One undo restores the previously locked crop");
        Run("Travel", false);
        CheckThat(Project() == portrait, "A second undo reverses the first confirmed crop");
        Run("Travel", false);
        CheckThat(Project().Annotations == originalCanvas.Annotations && Project().Aspect == originalCanvas.Aspect,
            "One undo restores canvas and marks");
        Run("Reveal", Lane.Zoom, 0);
        await Save("ZoomSelected", (FrameworkElement)lanes.Parent);
        Run("Travel",false);
    }
}
