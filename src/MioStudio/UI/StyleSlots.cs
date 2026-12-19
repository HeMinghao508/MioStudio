using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;
using MioStudio.Core;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    // Older profiles lack a sequence. For ties keep the last stored entry first.
    static IEnumerable<KeyValuePair<string, StylePreset>> SavedPresets() =>
        Prefs.Styles.Reverse().OrderByDescending(pair => pair.Value.SavedOrder);

    static string DefaultPresetName => L("默认", "Default");
    static bool PresetNameTaken(string name, string? except = null) =>
        Prefs.Styles.Any(pair => pair.Key != except &&
            string.Equals(PresetName(pair.Key, pair.Value).Trim(), name, StringComparison.OrdinalIgnoreCase));

    int StyledMark()
    {
        int i = Index(Lane.Mark);
        return selection.Count == 1 && i >= 0 && i < P.Annotations.Length &&
            Annotation.SupportsStyle(P.Annotations[i].Kind) ? i : -1;
    }

    sealed class MarkStyleButton : Button { }

    TextBlock? styleHint;
    static string StyleHelp => L("双击应用 · 右键管理", "Double-click to apply · Right-click to edit");

    void StyleFeedback(string message, bool error = false)
    {
        if (styleHint == null) return;
        styleHint.BeginAnimation(TextBlock.TextProperty, null);
        styleHint.Text = message;
        styleHint.Foreground = B(error ? "Red" : "Muted");
        if (!error) styleHint.BeginAnimation(TextBlock.TextProperty, new StringAnimationUsingKeyFrames
        {
            KeyFrames = { new DiscreteStringKeyFrame(StyleHelp, TimeSpan.FromSeconds(2)) }
        });
        Fade(styleHint);
    }

    void WriteMarkStyle(int slot, bool clear = false)
    {
        int i = StyledMark();
        if (i < 0) return;
        var styles = new Dictionary<int, AnnotationLook>(Prefs.AnnotationStyles);
        if (clear) styles.Remove(slot);
        else styles[slot] = AnnotationLook.Take(P.Annotations[i]);
        if (!SavePresetChanges(Prefs with { AnnotationStyles = styles }))
        {
            StyleFeedback(L("未能写入，请重试", "Save failed. Try again."), error: true);
            return;
        }
        Inspect();
        StyleFeedback(clear ? L($"已清空预设 {slot}", $"Cleared style {slot}") :
            L($"已保存预设 {slot}", $"Saved style {slot}"));
    }

    void ApplyMarkStyle(int slot)
    {
        int i = StyledMark();
        if (i < 0 || !Prefs.AnnotationStyles.TryGetValue(slot, out var style)) return;
        var before = P.Annotations[i];
        var mark = style.Apply(before);
        RememberDrawing(mark);
        if (mark != before)
            CommitAppearance(P with { Annotations = P.Annotations.Replace(i, mark) });
        StyleFeedback(mark == before ? L($"已是预设 {slot}", $"Style {slot} already active") :
            L($"已应用预设 {slot}", $"Applied style {slot}"));
    }

    PressMenu.Item[] MarkStyleMenu(int slot) => Prefs.AnnotationStyles.ContainsKey(slot)
        ? [
            new(L("应用样式", "Apply style"), () => ApplyMarkStyle(slot), Icon: "\uE73E"),
            new(L("覆盖为当前样式", "Overwrite with current style"), () => WriteMarkStyle(slot), Icon: "\uE74E"),
            new(L("清空预设", "Clear style"), () => WriteMarkStyle(slot, clear: true), Divider: true, Icon: "\uE74D")
        ]
        : [new(L("保存当前样式", "Save current style"), () => WriteMarkStyle(slot), Icon: "\uE74E")];

    static FrameworkElement StyleSample(AnnotationLook? style)
    {
        if (style == null) return Glyph("\uE710", 12, "Dim");
        // A contrasting chip keeps both black and white styles visible.
        var ink = B(style.Color);
        var color = ink.Color;
        bool light = color.R * .299 + color.G * .587 + color.B * .114 > 145;
        FrameworkElement sample = style.FontSize.HasValue
            ? Txt("Aa", 12, style.Color, true)
            : new Border { Background = ink, Width = 19, CornerRadius = new(3),
                Height = Math.Clamp((style.Stroke ?? Annotation.DefaultStroke) * .65, 2, 9) };
        sample.HorizontalAlignment = HorizontalAlignment.Center;
        sample.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Width = 29, Height = 21, CornerRadius = new(6), Child = sample,
            Background = B(light ? "#343434" : "#E5E5E5") };
    }

    StackPanel AnnotationSlots()
    {
        var slots = new UniformGrid { Columns = 4 };
        var hint = Txt(StyleHelp, 11, "Muted");
        styleHint = hint;
        hint.Unloaded += (_, _) => { if (styleHint == hint) styleHint = null; };
        for (int n = 1; n <= 4; n++)
        {
            int slot = n;
            var style = Prefs.AnnotationStyles.GetValueOrDefault(slot);
            var button = new MarkStyleButton
            {
                Style = (Style)FindResource(typeof(Button)),
                Height = 36, Padding = new(1), Background = B("Field"),
                Content = Row(Txt(slot.ToString(System.Globalization.CultureInfo.InvariantCulture), 12, style == null ? "Muted" : "Text", true).Pad(0, 0, 8, 0),
                    StyleSample(style))
            };
            var label = L($"标注样式 {slot}", $"Annotation style {slot}");
            System.Windows.Automation.AutomationProperties.SetName(button, label);
            PressMenu.AttachContext(button, () => MarkStyleMenu(slot));
            if (style == null)
            {
                button.Tip(label + " · " + L("空位，点击保存", "Empty · Click to save"));
                PressMenu.Attach(button, () => MarkStyleMenu(slot));
            }
            else
            {
                string size = style.FontSize is float font ? L($"字号 {font}", $"Font {font}") :
                    style.Stroke is float stroke ? L($"线宽 {stroke}", $"Stroke {stroke}") : style.Color;
                var tip = $"{label} · {size}\n" + L($"发光 {Percent(style.Glow)} · 阴影 {Percent(style.Shadow)}",
                    $"Glow {Percent(style.Glow)} · Shadow {Percent(style.Shadow)}");
                if (style.Shadow > 0)
                    tip += "\n" + L($"柔和度 {style.ShadowSoftness:0.#} px · 距离 {style.ShadowDistance:0.#} px",
                        $"Softness {style.ShadowSoftness:0.#} px · Distance {style.ShadowDistance:0.#} px");
                button.Tip(tip);
                button.PreviewMouseDoubleClick += (_, e) =>
                {
                    if (e.ChangedButton != MouseButton.Left) return;
                    e.Handled = true;
                    ApplyMarkStyle(slot);
                };
                button.PreviewKeyDown += (_, e) =>
                {
                    if (e.Key is not (Key.Space or Key.Enter)) return;
                    e.Handled = true;
                    if (!e.IsRepeat) ApplyMarkStyle(slot);
                };
            }
            slots.Children.Add(button.Inset(2));
        }
        var title = Pair(Txt(L("样式预设", "Styles"), 12, "Text", true), hint);
        return Stack(title, slots.Pad(-2, 5, -2, 0)).Pad(0, 0, 0, 6);
    }
}
