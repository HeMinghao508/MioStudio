using System.Windows;
using System.Windows.Controls;
using MioStudio.Core;
using MioStudio.Media;
using MioStudio.Transcription;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    void DuckingPanel(StackPanel panel)
    {
        var section = Stack().Pad(0, 7, 0, 0);
        var progress = new SpeechProgress(() => speechJob?.Cancel());
        panel.Children.Add(section);
        panel.Children.Add(progress.View);
        Refresh();

        void Refresh()
        {
            section.Children.Clear();
            var setting = P.Ducking;
            bool enabled = setting?.Enabled == true;
            bool ready = P.Audio.Length > 0 && SpeechAudio.Available(P);
            var toggle = Toggle(L("配乐自动避让人声", "Auto-duck music"), enabled, Change);
            toggle.IsEnabled = ready || enabled;
            section.Children.Add(toggle);
            if (enabled)
                section.Children.Add(Range(L("压低幅度", "Reduction"), MusicDucking.MinReduction,
                    MusicDucking.MaxReduction, setting!.ReductionDb, value =>
                    {
                        if (P.Ducking is { Enabled: true } current)
                            Commit(P with { Ducking = current with { ReductionDb = (int)Math.Round(value) } }, "musicDucking");
                    }, value => $"{value:0} dB", 1, MusicDucking.DefaultReduction));
            string source = P.Microphone != null ? L("麦克风", "microphone") : L("视频原声", "source audio");
            string note = !SpeechAudio.Available(P) ? L("没有可分析的人声轨道。", "No narration track available.")
                : P.Audio.Length == 0 ? L("导入配乐后可用。", "Import music to use this.")
                : enabled ? L($"跟随{source}，停顿后平滑恢复。人声轨静音时暂停避让。", $"Follows the {source}. Music recovers after speech. Muting narration bypasses ducking.")
                : setting == null && !File.Exists(SpeechModel.Silero.FilePath)
                    ? L($"首次开启下载 Silero VAD（{SpeechModel.Silero.Size}），在本机分析{source}。",
                        $"First use downloads Silero VAD ({SpeechModel.Silero.Size}) to analyze the {source} locally.")
                    : L($"检测{source}中的人声，自动压低所有配乐。", $"Lower music during speech in the {source}.");
            section.Children.Add(Note(note).Pad(0, 2, 0, 0));
        }

        async void Change(bool enabled)
        {
            if (working) return;
            var before = P;
            progress.Reset();
            if (before.Ducking is { } cached && (!enabled || cached.Microphone == (before.Microphone != null)))
            {
                Commit(before with { Ducking = cached with { Enabled = enabled } });
                Refresh();
                return;
            }
            if (!enabled || !SpeechAudio.Available(before) || before.Audio.Length == 0) { Refresh(); return; }

            // Keep cancel reachable while the remaining mixer controls are locked.
            var blocked = panel.Children.OfType<UIElement>().Where(x => x != progress.View && x.IsEnabled).ToArray();
            foreach (var item in blocked) item.IsEnabled = false;
            VoiceRegion[] regions = [];
            bool ok;
            try
            {
                ok = await RunSpeechJob(progress, async token =>
                {
                    regions = await SpeechCut.NarrationAsync(before,
                        progress.VadStage(L("正在分析人声", "Detecting speech")), token);
                });
            }
            finally
            {
                foreach (var item in blocked) item.ClearValue(IsEnabledProperty);
            }
            if (history == null || !ReferenceEquals(P, before)) return;
            if (ok && regions.Length > 0)
            {
                Commit(before with { Ducking = new(true, before.Microphone != null, regions) });
                progress.Finish("");
            }
            else if (ok) progress.Finish(L("没有检测到人声，配乐未更改。", "No speech detected. Music unchanged."));
            Refresh();
        }
    }
}
