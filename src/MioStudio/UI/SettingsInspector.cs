using System.Windows;
using System.Windows.Controls;
using MioStudio.Core;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    void SettingsPanel(StackPanel panel)
    {
        void Heading(string title) => panel.Children.Add(Txt(title, 13, "Text", true).Pad(0, 3, 0, 7));
        void RowSetting(string title, UIElement value) => panel.Children.Add(Pair(Txt(title, 12), value).Pad(0, 2, 0, 2));
        var mode = P.Camera.Motion;
        Heading(L("全局运动预设", "Motion preset"));
        var modes = MotionProfile.Presets;
        panel.Children.Add(Choices([L("快速", "Fast"), L("平滑", "Smooth"), L("灵敏", "Responsive")], Array.IndexOf(modes, mode), i =>
        {
            Prefs.Motion = modes[i];
            Prefs.MotionOverridden = true;
            SavePrefs();
            var next = P.WithMotion(Prefs.Motion);
            if (next != P) CommitAppearance(next);
        }).Pad(-2, 0, -2, 3));
        panel.Children.Add(Note(mode switch
        {
            MotionMode.Fast => L("快速推近或拉远，接近目标时柔和减速。", "Quick zooms with a gentle finish."),
            MotionMode.LegacySmooth => L("此工程沿用旧版平滑曲线，选择预设即可切换。", "This project uses the previous Smooth curve. Select a preset to switch."),
            MotionMode.Responsive => L("镜头快速跟进，光标更贴近操作。", "Faster zooms and closer cursor tracking."),
            _ => L("镜头在安全区内保持稳定，光标平稳移动。", "Steady framing with balanced cursor movement.")
        }));
        panel.Children.Add(Toggle(L("连接相邻镜头", "Connect nearby zooms"), P.Camera.Connect,
            on => CommitAppearance(P with { Camera = P.Camera with { Connect = on } }, "connect")));
        panel.Children.Add(Range(L("镜头运动模糊", "Camera blur"), 0, CameraStyle.MaxBlur, P.Camera.Blur,
            x => CommitAppearance(P with { Camera = P.Camera with { Blur = (float)x } }, "shutter"), Times, .05));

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
