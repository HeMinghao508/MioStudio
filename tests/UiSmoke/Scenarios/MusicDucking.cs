using System.Windows;
using System.Windows.Controls;
using MioStudio.Core;
using MioStudio.Media;
using MioStudio.Transcription;

sealed partial class UiScenarios
{
    async Task CheckDuckingAsync(Project source, SpeechCutResult result)
    {
        var audio = Path.Combine(ProjectStore.Home, "Music.flac");
        using (var generate = new MediaProcess(["-f", "lavfi", "-i", "sine=frequency=620:sample_rate=48000:duration=10",
            "-c:a", "flac", audio], default)) generate.Finish(default);
        var cut = result.Cuts[1];
        var music = source with
        {
            Audio = [new(audio, 0, 0, source.Duration, .7, SourceDuration: 10)],
            Pointer = new([], [new((cut.Start + cut.End) / 2, .5f, .5f)], [])
        };
        Run("Commit", music, null!, true);
        Tab("Mixer");
        await Task.Delay(320);
        var left = DockPart<ContentControl>(true, "View");
        var right = DockPart<ContentControl>(false, "View");
        Button Find(ContentControl panel, string label) => Buttons(panel).Single(b => Name(b) == label);
        async Task Idle()
        {
            long deadline = Environment.TickCount64 + 30_000;
            while (Value<bool>("working") && Environment.TickCount64 < deadline) await Task.Delay(15);
            window.UpdateLayout();
            if (Value<bool>("working") || !OnlyEditorWindow()) throw new Exception("Mixer job did not finish inline.");
        }
        const string duck = "配乐自动避让人声";
        Hit(Find(right, duck));
        window.UpdateLayout();
        CheckThat(Value<bool>("working") && !left.IsEnabled && Find(right, "取消").IsEnabled &&
            Tree(right).OfType<ProgressBar>().Single().IsVisible, "Analyze narration inside audio with the opposite panel locked");
        Hit(Find(right, "取消"));
        await Idle();
        CheckThat(ReferenceEquals(Project(), music) && left.IsEnabled && right.IsEnabled,
            "Cancelling ducking leaves the previous mix intact");
        Hit(Find(right, duck));
        await Idle();
        var enabled = Project();
        CheckThat(enabled.Ducking is { Enabled: true, Microphone: false, ReductionDb: 12, Regions.Length: > 0 } &&
            enabled.Audio == music.Audio && enabled.Clips == music.Clips && enabled.SourceGain == music.SourceGain,
            "Silero detects embedded narration without changing clips or faders");
        var envelope = MusicEnvelope.Create(enabled)!;
        CheckThat(envelope.GainAt(AudioMix.Frame(1.3)) < .26 && envelope.GainAt(AudioMix.Frame(4.7)) == 1,
            "Voice lowers the music, long speech gaps restore it");
        var file = Path.Combine(ProjectStore.Home, "mix.miostudio");
        ProjectStore.Save(file, enabled);
        var saved = ProjectStore.Load(file);
        CheckThat(saved.Ducking is { Enabled: true } && saved.Ducking.Regions.SequenceEqual(enabled.Ducking!.Regions),
            "Ducking reopens with the same source-time regions");
        Run("Travel", false);
        CheckThat(ReferenceEquals(Project(), music), "Undo ducking as one edit");
        Run("Travel", true);
        CheckThat(ReferenceEquals(Project(), enabled), "Redo ducking without model inference");

        Hit(Find(left, "预览剪辑"));
        await Idle();
        var plan = Value<SpeechReview>("speechReview");
        CheckThat(left.IsVisible && right.IsVisible && plan.Protected == 1 && !plan.Trims(1) && plan.Count == 3 &&
            ReferenceEquals(Project(), enabled), "Automatically protect a click in the middle of a long silent pause");
        await Save("SpeechAndDucking");
        Hit(Find(left, "切换停顿 2"));
        CheckThat(plan.Trims(1) && plan.Protected == 0, "A protected pause can be explicitly selected");
        Hit(Find(left, "调整参数"));
        CheckThat(Value<SpeechReview?>("speechReview") == null && ReferenceEquals(Project(), enabled),
            "Discarding a preview does not change the mix or edit list");
        Hit(Find(left, "一键裁剪"));
        await Idle();
        CheckThat(Project().Clips.Any(c => c.In < cut.Start && c.Out > cut.End) && Project().Duration < enabled.Duration &&
            Project().Ducking == enabled.Ducking && Project().Audio == music.Audio,
            "Direct trim protects the same click and preserves source-time ducking and music placement");
        Run("Travel", false);
        Hit(Find(left, "预览剪辑"));
        await Idle();
        CheckThat(Value<SpeechReview?>("speechReview") != null, "Review is active before retiming");
        Run("Commit", Editing.RemoveRange(enabled, 0, .1), null!, false);
        window.UpdateLayout();
        CheckThat(Value<SpeechReview?>("speechReview") == null && Find(left, "预览剪辑").IsVisible,
            "An edit to the clip list clears obsolete preview decisions");
        Run("Save", false);
    }
}
