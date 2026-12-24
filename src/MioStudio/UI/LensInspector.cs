using System.Windows;
using System.Windows.Controls;
using MioStudio.Core;
using MioStudio.Rendering;
using SkiaSharp;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    static readonly float[] ZoomSteps = [1.25f, 1.5f, 2f, 2.5f, 3f, 4f];
    Camera navigator = new();
    bool guides;
    Viewfinder overlay = null!;
    void AddZoom()
    {
        var (start, end) = Interval(2.5);
        AddZoomAt(start, end);
    }

    void AddZoomAt(double start, double end)
    {
        var crop = Camera.Crop(P.Scene);
        var lens = new ZoomClip(start, end, X: crop.MidX, Y: crop.MidY, Follow: false);
        Commit(P with { Zooms = [.. P.Zooms, lens] });
        PickItem(Lane.Zoom, P.Zooms.Length - 1);
        Seek(start, true);
    }

    void SetZoomMode(bool follow)
    {
        int i = Index(Lane.Zoom);
        if (i < 0 || P.Zooms[i].Follow == follow) return;
        var lens = P.Zooms[i];
        var crop = Camera.Crop(P.Scene);
        var focus = new SKPoint(crop.MidX, crop.MidY);
        var (index, at) = P.Locate(lens.Start);
        if (follow && PointerMotion.VisibleAt(P.Pointer, at))
            focus = PointerMotion.Position(P.Pointer, at, P.Cursor.Smooth, EditedPointer.ContinuousClip(P, index));
        var changed = lens with { Follow = follow, X = focus.X, Y = focus.Y };
        Commit(P with { Zooms = P.Zooms.Replace(i, changed) }, null, true);
        if (time < lens.Start || time >= lens.End) Seek(lens.Start, true);
    }

    void SuggestZooms()
    {
        Pause();
        var suggestions = Camera.Suggest(P);
        if (suggestions.Length == 0)
        {
            Info(L("自动运镜", "Auto zoom"), P.Duration < ZoomSuggestions.MinimumTimeline ?
                L("视频较短，已避免快速缩放。按 Z 可手动添加镜头。", "Too short for a smooth auto zoom. Press Z to add one manually.") :
                L("保留的画面中没有可用点击。按 Z 可手动添加镜头。", "No clicks in the retained area. Press Z to add a manual zoom."));
            return;
        }
        if (P.Zooms.Length != 0 && Ask(L("重新安排镜头？", "Regenerate zooms?"),
            L($"按保留的操作生成 {suggestions.Length} 个镜头，替换现有镜头。可撤销。", $"Replace existing zooms with {suggestions.Length} suggested shots. You can undo."),
            L("取消", "Cancel"), L("应用", "Apply")) != 1) return;
        selection.Clear();
        Commit(P with { Zooms = suggestions });
        Reveal(Lane.Zoom, 0);
    }

    void ZoomPanel(StackPanel c)
    {
        int i = Index(Lane.Zoom);
        if (i < 0) return;
        ZoomClip Z() => P.Zooms[i];
        void Update(ZoomClip v, string? key = null)
        {
            if (v != Z()) CommitAppearance(P with { Zooms = P.Zooms.Replace(i, v) }, key == null ? null : "zoom" + i + key);
        }
        c.Children.Add(Pair(Txt(L($"镜头 {i + 1}", $"Zoom {i + 1}"), 13, "Text", true),
            Txt($"{Clock(Z().Start, true)}  –  {Clock(Z().End, true)}", 12, "Muted")));
        var mode = Choices([L("手动", "Manual"), L("自动", "Auto")], Z().Follow ? 1 : 0, n => SetZoomMode(n == 1));
        mode.Children[1].IsEnabled = P.Pointer.Samples.Length > 0;
        c.Children.Add(mode.Pad(-2, 8, -2, 2));
        c.Children.Add(Note(!Z().Follow ? L("暂停时拖动取景框，播放查看运镜。", "Drag the frame while paused. Play to preview the shot.")
            : L("光标移出安全区后，镜头平滑跟随。", "The camera follows the cursor outside the safe area.")));
        var steps = Choices(ZoomSteps.Select(x => Times(x)).ToArray(), Array.IndexOf(ZoomSteps, Z().Scale),
            n => Update(Z() with { Scale = ZoomSteps[n] }));
        foreach (Button step in steps.Children) step.Padding = new(0, 3, 0, 3);
        c.Children.Add(Range(L("缩放倍率", "Magnification"), 1, ZoomSteps[^1], Z().Scale, x =>
        {
            Update(Z() with { Scale = (float)x }, "scale");
            HighlightChoice(steps, Array.IndexOf(ZoomSteps, Z().Scale));
        }, Times, .05));
        c.Children.Add(steps.Pad(-2, 3, -2, 1));
        var shot = Z();
        var (enter, leave) = shot.TimingFor(P.Camera);
        var max = Math.Max(shot.MaxTransition, Math.Max(enter, leave));
        var title = L("恢复全局时长", "Use global timing");
        var reset = ActionButton("\uE777", title, () => Update(Z().UsePresetTiming()));
        System.Windows.Automation.AutomationProperties.SetName(reset, title);
        reset.IsEnabled = shot != shot.UsePresetTiming();
        void Pin(bool entrance, double value)
        {
            Update(Z().WithTiming(entrance, value, P.Camera), entrance ? "enter" : "exit");
            reset.IsEnabled = true;
        }
        static string Seconds(double value) => $"{value:0.00} s";
        c.Children.Add(Range(L("进入时长", "Zoom in"), ZoomClip.MinTransition, max, enter, v => Pin(true, v), Seconds, .01));
        c.Children.Add(Range(L("退出时长", "Zoom out"), ZoomClip.MinTransition, max, leave, v => Pin(false, v), Seconds, .01));
        c.Children.Add(reset.Pad(0, 5, 0, 6));
        c.Children.Add(Note(L("进出动画可延伸至图层外，短镜头保持原速。",
            "Zooms can start early and finish late to maintain their speed on short layers.")));
    }
}
