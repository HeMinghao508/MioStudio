using System.Windows;
using System.Windows.Controls;
using MioStudio.Core;
using MioStudio.Media;
using MioStudio.Transcription;
using MioStudio.UI;

sealed partial class UiScenarios
{
    private static void CheckSpeechTiming()
    {
        static SpeechCutResult Plan(double minimum, double gap, params (int Count, float Probability)[] sequence)
        {
            var pauses = new SpeechPauses(minimum, gap);
            foreach (var (count, probability) in sequence)
                for (int i = 0; i < count; i++) pauses.Add(probability, SileroVad.Frame);
            return pauses.Finish();
        }
        var result = Plan(.6, .22, (10, .98f), (18, .01f), (10, .98f), (30, .01f), (8, .98f));
        CheckThat(result.HasSpeech && result.Cuts.Length == 1 &&
            Math.Abs(result.Cuts[0].Start - (38 * .032 + .11)) < 1e-9 &&
            Math.Abs(result.Cuts[0].End - (68 * .032 - .11)) < 1e-9,
            "Keep short pauses and split the retained gap between the two speech edges");
        var isolate = Plan(.6, .22, (30, 0), (5, .8f), (30, 0), (1, .7f), (30, 0), (5, .9f), (30, 0));
        CheckThat(isolate.Cuts.Length == 4 && isolate.Cuts[0].Start == 0 &&
            isolate.Cuts[1].End < 65 * .032 && isolate.Cuts[2].Start > 66 * .032 &&
            Math.Abs(isolate.Cuts[^1].End - 131 * .032) < 1e-8, "Protect short words and trim outer silence");
        CheckThat(!Plan(.6, .22, (100, 0), (1, .90f), (100, 0)).HasSpeech &&
            Plan(.6, .22, (200, 0)).Cuts.Length == 0, "Silence and isolated false positives cannot erase the project");
        CheckThat(Plan(1, .30, (5, .6f), (31, 0), (5, .7f)).Cuts.Length == 0 &&
            Plan(.6, .20, (5, .6f), (40, .4f), (5, .7f)).Cuts.Length == 0, "Respect threshold and uncertain speech tails");
    }

    async Task CheckSpeechCutAsync(string[] args)
    {
        CheckSpeechTiming();
        var tour = Project();
        var panel = DockPart<ContentControl>(true, "View");
        Button Action(string name) => Buttons(panel).Single(b => Name(b) == name);
        Slider Timing(string name) => Tree(panel).OfType<Slider>().Single(s => Name(s) == name);
        const string title = "智能口播剪辑";
        var shortcut = Buttons(Value<Grid>("workspace")).Single(b => Name(b) == title && !QuickRail().IsAncestorOf(b));
        Hit(shortcut);
        CheckThat(CurrentTab() == "SpeechCut" && Timing("最短停顿").Value == .60 &&
            Timing("保留间隔").Value == .22, "Smart speech cut opens from the timeline with two defaults");
        Run("Commit", tour with { HasAudio = false, SystemAudio = false, Microphone = null }, null!, true);
        CheckThat(!Action("一键裁剪").IsEnabled, "No speech cut without a source");
        Run("Travel", false);
        Run("Commit", tour with { Microphone = new("synthetic.flac") }, null!, true);
        Run("PickItem", Lane.Video, 0);
        Hit(Buttons(DockPart<ContentControl>(false, "View")).Single(b => Name(b) == title));
        CheckThat(Action("一键裁剪").IsEnabled, "Clip panel opens the same tool for microphone recordings");
        Timing("保留间隔").Value = .5;
        Timing("最短停顿").Value = .3;
        CheckThat(Timing("保留间隔").Value == .25 && Timing("保留间隔").Maximum == .25,
            "Shortening the detection threshold clamps the gap");
        Timing("最短停顿").Value = .6;
        Timing("保留间隔").Value = .22;
        await Save("SpeechCut");
        Kit.Prefs.English = true;
        Tab("SpeechCut");
        CheckThat(Action("Trim pauses").IsEnabled && Timing("Minimum pause").Value == .6 &&
            Timing("Keep gap").Value == .22, "English controls and units");
        Kit.Prefs.English = false;
        Run("Travel", false);
        CheckThat(Project() == tour && !File.Exists(SpeechModel.Silero.FilePath),
            "Opening controls does not install a model or edit media");
        int fixture = Array.IndexOf(args, "--vad-fixture");
        if (fixture < 0) return;
        await VerifySileroAsync(Path.GetFullPath(args[fixture + 1]));
    }

    private sealed class CancelSpeech(CancellationTokenSource source) : IProgress<double>
    {
        public void Report(double value)
        {
            if (value > .4) source.Cancel();
        }
    }

