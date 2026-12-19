using System.Windows;
using System.Windows.Controls;
using MioStudio.Core;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    void InputPanel(StackPanel panel)
    {
        var project = P;
        var keys = project.DisplayedKeys;
        var style = project.Shortcuts;
        bool allAvailable = project.Pointer.DisplayKeys is { Length: > 0 } all && project.Events(all, static k => k.Time).Any();
        bool hasActions = project.Events(keys, static k => k.Time).Any();
        void Style(ShortcutStyle s, string? group = null) => CommitAppearance(P with { Shortcuts = s }, group);

        var show = Toggle(L("显示快捷键", "Show shortcuts"), P.Cursor.ShowKeys,
            on => CommitAppearance(P with { Cursor = P.Cursor with { ShowKeys = on } }));
        show.IsEnabled = hasActions || allAvailable;
        panel.Children.Add(show);
        var every = Toggle(L("显示所有按键", "Show all keys"), allAvailable && project.ShowAllKeys, on =>
            CommitAppearance(P with { ShowAllKeys = on, Cursor = P.Cursor with { ShowKeys = on || P.Cursor.ShowKeys } }));
        every.IsEnabled = allAvailable;
        panel.Children.Add(every);
        if (!allAvailable)
            panel.Children.Add(Note(L("录制前在首页开启「显示所有按键」，才能显示单键和更多组合键。",
                "Enable Show all keys before recording to include single keys and more shortcuts.")));
        if (!hasActions)
            panel.Children.Add(Note(allAvailable
                ? L("当前片段只有演示按键。开启「显示所有按键」查看。", "Turn on Show all keys to view the recorded keys.")
                : L("当前片段没有快捷键记录。", "No recorded shortcuts in these clips.")));
        else if (P.Cursor.ShowKeys)
        {
            string[] modes = ["dissolve", "fade", "slide", "island"];
            panel.Children.Add(Choices([L("消散", "Drift"), L("淡入淡出", "Fade"), L("滑入", "Slide"), L("灵动岛", "Island")],
                Array.IndexOf(modes, style.Animation), i => Style(P.Shortcuts with { Animation = modes[i] })).Pad(-2, 5, -2, 7));
            if (style.Animation == "island")
            {
                panel.Children.Add(Toggle(L("岛屿描边", "Island outline"), style.IslandStroke,
                    on => Style(P.Shortcuts with { IslandStroke = on })));
                if (style.IslandStroke)
                    panel.Children.Add(Palette(style.IslandColor, color => Style(P.Shortcuts with { IslandColor = color }),
                        ["#39393C", "#86868B", "#FFFFFF", "#FF655F", "#FFCE53", "#4FD6A5", "#649DFF", "#AD82FA"]).Pad(0, 2, 0, 7));
            }
            string[] places = ["auto", "left", "center", "right", "top"];
            string[] labels = [L("自动", "Auto"), L("左下", "Bottom left"), L("底部居中", "Bottom center"),
                L("右下", "Bottom right"), L("顶部居中", "Top center")];
            var picker = MenuButton(labels[Math.Max(0, Array.IndexOf(places, style.Position))],
                () => labels.Select((label, i) => (label, (Action)(() => Style(P.Shortcuts with { Position = places[i] })))), 120);
            panel.Children.Add(Pair(Txt(L("位置", "Position"), 12), picker));
            if (style.Animation == "island" && style.Position is "auto" or "top")
            {
                // Match the old resting position until a margin is chosen explicitly.
                double aspect = project.Aspect;
                double unit = Math.Min(1080 * Math.Max(1, aspect) / 1920, 1080 * Math.Max(1, 1 / aspect) / 900);
                double original = Math.Round((94 - (style.IslandStroke ? 34.8 : 34) * 1.35) * unit * style.Size);
                panel.Children.Add(Range(L("顶部边距", "Top margin"), 0, ShortcutStyle.MaxIslandTopMargin,
                    style.IslandTopMargin ?? original, x => Style(P.Shortcuts with { IslandTopMargin = (float)x }, "islandTopMargin"),
                    x => $"{x:0} px", 1, original));
            }
            panel.Children.Add(Range(L("大小", "Size"), .55, 2, style.Size,
                x => Style(P.Shortcuts with { Size = (float)x }, "shortcutSize"), Percent, .05, 1));
            panel.Children.Add(Range(L("停留时间", "Hold"), .2, 3, style.Hold,
                x => Style(P.Shortcuts with { Hold = (float)x }, "shortcutHold"), x => $"{x:0.00} s", .05, 1));
        }

        if (!hasActions) return;
        panel.Children.Add(Separator());
        var list = Stack();
        panel.Children.Add(list);
        Page(0);

        void Page(int offset)
        {
            const int pageSize = 60;
            var entries = project.Events(keys, static k => k.Time).Skip(offset).Take(pageSize + 1).ToArray();
            bool more = entries.Length > pageSize;
            var title = Txt(L("快捷键记录", "Recorded shortcuts"), 13, "Text", true);
            var range = $"{offset + 1}–{offset + Math.Min(entries.Length, pageSize)}";
            UIElement pages = offset == 0 && !more ? Txt(entries.Length.ToString(), 12, "Muted")
                : Row(Tool("\uE76B", L("上一页", "Previous page"), () => Go(-1), width: 28),
                    Txt(range, 11, "Muted").Pad(3, 0, 3, 0),
                    Tool("\uE76C", L("下一页", "Next page"), () => Go(1), width: 28));
            if (pages is StackPanel strip)
            {
                strip.Children[0].IsEnabled = offset > 0;
                strip.Children[2].IsEnabled = more;
            }
            list.Children.Clear();
            list.Children.Add(Pair(title, pages).Pad(0, 2, 0, 7));
            foreach (var (at, i, _) in entries.Take(pageSize))
            {
                var row = Pair(Txt(keys[i].Text, 12, "Text", true), Txt(Clock(at, true), 11, "Muted"));
                var jump = Btn(row, () => Seek(Math.Min(P.Duration, at + .22), true), "Field");
                jump.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                list.Children.Add(jump.Pad(0, 0, 0, 4));
            }
            void Go(int direction)
            {
                Page(offset + direction * pageSize);
                ((FrameworkElement)list.Children[0]).BringIntoView();
            }
        }
    }
}
