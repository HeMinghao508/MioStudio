using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MioStudio.Core;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    DeveloperSettings.Page tuningPage;

    internal static StackPanel MotionSection(Func<CameraStyle> read, Action<CameraStyle, string?> change,
        Action<MotionMode> select, DeveloperSettings.Page page, Action<DeveloperSettings.Page> remember)
    {
        var style = read();
        var buttons = new UniformGrid { Columns = MotionProfile.Presets.Length };
        foreach (var mode in MotionProfile.Presets)
        {
            var (name, icon) = mode switch
            {
                MotionMode.Fast => (L("快速", "Fast"), "fast"),
                MotionMode.Smooth => (L("平滑", "Smooth"), "smooth"),
                MotionMode.Responsive => (L("灵敏", "Responsive"), "responsive"),
                _ => throw new ArgumentOutOfRangeException(nameof(mode))
            };
            bool chosen = mode == style.Motion;
            string color = chosen ? "Bright" : "Text";
            var label = Txt(name, 12, color, chosen);
            label.TextAlignment = TextAlignment.Center;
            var face = Stack(ToolIcon(icon, color), label.Pad(0, 4, 0, 0));
            var button = Btn(face, () => select(mode), chosen ? "Tint" : "Field");
            button.Padding = new(1, 8, 1, 8);
            AutomationProperties.SetName(button, name);
            buttons.Children.Add(button.Inset(2));
        }
        var hint = style.Motion switch
        {
            MotionMode.LegacySmooth => L("此工程保留旧版平滑曲线。", "This project retains the earlier Smooth curve."),
            MotionMode.Fast => L("快速变焦，接近目标时平稳减速。", "Zoom quickly and settle gently."),
            MotionMode.Responsive => L("快速跟随光标，适合连续操作。", "Follow fast pointer movements closely."),
            _ => L("保持构图稳定，平缓推近和拉远。", "Hold the frame steady between gentle zooms.")
        };
        return Stack(buttons.Pad(-2, 0, -2, 3), Note(hint),
            Toggle(L("连接相邻镜头", "Connect nearby zooms"), style.Connect,
                connect => change(read() with { Connect = connect }, null)),
            Range(L("镜头运动模糊", "Camera blur"), 0, CameraStyle.MaxBlur, style.Blur,
                n => change(read() with { Blur = (float)n }, "shutter"), Times, .05),
            Separator(), new DeveloperSettings(read, change, page, remember));
    }

    void SettingsPanel(StackPanel panel)
    {
        void Heading(string title) => panel.Children.Add(Txt(title, 13, "Text", true).Pad(0, 3, 0, 7));
        void RowSetting(string title, UIElement value) => panel.Children.Add(Pair(Txt(title, 12), value).Pad(0, 2, 0, 2));
        Heading(L("全局运动预设", "Motion preset"));
        panel.Children.Add(MotionSection(() => P.Camera,
            (style, key) => CommitAppearance(P with { Camera = style }, key),
            SelectMotion, tuningPage, page => tuningPage = page));

        void SelectMotion(MotionMode selected)
        {
            Prefs.Motion = selected;
            Prefs.MotionOverridden = true;
            SavePrefs();
            var next = P.WithMotion(selected);
            if (next != P) CommitAppearance(next);
        }

        panel.Children.Add(Separator());
        Heading(L("预览设置", "Preview"));
        panel.Children.Add(Toggle(L("静帧模糊", "Blur when paused"), Prefs.PausedBlur, on =>
        {
            Prefs.PausedBlur = on;
            SavePrefs();
            if (!clock.IsRunning) Present();
        }));
        panel.Children.Add(Toggle(L("预览安全区", "Show safe area"), guides, x => { guides = x; overlay.InvalidateVisual(); })
            .Tip(L("暂停时在设置与镜头面板显示辅助线", "Guides appear while paused in Settings and Zoom.")));

        panel.Children.Add(Separator());
        Heading(L("通用设置", "General"));
        string[] themes = ["dark", "light", "system"];
        string[] labels = [L("深色", "Dark"), L("浅色", "Light"), L("跟随系统", "System")];
        RowSetting(L("主题", "Theme"), MenuButton(labels[Math.Max(0, Array.IndexOf(themes, Prefs.Theme))],
            () => labels.Select((label, i) => (label, (Action)(() => Theme(themes[i]))))));
        RowSetting(L("界面缩放", "Interface scale"), MenuButton($"{Prefs.InterfaceScale}%", () =>
            Preferences.InterfaceScales.Select(v => ($"{v}%", (Action)(() =>
            {
                Prefs.InterfaceScale = v; SavePrefs(); ScaleWorkspace(); Inspect();
            })))));
        RowSetting(L("语言 (English)", "Language (简体中文)"), MenuButton(Prefs.English ? "English" : "简体中文",
            () => [(Prefs.English ? "简体中文" : "English", SwitchLanguage)]));
        panel.Children.Add(ActionButton("\uE765", L("编辑快捷键", "Editor shortcuts"), ShortcutHelp).Pad(0, 8, 0, 0));
    }
}
