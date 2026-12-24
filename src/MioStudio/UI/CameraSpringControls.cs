using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using MioStudio.Core;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

internal sealed class CameraSpringControls : StackPanel
{
    internal CameraSpringControls(Func<CameraStyle> read, Action<CameraSpring?, string?> write)
    {
        CameraSpring Spring() => read().ActiveTuning?.Spring ?? CameraSpring.Default;
        bool UsesFit() => read().Motion == MotionMode.Fast && read().ActiveTuning?.Spring == null;
        var caption = Txt("", 11, "Muted").Tip(L("阻尼比小于 1 时镜头可能回弹。",
            "A damping ratio below 1 can cause the zoom to overshoot."));
        var button = Btn("", () => write(UsesFit() ? CameraSpring.Default : null, null), fg: "Muted");
        button.Padding = new(5, 3, 5, 3);
        void Refresh()
        {
            bool fitted = UsesFit();
            caption.Text = fitted ? L("拟合曲线", "Fitted curve") :
                L($"阻尼比 {Spring().DampingRatio:0.00}", $"Damping ratio {Spring().DampingRatio:0.00}");
            button.Content = fitted ? L("应用弹簧", "Use spring") : L("重置弹簧", "Reset spring");
            button.Visibility = fitted || read().ActiveTuning?.Spring != null ? Visibility.Visible : Visibility.Hidden;
            AutomationProperties.SetName(button, fitted ? (string)button.Content : L("重置弹簧参数", "Reset spring"));
            button.Tip(fitted
                ? L("拖动任一滑块也会改用弹簧。", "Moving any slider also replaces the fitted curve with a spring.")
                : L("恢复预设曲线，保留变焦时长与跟随参数。", "Restore the preset response and keep timing and tracking."));
        }

        void Adjust(string key, CameraSpring spring)
        {
            write(spring, key);
            Refresh();
        }
        var reset = CameraSpring.Default;
        Children.Add(Range(L("质量", "Mass"), CameraSpring.MinMass, CameraSpring.MaxMass, Spring().Mass,
            n => Adjust("spring.mass", Spring() with { Mass = n }), n => n.ToString("0.00"), .05, reset.Mass)
            .Tip(L("增大质量会让变焦起步更慢。", "Increase mass for a slower start.")));
        Children.Add(Range(L("刚度", "Stiffness"), CameraSpring.MinStiffness, CameraSpring.MaxStiffness, Spring().Stiffness,
            n => Adjust("spring.stiffness", Spring() with { Stiffness = n }), step: 1, reset: reset.Stiffness)
            .Tip(L("增大刚度会更快接近目标倍率。", "Increase stiffness to reach the desired zoom sooner.")));
        Children.Add(Range(L("阻尼", "Damping"), CameraSpring.MinDamping, CameraSpring.MaxDamping, Spring().Damping,
            n => Adjust("spring.damping", Spring() with { Damping = n }), step: .5, reset: reset.Damping)
            .Tip(L("增大阻尼可减弱回弹。", "Increase damping to reduce bounce.")));
        Children.Add(Pair(caption, button));
        Refresh();
    }
}