    // Optional integration test. Only this explicit fixture mode fetches weights.
    async Task VerifySileroAsync(string directory)
    {
        var path = Path.Combine(directory, "voice.mkv");
        var edges = File.ReadAllLines(Path.Combine(directory, "spans.txt"))
            .Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        await window.OpenAsync(path);
        var original = Project();
        CheckThat(original.Source == path && original.HasAudio, "Generated speech fixture opened");
        var model = SpeechModel.Silero;
        string cache = Path.Combine(directory, Path.GetFileName(model.FilePath));
        if (File.Exists(cache))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(model.FilePath)!);
            File.Copy(cache, model.FilePath);
        }
        var progress = new Progress<double>();
        using (var cancel = new CancellationTokenSource())
        {
            try
            {
                await SpeechCut.AnalyzeAsync(original, .6, .22, new CancelSpeech(cancel), cancel.Token);
                throw new Exception("A cancelled job completed");
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        }
        CheckThat(ReferenceEquals(Project(), original), "Cancellation leaves the current timeline untouched");
        var result = await SpeechCut.AnalyzeAsync(original, .6, .22, progress, default);
        foreach (var (a, b) in result.Cuts) Console.WriteLine($"Cut {a:0.000}–{b:0.000}");
        CheckThat(result.HasSpeech && result.Cuts.Length == 4, "Leading and trailing silence and two long pauses");
        for (int i = 0; i < edges.Length; i += 2)
            CheckThat(result.Cuts.All(c => c.End <= edges[i] || c.Start >= edges[i+1]), $"Preserve utterance {1+i/2}");
        var relaxed = await SpeechCut.AnalyzeAsync(original, .6, .40, progress, default);
        CheckThat(relaxed.Cuts.Length == result.Cuts.Length && result.Cuts.Zip(relaxed.Cuts)
            .All(pair => Math.Abs(pair.First.End - pair.First.Start - (pair.Second.End - pair.Second.Start) - .18) < .0001),
            "Raising the retained gap by 180 ms preserves 180 ms more per pause");
        var longPauses = await SpeechCut.AnalyzeAsync(original, 2, .22, progress, default);
        CheckThat(longPauses.HasSpeech && longPauses.Cuts.Length == 0, "Two-second threshold preserves this entire take");
        var silence = original with { Microphone = new(Path.Combine(directory, "silent.wav")), Clips = [new(0, 3)] };
        var quiet = await SpeechCut.AnalyzeAsync(silence, .6, .22, progress, default);
        CheckThat(!quiet.HasSpeech && quiet.Cuts.Length == 0, "Real model leaves a silent microphone intact");
        Tab("SpeechCut");
        Run("Seek", original.Duration * .9, true);
        await Task.Delay(330);
        var panel = Value<ContentControl>("inspector");
        void ClickCutControl(string label)
        {
            var button = Buttons(panel).Single(b => Name(b) == label);
            window.UpdateLayout();
            button.BringIntoView();
            window.UpdateLayout();
            var center = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), window);
            if (!button.IsVisible || !button.IsEnabled || window.InputHitTest(center) is not DependencyObject hit ||
                !(hit == button || button.IsAncestorOf(hit))) throw new Exception($"Unreachable speech cut control {label}");
            Hit(button);
            window.UpdateLayout();
            if (!OnlyEditorWindow()) throw new Exception($"Unexpected window after clicking {label}");
        }

        async Task WaitForCutAsync()
        {
            var deadline = Environment.TickCount64 + 60_000;
            while (Value<bool>("working") || !Buttons(panel).Any(b => Name(b) == "一键裁剪" && b.IsEnabled))
            {
                if (!OnlyEditorWindow() || !panel.IsVisible) throw new Exception("Speech cut left the inspector");
                if (Environment.TickCount64 >= deadline) throw new TimeoutException("Waiting for the speech cut panel");
                await Task.Delay(20);
            }
            CheckThat(OnlyEditorWindow() && panel.IsVisible && CurrentTab() == "SpeechCut",
                "Speech cut returns to the same panel without a dialog");
        }

        ClickCutControl("预览剪辑");
        ClickCutControl("取消");
        await WaitForCutAsync();
        CheckThat(ReferenceEquals(Project(), original), "Cancelling review leaves all clips intact");

        async Task WaitForIdle()
        {
            long until = Environment.TickCount64 + 30000;
            while (Value<bool>("working") && Environment.TickCount64 < until) await Task.Delay(20);
            if (Value<bool>("working")) throw new TimeoutException("Speech task did not finish");
            window.UpdateLayout();
        }
        ClickCutControl("预览剪辑");
        await WaitForIdle();
        var choices = Value<SpeechReview>("speechReview");
        CheckThat(choices.Count == 4 && ReferenceEquals(Project(), original) && !Value<History>("history").CanUndo,
            "Review lists all four proposed cuts before making any edit");
        ClickCutControl("切换停顿 2");
        ClickCutControl("定位停顿 3");
        double origin = Value<double>("time");
        CheckThat(!choices.Trims(1) && choices.Count == 3 && Math.Abs(origin - choices.Cuts[2].Start) < .0001,
            "Keep a pause and locate another one in source time");
        await Save("SpeechReview");
        var monitor = Value<Slider>("volumeTrack");
        var oldGain = monitor.Value;
        monitor.Value = 0;
        foreach (string mode in new[] { "原片", "剪后", "整片" })
        {
            ClickCutControl(mode);
            var clip = Value<SpeechAudition>("audition");
            CheckThat(ReferenceEquals(Project(), original) && clip.End > clip.Start &&
                (mode == "原片" ? clip.Model == original : Math.Abs(clip.Model.Duration - (original.Duration - choices.Removed)) < 1e-6),
                "Non-destructive audition " + mode);
            await Task.Delay(130);
            ClickCutControl(mode);
            CheckThat(Value<SpeechAudition?>("audition") == null && Value<double>("time") == origin,
                "Stopping the audition restores the original playhead");
        }
        monitor.Value = oldGain;
        Tab("Mixer");
        CheckThat(ReferenceEquals(Value<SpeechReview>("speechReview"), choices) && panel.IsVisible &&
            Value<ContentControl>("inspector").IsVisible, "Audio controls do not lose the choices on the left");
        ClickCutControl("应用剪辑");
        await WaitForIdle();
        CheckThat(Math.Abs(original.Duration - Project().Duration - choices.Removed) < 1e-6 &&
            Value<SpeechReview?>("speechReview") == null && Project().Clips.Any(c =>
                c.In < choices.Cuts[1].Start && c.Out > choices.Cuts[1].End),
            "Only the chosen intervals are removed");
        Run("Travel", false);
        Tab("SpeechCut");
        CheckThat(ReferenceEquals(Project(), original) && !Value<History>("history").CanUndo,
            "The reviewed edit can be undone in one step");

        ClickCutControl("一键裁剪");
        ClickCutControl("取消");
        await WaitForCutAsync();
        CheckThat(ReferenceEquals(Project(), original) && !Value<History>("history").CanUndo,
            "Cancelling in the speech cut panel leaves the original project and undo history untouched");

        ClickCutControl("一键裁剪");
        var bar = Tree(panel).OfType<ProgressBar>().Single();
        var preview = Value<Image>("screen");
        CheckThat(bar is { IsVisible: true, Minimum: 0, Maximum: 100, IsIndeterminate: false } &&
            Window.GetWindow(bar) == window && bar.ActualWidth > 0 &&
            bar.TranslatePoint(new Point(bar.ActualWidth, 0), window).X <= preview.TranslatePoint(new Point(), window).X,
            "Speech cut shows percentage progress inside the panel to the left of the preview");
        bool intermediate = bar.Value is > 0 and < 100;
        Task? screenshot = null;
        void RecordProgress(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            intermediate |= e.NewValue is > 0 and < 100;
            if (e.NewValue is >= 35 and < 95 && screenshot == null)
                screenshot = CaptureAsync("SpeechCutProgress", null, 0);
        }
        bar.ValueChanged += RecordProgress;
        try { await WaitForCutAsync(); }
        finally { bar.ValueChanged -= RecordProgress; }
        if (screenshot != null) await screenshot;
        CheckThat(intermediate, "Speech cut reports intermediate progress before applying the edit");
        var trimmed = Project();
        CheckThat(trimmed.Clips.Length == 3 && trimmed.Duration < original.Duration &&
            Value<double>("time") <= trimmed.Duration, $"Silero VAD {original.Duration:F3}s to {trimmed.Duration:F3}s");
        await Save("SpeechCutResult");
        Run("Travel", false);
        CheckThat(ReferenceEquals(Project(), original) && !Value<History>("history").CanUndo, "One undo restores the entire cut");
        Run("Travel", true);
        CheckThat(ReferenceEquals(Project(), trimmed), "One redo restores the trimmed timeline");
        typeof(StudioWindow).GetField("projectPath", Flags)!.SetValue(window, Path.Combine(ProjectStore.Home, "cut.miostudio"));
        Run("Save", false);
        var saved = ProjectStore.Load(Path.Combine(ProjectStore.Home, "cut.miostudio"));
        CheckThat(saved.Clips.SequenceEqual(trimmed.Clips) && saved.Source == original.Source, "The saved edit references the original source");
        string export = Path.Combine(ProjectStore.Home, "cut.mp4");
        await Exporter.ExportAsync(saved, export, 640, 360, 30, 1, progress, default, hardware: false);
        var media = await MediaProbe.ReadAsync(export);
        CheckThat(media.HasAudio && Math.Abs(media.Duration - saved.Duration) < .05,
            $"Edited MP4 contains audio and matches timeline duration within one frame plus muxing ({media.Duration:F3}s)");
        Run("Travel", false);
        await CheckDuckingAsync(original, result);
    }
}
