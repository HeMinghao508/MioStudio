using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using MioStudio.Core;
using MioStudio.Media;
using MioStudio.Rendering;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    WebcamPlacement? webcamDraft;
    WebcamLayout dragLayout;

    static StackPanel WebcamCorners(float current, Action<float> update) =>
        Range(L("小窗圆角", "Corner radius"), 0, 1, current, value => update((float)value),
            Percent, .01, WebcamTrack.DefaultRoundness).Tip(L("拉满为圆形", "Set to 100% for a circle"));

    static Grid WebcamMirror(bool enabled, Action<bool> update) =>
        Toggle(L("水平镜像", "Mirror horizontally"), enabled, update);

    static StackPanel WebcamMargin(float value, Action<float> update) =>
        Range(L("小窗边距", "Edge margin"), 0, WebcamTrack.MaxMargin, value, x => update((float)x),
            x => $"{x:0} px", 1, WebcamTrack.DefaultMargin)
        .Tip(L("按画布短边 1080 像素换算，设为 0 即可贴边。", "Scaled from a 1080 px short edge. Set to 0 for flush edges."));

    async Task ReplaceWebcamAsync(string file, bool image)
    {
        if (working) return;
        Pause();
        working = true;
        body.IsEnabled = false;
        notice.Text = L("正在读取素材…", "Opening media…");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            var media = await WebcamSource.InspectAsync(P, file, image, deadline.Token);
            CommitAppearance(P.WithWebcamReplacement(media));
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            Info(L("读取超时", "Timed out"), L("请检查文件或选择其他素材。", "Check the file or choose another one."));
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Info(L("无法读取素材", "Cannot open media"), image
                ? L("请选择本地图片，最大 64 MiB、4000 万像素。", "Choose a local image up to 64 MiB and 40 megapixels.")
                : L("请选择包含可播放画面的视频文件。", "Choose a local file with a playable video track."));
        }
        finally
        {
            notice.Text = "";
            working = false;
            body.IsEnabled = true;
        }
    }

    void WebcamMediaControls(StackPanel panel, WebcamTrack? camera)
    {
        Button Choose(bool image)
        {
            var label = image ? L("图片", "Image") : L("视频", "Video");
            var button = ActionButton(image ? "\uEB9F" : "\uE8B2", label, () =>
            {
                if (Pick(image ? ImageFilter : VideoFilter) is { } file) _ = ReplaceWebcamAsync(file, image);
            });
            AutomationProperties.SetName(button, label);
            return button.Tip(image ? L("选择本地图片", "Choose a local image") :
                L("仅使用画面，随录屏剪辑，时长不足时循环。", "Video only. Follows screen edits and loops if shorter."));
        }
        var title = camera == null ? L("添加小窗", "Add inset") : L("替换画面", "Replace");
        panel.Children.Add(Pair(Txt(title), Row(Choose(true), Choose(false).Pad(6, 0, 0, 0))).Pad(0, 4, 0, 4));
        if (camera?.Replacement is not { } media) return;
        string action = camera.Path == null ? L("移除小窗", "Remove inset") : L("恢复原摄像头", "Restore original");
        var restore = Btn(Txt(action, 12), () => CommitAppearance(P.WithWebcamReplacement(null)), "Field");
        AutomationProperties.SetName(restore, action);
        panel.Children.Add(Pair(Txt(Path.GetFileName(media.Path), 12, "Muted").Tip(media.Path).Pad(0, 0, 6, 0), restore));
    }

    void WebcamPanel(StackPanel panel)
    {
        if (P.Webcam is not { } camera)
        {
            WebcamMediaControls(panel, null);
            panel.Children.Add(Note(L("选择图片或视频作为摄像头小窗。", "Choose an image or video for the webcam inset.")).Pad(0, 6, 0, 0));
            return;
        }
        void Set(WebcamTrack track, string? group = null) =>
            CommitAppearance(P with { Webcam = track }, group == null ? null : "cam." + group);
        panel.Children.Add(Toggle(L("显示摄像头", "Show webcam"), camera.Visible,
            on => Set(P.Webcam! with { Visible = on })));
        WebcamMediaControls(panel, camera);
        if (!camera.Visible) return;
        var current = camera.At(P.SourceTime(StageTime));
        (float X, float Y)[] corners = [(0, 0), (1, 0), (0, 1), (1, 1)];
        int selectedCorner = Array.IndexOf(corners, (current.X, current.Y));
        panel.Children.Add(Choices([L("左上", "Top left"), L("右上", "Top right"), L("左下", "Lower left"), L("右下", "Lower right")],
            selectedCorner, n =>
            {
                var (x, y) = corners[n];
                var p = P.Webcam!.At(P.SourceTime(StageTime));
                Set(P.Webcam with { Fixed = p with { X = x, Y = y } });
            }).Pad(-2, 7, -2, 4));
        panel.Children.Add(Note(L("在画面中拖动小窗，可固定在任意位置。", "Drag the inset to pin it anywhere.")));
        panel.Children.Add(Range(L("小窗大小", "Size"), WebcamPlacement.Minimum, WebcamPlacement.Maximum, current.Size,
            x => Set(P.Webcam! with { Size = (float)x }, "size"), Percent, .01, WebcamPlacement.Default.Size));
        panel.Children.Add(WebcamMargin(camera.Margin, x => Set(P.Webcam! with { Margin = x }, "margin")));
        panel.Children.Add(WebcamCorners(camera.Roundness,
            x => Set(P.Webcam! with { Roundness = x }, "roundness")));
        BorderColorField.Add(panel, () => P.Webcam!.Outline, (outline, group) =>
            Set(P.Webcam! with { Outline = outline }, group));
        panel.Children.Add(WebcamMirror(camera.Mirror, on => Set(P.Webcam! with { Mirror = on })));
        if (P.Pointer.Samples.Length > 0)
            panel.Children.Add(Toggle(L("智能避让光标", "Avoid cursor"), camera.AvoidCursor,
                on => Set(P.Webcam! with { AvoidCursor = on }))
                .Tip(L("录制的光标靠近时小窗放大并模糊淡出，离开后恢复。", "Enlarge, blur and fade the inset as the recorded cursor approaches. Restore it when the cursor leaves.")));
        panel.Children.Add(Range(L("画面放大时缩小", "Shrink on zoom"), 0, .8, camera.Shrink,
            x => Set(P.Webcam! with { Shrink = (float)x }, "shrink"), Percent, .01, .2));
        panel.Children.Add(Range(L("运动模糊", "Motion blur"), 0, 2, camera.Blur,
            x => Set(P.Webcam! with { Blur = (float)x }, "blur"), Times, .05, 1));
        panel.Children.Add(Separator());
        panel.Children.Add(Choices([L("普通阴影", "Shadow"), L("物理阴影", "Physical shadow")],
            camera.PhysicalShadow ? 1 : 0, n => Set(P.Webcam! with { PhysicalShadow = n == 1 })).Pad(-2, 0, -2, 3));
        var lighting = Stack();
        lighting.Children.Add(Range(L("阴影强度", "Intensity"), 0, 1, camera.Shadow,
            x => Set(P.Webcam! with { Shadow = (float)x }, "shadow"), Percent, .01, .5));
        lighting.Children.Add(Range(L("柔和度", "Softness"), .1, 2, camera.Softness,
            x => Set(P.Webcam! with { Softness = (float)x }, "softness"), Percent, .01, 1));
        if (camera.PhysicalShadow)
        {
            var row = GridOf([-1, 14, 0]);
            row.Children.Add(ValueControl.LightAngle(camera.LightAngle,
                x => Set(P.Webcam! with { LightAngle = (float)x }, "angle"), WebcamTrack.DefaultLightAngle));
            row.Children.Add(lighting.At(2));
            panel.Children.Add(row.Pad(0, 2, 0, 6));
        }
        else panel.Children.Add(lighting);
        panel.Children.Add(Separator());
        panel.Children.Add(Btn(camera.Path == null ? L("恢复默认位置和大小", "Reset placement") :
            L("恢复录制时的位置和大小", "Restore recorded placement"),
            () => Set(P.Webcam! with { Fixed = null, Size = null }), "Field"));
    }

    bool BeginWebcamMove(Point point)
    {
        if (tab != Tab.Webcam || P.Webcam is not { Visible: true } track) return false;
        var p = track.At(P.SourceTime(StageTime));
        float w = (float)P.Aspect;
        dragLayout = new(w, 1, p, navigator.WebcamProgress(StageTime), track);
        var box = dragLayout.Box(p);
        using var shape = SceneGeometry.WebcamContour(box.Width, track.Roundness);
        if (!shape.Contains((float)point.X * w - box.Left, (float)point.Y - box.Top)) return false;
        gripOffset = point - new Point(box.Left / w, box.Top);
        webcamDraft = p;
        if (track.AvoidCursor) RenderStage();
        return true;
    }
}
