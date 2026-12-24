using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MioStudio.Core;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

internal sealed class DeveloperSettings : StackPanel
{
    internal enum Page { Spring, Zoom, Follow }

    // Only the tab selection survives an inspector refresh. The controls read
    // the current snapshot so edits never undo an earlier slider's changes.
    readonly Func<CameraStyle> read;
    readonly Action<CameraStyle, string?> change;
    readonly UniformGrid pages;
    readonly StackPanel fields = new();
    readonly Button action;
    readonly MotionCurveView curve;
    static readonly CameraTuning Defaults = new(Enabled: true);
    CameraTuning Values => read().ActiveTuning ?? Defaults;

    internal DeveloperSettings(Func<CameraStyle> read, Action<CameraStyle, string?> change,
        Page selected, Action<Page> remember)
    {
        this.read = read;
        this.change = change;
        action = Btn("", Restore, fg: "Muted");
        action.Padding = new(5, 3, 5, 3);
        RefreshAction();
        var title = Txt(L("开发者设置", "Developer settings"), 13, bold: true);
        Children.Add(Pair(title, action));
        pages = Choices([L("弹簧", "Spring"), L("变焦", "Zoom"), L("跟随", "Follow")],
            (int)selected, index =>
            {
                if (index == (int)selected) return;
                selected = (Page)index;
                remember(selected);
                Display(selected);
            });
        Children.Add(pages.Pad(-2, 3, -2, 2));
        curve = new MotionCurveView(read());
        Children.Add(curve);
        Children.Add(fields);
        Display(selected);
    }

    // Disabled pre-existing values stay dormant until explicitly requested.
    // A first edit starts from the actual preset in use.
    CameraTuning? Saved => read().Tuning is { Enabled: false } old ? old with { Enabled = true } : null;

    void Restore() => change(read() with { Tuning = Saved }, null);

    void RefreshAction()
    {
        bool apply = Saved is { } saved && saved != Defaults;
        action.Content = apply ? L("应用旧参数", "Use saved values") : L("全部重置", "Reset all");
        AutomationProperties.SetName(action, apply ? (string)action.Content : L("重置镜头参数", "Reset camera tuning"));
        action.Tip(apply ? L("应用旧工程中未启用的参数。", "Apply inactive values from this older project.")
            : L("恢复当前预设的三组参数。", "Restore all three groups to their preset values."));
        action.Visibility = apply || Values != Defaults ? Visibility.Visible : Visibility.Hidden;
    }

    void Set(CameraTuning values, string? key)
    {
        if (values == Values) return;
        var next = read() with { Tuning = values == Defaults ? null : values };
        change(next, key);
        if (key == null) return; // A reset rebuilds the inspector.
        RefreshAction();
        curve.Update(next);
    }

    void Display(Page page)
    {
        HighlightChoice(pages, (int)page);
        curve.Visibility = page == Page.Follow ? Visibility.Collapsed : Visibility.Visible;
        fields.Children.Clear();
        switch (page)
        {
            case Page.Spring:
                fields.Children.Add(new CameraSpringControls(read, (spring, key) =>
                    Set(Values with { Spring = spring }, key)));
                break;
            case Page.Zoom:
                ZoomControls();
                break;
            case Page.Follow:
                FollowControls();
                break;
        }
    }

    static string Percent(double n) => $"{n:P0}";

    void ZoomControls()
    {
        var timing = new ZoomClip(0, 1).TimingFor(read().Motion);
        void Duration(string label, double value, double seconds, bool enter)
        {
            fields.Children.Add(Range(label, CameraTuning.MinScale, CameraTuning.MaxScale, value, n =>
            {
                if (enter) Set(Values with { EnterScale = n }, "camera.enter");
                else Set(Values with { ExitScale = n }, "camera.exit");
            }, n => $"{n:P0} · {n * seconds:0.00} s", .01, 1)
            .Tip(L("单独调过时长的镜头保持原来的秒数。", "Manually timed zooms keep their durations.")));
        }
        Duration(L("进入时长", "Zoom in"), Values.EnterScale, timing.In, true);
        Duration(L("退出时长", "Zoom out"), Values.ExitScale, timing.Out, false);
        fields.Children.Add(Range(L("变焦曲线", "Zoom curve"), -.9, .9, Values.Bias,
            n => Set(Values with { Bias = (float)n }, "camera.curve"), Percent, .01, 0)
            .Tip(L("向左减慢起步，向右加快起步。", "Drag left for a slower start or right for a faster start.")));
    }

    void FollowControls()
    {
        var camera = read();
        var initial = Math.Clamp(camera.SafeArea, CameraTuning.MinArea, CameraTuning.MaxArea);
        fields.Children.Add(Range(L("跟随速度", "Tracking speed"), CameraTuning.MinScale, CameraTuning.MaxScale,
            Values.Tracking, n => Set(Values with { Tracking = (float)n }, "camera.speed"), Percent, .01, 1));
        fields.Children.Add(Range(L("安全区大小", "Safe area"), .10, .92, camera.EffectiveSafeArea,
            n => Set(Values with { SafeArea = (float)n == initial ? null : (float)n }, "camera.safe"), Percent, .01, initial)
            .Tip(L("扩大安全区可以减少镜头移动。", "Increase the safe area to reduce camera movement.")));
        fields.Children.Add(camera.Connect
            ? Range(L("镜头连接间隔", "Max gap between zooms"), 0, CameraTuning.MaxConnectionGap, Values.ConnectionGap,
                n => Set(Values with { ConnectionGap = n }, "camera.gap"), n => $"{n:0.00} s",
                .05, CameraTuning.DefaultConnectionGap)
                .Tip(L("连接间隔不超过此时长的镜头。", "Connect shots separated by at most this duration."))
            : Note(L("开启「连接相邻镜头」可调节间隔。", "Turn on “Connect nearby zooms” to adjust the gap.")));
    }
}
