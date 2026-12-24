using System.Windows.Controls;
using MioStudio.Core;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    void LoupePanel(StackPanel panel, Func<Annotation> read, Action<Annotation, string?> update)
    {
        LoupeStyle Style() => read().Glass;
        void Set(LoupeStyle style, string key) => update(read() with { Loupe = style }, key);
        panel.Children.Add(Note(L("拖动镜片固定位置，拖动控制点调整直径。两段玻璃放大首尾相接时，镜片会平滑移到下一处。",
            "Drag the lens to pin it or a handle to resize. Place two animated loupes end to end to glide between them.")));
        panel.Children.Add(Range(L("放大倍率", "Magnification"), LoupeStyle.MinZoom, LoupeStyle.MaxZoom, Style().Zoom,
            v => Set(Style() with { Zoom = (float)v }, "power"), Times, .05, LoupeStyle.Default.Zoom));
        panel.Children.Add(Range(L("直径", "Diameter"), .01, 1, read().Width,
            v => update(read() with { Width = (float)v, Height = (float)(v * P.Aspect) }, "w"), Percent));
        if (P.Pointer.Samples.Length > 0)
            panel.Children.Add(Toggle(L("跟随光标", "Follow cursor"), Style().Follow, follow =>
                update(StageMark(read()) with { Loupe = Style() with { Follow = follow } }, null)));
        panel.Children.Add(Separator());
        panel.Children.Add(Range(L("边缘折射", "Edge refraction"), 0, 1, Style().Refraction,
            v => Set(Style() with { Refraction = (float)v }, "bend"), Percent, .01, LoupeStyle.Default.Refraction));
        panel.Children.Add(Range(L("阴影", "Shadow"), 0, 1, Style().Shadow,
            v => Set(Style() with { Shadow = (float)v }, "shadow"), Percent, .01, LoupeStyle.Default.Shadow));
        panel.Children.Add(Toggle(L("入场与退场动画", "Animate"), read().Animate,
            on => update(read() with { Animate = on }, "animation"))
            .Tip(L("开启动画后，停留时镜片直径会轻微起伏，放大倍率保持稳定。",
                "While the lens rests, its diameter gently varies without changing the magnification.")));
    }
}
