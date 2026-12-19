using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using MioStudio.Core;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    SpeechReview? speechReview;
    SpeechAudition? audition;
    double auditionTime, auditionOrigin;
    Action? auditionStopped;

    void ClearSpeechReview()
    {
        if (speechReview == null) return;
        if (audition != null) Pause();
        speechReview = null;
        timeline.ShowSpeechCuts(null);
    }

    void Listen(SpeechAudition clip, Action stopped)
    {
        Pause();
        audition = clip;
        auditionStopped = stopped;
        auditionOrigin = time;
        auditionTime = clip.Start;
        time = clip.OriginalTime(clip.Start);
        // Load the temporary clip list before starting its audio clock.
        preview?.Request(clip.Model, clip.Start);
        StartPlayback(clip.Start);
    }

    void ReviewPanel(StackPanel panel, SpeechReview plan)
    {
        const int pageSize = 5;
        var content = Stack();
        var progress = new SpeechProgress(() => speechJob?.Cancel());
        panel.Children.Add(content);
        panel.Children.Add(progress.View);
        var title = Txt("", 14, "Text", true);
        var summary = Note("");
        var list = Stack();
        var back = Btn(L("调整参数", "Settings"), () =>
        {
            ClearSpeechReview();
            FillDock(leftDock);
        }, "Field");
        AutomationProperties.SetName(back, L("调整参数", "Settings"));
        content.Children.Add(Pair(title, back));
        content.Children.Add(summary.Pad(0, 5, 0, 8));
        var playback = GridOf([0, 5, 0, 5, 0]);
        var original = ListenButton(L("原片", "Before"), false, false);
        var joined = ListenButton(L("剪后", "After"), true, false);
        var all = ListenButton(L("整片", "All"), true, true);
        playback.Children.Add(original);
        playback.Children.Add(joined.At(2));
        playback.Children.Add(all.At(4));
        content.Children.Add(playback);
        content.Children.Add(Separator());
        var paging = Row();
        int pages = (plan.Cuts.Length + pageSize - 1) / pageSize;
        Button previous = null!, next = null!, apply = null!;
        var number = Txt("", 11, "Muted");
        previous = Tool("\uE76B", L("上一页", "Previous page"), () => Select((Page() - 1) * pageSize), width: 26);
        next = Tool("\uE76C", L("下一页", "Next page"), () => Select((Page() + 1) * pageSize), width: 26);
        if (pages > 1)
        {
            paging.Children.Add(previous);
            paging.Children.Add(number);
            paging.Children.Add(next);
        }
        content.Children.Add(Pair(Txt(L("停顿列表", "Pauses"), 13, "Text", true), paging));
        content.Children.Add(list);
        content.Children.Add(Note(L("点击时间定位。红色将裁剪，绿色将保留。含操作的停顿默认保留。",
            "Select a time to seek. Red cuts, green keeps. Pauses with recorded actions are kept by default.")).Pad(0, 8, 0, 0));
        apply = SpeechButton("\uE8C6", L("应用剪辑", "Apply cuts"), Apply, true);
        content.Children.Add(apply.Pad(0, 10, 0, 0));
        Refresh();

        Button ListenButton(string label, bool after, bool whole)
        {
            Button b = null!;
            object? idle = null;
            b = SpeechButton("\uE768", label, () =>
            {
                bool stop = b.Content != idle;
                Pause();
                if (stop || working || !plan.Matches(P)) return;
                var clip = plan.Listen(P, whole ? null : plan.Selected, after);
                b.Content = Row(Glyph("\uE769", 13).Pad(0, 0, 5, 0), Txt(L("停止", "Stop"), 12));
                Listen(clip, () => b.Content = idle);
            });
            idle = b.Content;
            return b;
        }

        int Page() => plan.Selected / pageSize;
        void Select(int i)
        {
            if ((uint)i >= (uint)plan.Cuts.Length) return;
            plan.Selected = i;
            Seek(plan.Cuts[i].Start, true);
            Refresh();
        }

        void Refresh()
        {
            apply.IsEnabled = all.IsEnabled = plan.Count > 0;
            title.Text = L($"裁剪 {plan.Count} / {plan.Cuts.Length} 处", $"Trim {plan.Count} of {plan.Cuts.Length}");
            summary.Text = L($"预计缩短 {plan.Removed:0.00} 秒  ·  成片 {Clock(P.Duration - plan.Removed, true)}",
                $"Save {plan.Removed:0.00} s  ·  Result {Clock(P.Duration - plan.Removed, true)}");
            timeline.ShowSpeechCuts(plan);
            number.Text = $"{Page() + 1} / {pages}";
            previous.IsEnabled = Page() > 0;
            next.IsEnabled = Page() < pages - 1;
            list.Children.Clear();
            int first = Page() * pageSize;
            for (int j = first; j < Math.Min(first + pageSize, plan.Cuts.Length); j++)
            {
                int i = j;
                var (start, end) = plan.Cuts[i];
                bool selected = i == plan.Selected, cut = plan.Trims(i);
                var time = Clock(start, true);
                string range = $"{time} – {Clock(end, true)}";
                var seek = Btn(Pair(Txt(time, 12, selected ? "Bright" : "Text", selected),
                    Txt($"{end - start:0.00} s", 11, selected ? "Bright" : "Muted")),
                    () => Select(i), selected ? "Tint" : "Field").Tip(range);
                seek.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                AutomationProperties.SetName(seek, L($"定位停顿 {i + 1}", $"Locate pause {i + 1}"));
                var state = cut ? L("裁剪", "Cut") : plan.HasAction(i) ? L("保护", "Protected") : L("保留", "Keep");
                var dot = new Border
                {
                    Background = B(cut ? "#F36670" : "#23BC8B"), Width = 7, Height = 7, CornerRadius = new(4)
                };
                var toggle = Btn(Row(dot.Pad(0, 0, 6, 0), Txt(state, 12)), () =>
                {
                    plan.Select(i, !cut);
                    Select(i);
                }, "Field");
                toggle.Width = Prefs.English ? 90 : 68;
                AutomationProperties.SetName(toggle, L($"切换停顿 {i + 1}", $"Toggle pause {i + 1}"));
                AutomationProperties.SetItemStatus(toggle, state);
                toggle.ToolTip = plan.HasAction(i) ? L("此处含点击、拖拽或输入，点击切换是否裁剪。",
                    "Contains clicks, drags or typing. Click to change the decision.") :
                    cut ? L("保留这段", "Keep this pause") : L("裁剪这段", "Trim this pause");
                list.Children.Add(Pair(seek, toggle.Pad(5, 0, 0, 0)).Pad(0, 5, 0, 0));
            }
        }

        async void Apply()
        {
            if (working || !plan.Matches(P) || plan.Count == 0) return;
            Pause();
            var before = P;
            var next = before;
            double at = time, mapped = time;
            content.IsEnabled = false;
            bool ok = await RunSpeechJob(progress, async token =>
            {
                progress.Stage(L("正在应用剪辑", "Applying cuts"));
                next = await Task.Run(() => Editing.RemoveRanges(before, plan.Chosen(), at, out mapped), token);
            });
            content.IsEnabled = true;
            if (!ok || history == null || !ReferenceEquals(P, before)) return;
            ClearSpeechReview();
            content.Visibility = Visibility.Collapsed;
            ApplySpeechCuts(next, mapped, plan.Protected, progress);
            var again = Btn(L("返回口播设置", "Back to speech settings"), () => FillDock(leftDock), "Field");
            panel.Children.Add(again.Pad(0, 10, 0, 0));
        }
    }
}
