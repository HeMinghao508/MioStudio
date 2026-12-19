using System.Windows.Controls;
using MioStudio.Core;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

internal static class BorderColorField
{
    public static void Add(StackPanel panel, Func<FrameBorder> read, Action<FrameBorder, string?> update)
    {
        var style = read();
        var row = Toggle(L("描边", "Border"), style.Enabled, on => update(read() with { Enabled = on }, null));
        panel.Children.Add(row);
        if (!style.Enabled) return;
        ColorField.Attach(panel, row, style.Color, FrameBorder.DefaultColor,
            L("描边颜色", "Border color"), L("选择描边颜色", "Pick border color"),
            color => update(read() with { Color = color }, "borderColor"));
        var sliders = GridOf([0, 14, 0]);
        sliders.Children.Add(Range(L("描边粗细", "Border width"), FrameBorder.MinWidth, FrameBorder.MaxWidth,
            style.Width, x => update(read() with { Width = (float)x }, "borderWidth"),
            x => $"{x:0.#} px", .1, FrameBorder.DefaultWidth));
        sliders.Children.Add(Range(L("描边不透明度", "Border opacity"), 0, 1,
            style.Opacity, x => update(read() with { Opacity = (float)x }, "borderOpacity"),
            x => $"{x:P0}", .01, FrameBorder.DefaultOpacity).At(2));
        panel.Children.Add(sliders);
    }
}
