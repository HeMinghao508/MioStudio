using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using MioStudio.Core;
using MioStudio.Media;
using MioStudio.Transcription;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    Button SpeechCutButton(bool compact)
    {
        void Open()
        {
            Pause();
            OpenTab(Tab.SpeechCut);
        }
        var title = Label(Tab.SpeechCut);
        if (compact) return Tool("\uE720", title, Open);
        var button = ActionButton("\uE720", title, Open);
        AutomationProperties.SetName(button, title);
        return button;
    }

    void SpeechCutPanel(StackPanel panel)
    {
        if (speechReview != null)
        {
            ReviewPanel(panel, speechReview);
            return;
        }
        bool available = SpeechAudio.Available(P);
        string source = P.Microphone != null ? L("麦克风", "Microphone") : L("视频原声", "Video audio");
        panel.Children.Add(Txt(available ? L($"{source} · 全片", $"{source} · full timeline")
            : L("没有可分析的人声轨道", "No source audio"), 13, "Text", true).Pad(0, 3, 0, 0));
        panel.Children.Add(Note(available
            ? L("默认保留含点击、拖拽或输入的停顿。可一次撤销。", "Keep pauses with clicks, drags or typing by default. Undo in one step.")
            : L("请使用带原声的视频或有麦克风分轨的录屏。", "Use a video with audio or a recording with a microphone track.")).Pad(0, 5, 0, 0));
        panel.Children.Add(Separator());

        var progress = new SpeechProgress(() => speechJob?.Cancel());
        bool changed = false;
        void ChangedTiming()
        {
            changed = true;
            progress.Reset();
        }
        void Persist()
        {
            if (!changed) return;
            SavePrefs();
            changed = false;
        }
        // Save on leaving or applying, never during a slider drag.
        panel.Unloaded += (_, _) => Persist();
        static string Seconds(double value) => L($"{value:0.00} 秒", $"{value:0.00} s");
        var gap = ValueControl.Create(L("保留间隔", "Keep gap"), Preferences.ShortestGap,
            Preferences.GapLimit(Prefs.MinimumPause), Prefs.KeepGap,
            value => { Prefs.KeepGap = Math.Round(value, 2); ChangedTiming(); },
            Seconds, .01, Preferences.DefaultGap, out var gapSlider);
        var pause = Range(L("最短停顿", "Minimum pause"), Preferences.ShortestPause, Preferences.LongestPause,
            Prefs.MinimumPause, value =>
            {
                Prefs.MinimumPause = Math.Round(value, 2);
                double limit = Preferences.GapLimit(Prefs.MinimumPause);
                if (gapSlider.Value > limit) gapSlider.Value = limit;
                gapSlider.Maximum = limit;
                ChangedTiming();
            }, Seconds, .01, Preferences.DefaultPause);
        panel.Children.Add(pause);
        panel.Children.Add(gap);
        var model = SpeechModel.Silero;
        var hint = Note("");
        void RefreshHint() => hint.Text = File.Exists(model.FilePath)
            ? L("Silero VAD · 音频仅在本机处理", "Silero VAD · Audio stays on this device")
            : L($"首次使用下载 Silero VAD（{model.Size}），音频仅在本机处理。",
                $"First use downloads Silero VAD ({model.Size}). Audio stays on this device.");
        var options = GridOf([0, 7, 0]);
        var review = SpeechButton("\uE768", L("预览剪辑", "Review"), () => Analyze(true), true);
        var apply = SpeechButton("\uE8C6", L("一键裁剪", "Trim pauses"), () => Analyze(false));
        options.Children.Add(review);
        options.Children.Add(apply.At(2));
        options.IsEnabled = apply.IsEnabled = review.IsEnabled = pause.IsEnabled = gap.IsEnabled = available;
        panel.Children.Add(options.Pad(0, 15, 0, 0));
        panel.Children.Add(progress.View.Pad(0, 8, 0, 0));
        async void Analyze(bool previewOnly)
        {
            if (working || !SpeechAudio.Available(P)) return;
            Persist();
            pause.IsEnabled = gap.IsEnabled = false;
            options.Visibility = hint.Visibility = Visibility.Collapsed;
            try { await TrimSpeechAsync(progress, previewOnly); }
            finally
            {
                pause.IsEnabled = gap.IsEnabled = true;
                options.Visibility = hint.Visibility = Visibility.Visible;
                RefreshHint();
            }
        }
        if (available)
        {
            RefreshHint();
            panel.Children.Add(hint);
        }
    }

    static Button SpeechButton(string icon, string label, Action action, bool primary = false)
    {
        var button = ActionButton(icon, label, action, primary);
        button.Padding = new(4, 4, 4, 4);
        button.Height = 33;
        AutomationProperties.SetName(button, label);
        return button;
    }

    async Task TrimSpeechAsync(SpeechProgress progress, bool previewOnly)
    {
        var before = P;
        var next = before;
        double playhead = time, mapped = time;
        double minimum = Prefs.MinimumPause, gap = Prefs.KeepGap;
        SpeechReview? plan = null;
        bool hasSpeech = false;
        bool ok = await RunSpeechJob(progress, async token =>
        {
            var result = await SpeechCut.AnalyzeAsync(before, minimum, gap,
                progress.VadStage(L("正在分析停顿", "Analyzing pauses")), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            hasSpeech = result.HasSpeech;
            if (!hasSpeech || result.Cuts.Length == 0) return;
            plan = new SpeechReview(before, result.Cuts, token);
            if (!previewOnly && plan.Count > 0)
                next = Editing.RemoveRanges(before, plan.Chosen(), playhead, out mapped);
        });
        if (!ok || history == null || !ReferenceEquals(P, before)) return;
        if (plan == null)
        {
            progress.Finish(hasSpeech ? L("没有需要缩短的停顿。", "No long pauses to trim.")
                : L("未检测到口播，已保留全部内容。", "No speech detected. Nothing was trimmed."));
            return;
        }
        if (previewOnly || plan.Count == 0)
        {
            progress.Finish("");
            speechReview = plan;
            timeline.ShowSpeechCuts(plan);
            leftDock.Rendered = null;
            FillDock(leftDock);
            return;
        }
        ApplySpeechCuts(next, mapped, plan.Protected, progress);
    }

    void ApplySpeechCuts(Project next, double mapped, int protectedCount, SpeechProgress progress)
    {
        double removed = P.Duration - next.Duration;
        if (removed <= 0) { progress.Finish(L("已保留全部内容。", "Nothing trimmed.")); return; }
        selection.Clear();
        time = mapped;
        Commit(next);
        timeline.MoveHead(time, true);
        if (rightDock.Page is Tab.Zoom or Tab.Clip or Tab.Audio) rightDock.Page = toolTab;
        FillDock(rightDock);
        rail.Highlight(rightDock.Page);
        string kept = protectedCount > 0 ? L($" 已保护 {protectedCount} 处操作。", $" Protected {protectedCount} pauses.") : "";
        progress.Finish(L($"已缩短 {removed:0.##} 秒，成片时长 {Clock(next.Duration, true)}。",
            $"Trimmed {removed:0.##} s. New length {Clock(next.Duration, true)}.") + kept);
    }
}
