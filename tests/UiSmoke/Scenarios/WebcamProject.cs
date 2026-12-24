using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MioStudio.Core;
using MioStudio.UI;

sealed partial class UiScenarios
{
    async Task CheckWebcamProjectAsync(bool avoidance, bool export)
    {
        var copy = Path.Combine(ProjectStore.Home, "Test recording.mp4");
        Directory.CreateDirectory(ProjectStore.Home);
        var original = Project();
        File.Copy(original.Source, copy);
        var cam = await Task.Run(()=>WebcamDemo.Create(Path.ChangeExtension(copy, ".camera.mp4")));
        var prefs = Kit.Prefs;
        prefs.Theme="dark"; prefs.English=false;
        Kit.SetTheme();
        Run("DrawShell"); Run("Editor");
        await window.OpenAsync(copy,original.Pointer,cam);
        window.WindowState=WindowState.Normal; window.Width=1470;window.Height=936;
        await Task.Delay(480);
        await Save("Webcam");
        var recorded = Project();
        CheckThat(recorded.Scene is { Padding: 0, Border: false } && recorded.Webcam is
            {
                Fixed: null, Size: null, Roundness: .45f, Margin: 35, Mirror: false,
                Outline: { Enabled: true, Width: 1, Color: "#FFFFFF", Opacity: .1f },
                AvoidCursor: true, Shrink: .3f, Blur: 2, PhysicalShadow: true,
                LightAngle: 325, Softness: 1, Shadow: .5f
            } && recorded.Webcam.Keys == cam.Keys && recorded.Webcam.At(3.5) == cam.At(3.5),
            "New recordings use No padding and retain their captured inset movement and size");
        ApplyPreset("无留白");
        CheckThat(Project().Webcam is { Fixed: { X: 0, Y: 1 }, Size: .3f } pinned &&
            pinned.At(3.5) == new WebcamPlacement(0, 1, .3f) && pinned.Keys == cam.Keys && pinned.Path == cam.Path,
            "Manually applying No padding pins the inset without rewriting its recording");
        Run("Travel", false);
        CheckThat(Project() == recorded, "Undo restores the moving camera");
        // Continue the original controls walkthrough from an unstyled, unmirrored camera.
        Run("CommitAppearance", recorded with { Webcam = cam }, null!);
        Toggle("右上");
        CheckThat(Project().Webcam?.Fixed is {X:1,Y:0},"pin camera to corner");
        Run("Travel",false);
        Run("Seek",0d,true);
        Run("BeginCanvas",new Point(.1,.8),false);
        Run("EndCanvas",new Point(.43,.56));
        CheckThat(Project().Webcam?.Fixed is {X:>0 and <1,Y:>0 and <1},"drag camera freely");
        Run("Travel",false);
        Toggle("显示摄像头");
        CheckThat(Project().Webcam is {Visible:false,Fixed:null},"hide camera without losing track");
        Toggle("显示摄像头");
        var beforeAvoidance = Project();
        CheckThat(beforeAvoidance.Webcam is { AvoidCursor: false }, "Unstyled camera has cursor avoidance off");
        Toggle("智能避让光标");
        var avoiding = Project();
        CheckThat(avoiding.Webcam == (beforeAvoidance.Webcam! with { AvoidCursor = true }),
            "Enabling cursor avoidance leaves the recorded placement unchanged");
        Run("Travel", false);
        CheckThat(Project() == beforeAvoidance, "One undo disables cursor avoidance");
        Run("Travel", true);
        CheckThat(Project() == avoiding, "Redo restores cursor avoidance");
        CheckThat(Project().Webcam!.Outline == FrameBorder.Off, "Unstyled camera has no border");
        Toggle("描边");
        var cameraPanel=(Grid)Value<ContentControl>("inspector").Content;
        var cameraControls=(StackPanel)cameraPanel.Children.OfType<ScrollViewer>().Single().Content;
        window.UpdateLayout();
        var controls=Tree(cameraControls).OfType<RangeBase>()
            .Where(c => !string.IsNullOrEmpty(Name(c)))
            .ToDictionary(slider=>Name(slider));
        CheckThat(controls["光源角度"] is AngleDial cameraDial && cameraDial.ActualWidth > 0 && cameraDial.ActualWidth == cameraDial.ActualHeight,
            "Webcam lighting uses the same circular angle control as the canvas");
        var cameraColor = Tree(cameraControls).OfType<TextBox>().Single(c =>
            Name(c) == "描边颜色");
        CheckThat(cameraColor.Text == "#67676B" && controls["描边粗细"].Value == 1.5 &&
            controls["描边不透明度"].Value == 1, "Webcam and canvas border defaults match");
        cameraColor.Text = "#A7B7CF";
        controls["描边粗细"].Value = 3.5;
        controls["描边不透明度"].Value = .65;
        var webcamBorder = new FrameBorder { Enabled = true, Color = "#A7B7CF", Width = 3.5f, Opacity = .65f };
        CheckThat(Project().Webcam!.Outline == webcamBorder && Project().Scene == avoiding.Scene,
            "Live webcam border changes do not affect the canvas");
        cameraColor.BringIntoView();
        await Save("WebcamBorder", Value<ContentControl>("inspector"));
        controls["小窗圆角"].Value=1;
        controls["小窗大小"].Value=.43;
        controls["小窗边距"].Value=88;
        controls["画面放大时缩小"].Value=.32;
        controls["运动模糊"].Value=1.4;
        controls["阴影强度"].Value=.71;
        controls["光源角度"].Value=242;
        controls["柔和度"].Value=1.25;
        cameraPanel.Children.OfType<ScrollViewer>().Single().ScrollToBottom();
        await Save("WebcamControls",Value<ContentControl>("inspector"));
        CheckThat(Project().Webcam is {Size:.43f,Margin:88,Shrink:.32f,Blur:1.4f,Shadow:.71f,LightAngle:242,Softness:1.25f},
            "live camera and shadow controls");
        Toggle("描边");
        CheckThat(Project().Webcam!.Outline == (webcamBorder with { Enabled = false }), "Hide webcam border without losing its settings");
        Toggle("描边");
        Toggle("水平镜像");
        Toggle("普通阴影");
        CheckThat(Project().Webcam is { Roundness:1, Mirror:true, PhysicalShadow:false },"circle, mirror, ordinary shadow");
        var editedCamera = Project();
        var panel = PresetPanel();
        Tree(panel).OfType<TextBox>().Single(t => Name(t) == "预设名称").Text = "小窗样式";
        ClickPanelButton(panel, PresetControl(panel, "保存"));
        prefs.Styles = ProjectStore.LoadPreferences().Styles;
        CheckThat(prefs.Styles.Values.Single(s => s.Name == "小窗样式").Webcam == editedCamera.Webcam!.Style,
            "Saving a preset from the editor persists all camera controls");
        Run("CommitAppearance", editedCamera with { Webcam = cam with { Visible = false } }, null!);
        ApplyPreset("小窗样式");
        CheckThat(Project().Webcam is { Visible: false } hidden && hidden.Style == editedCamera.Webcam!.Style &&
            hidden.Keys == cam.Keys && hidden.Path == cam.Path, "Reapplying a custom preset preserves camera visibility and media");
        Run("Travel", false);
        Run("Travel", false);
        CheckThat(Project() == editedCamera, "Undo restores the edited camera before the test application");
        var path = Path.ChangeExtension(copy, ".miostudio");
        CheckThat(File.Exists(path) && ProjectStore.Load(path).Pointer.Clicks.Length==original.Pointer.Clicks.Length,"save recording with sidecar and reopen");
        var reopened = ProjectStore.Load(path).Webcam!;
        CheckThat(reopened.Style == recorded.Webcam!.Style && reopened.Path==cam.Path && reopened.Keys.SequenceEqual(cam.Keys),
            "The original saved camera sidecar and placement are untouched before saving edits");
        Run("Seek",3d,true);
        Run("Split");
        CheckThat(Project().Clips.Length == 2 && Project().Webcam is { AvoidCursor: true },
            "Splitting a clip preserves cursor avoidance");
        Run("AddCaption");
        Run("Recover");
        CheckThat(ProjectStore.Load(ProjectStore.Recovery).Captions.Length==1,"autosave");
        Run("Save",false);
        var edited=ProjectStore.Load(path);
        CheckThat(!File.Exists(ProjectStore.Recovery) && edited.Clips.Length==2,"save project");
        CheckThat(edited.Webcam is { AvoidCursor:true,Roundness:1,Mirror:true,PhysicalShadow:false,Size:.43f,Margin:88,Shrink:.32f,Blur:1.4f,Shadow:.71f,LightAngle:242,Softness:1.25f } &&
            edited.Webcam.Outline == webcamBorder && edited.Webcam.Keys.SequenceEqual(cam.Keys),
            "edited camera settings, border and original keys survive split and save");
        await window.OpenAsync(path);
        CheckThat(!Value<History>("history").CanUndo && Project().Webcam is { AvoidCursor: true, Margin: 88 },
            "Reopening the saved project restores cursor avoidance and inset margin");
        Toggle("智能避让光标");
        CheckThat(Project().Webcam is { AvoidCursor: false }, "The restored switch can be turned off");
        Run("Travel", false);
        if (avoidance) await ExportCursorAvoidanceAsync(edited);
        if (export) await ExportExamplesAsync(original, reopened);
    }
}
