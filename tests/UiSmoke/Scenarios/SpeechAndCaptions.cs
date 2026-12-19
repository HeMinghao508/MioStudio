using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using MioStudio.Media;
using MioStudio.Core;
using MioStudio.Transcription;
using MioStudio.UI;

sealed partial class UiScenarios
{
    StackPanel SpeechPanel() => (StackPanel)Buttons(DockPart<ContentControl>(true, "View"))
        .Single(b => Name(b) == "本地语音识别").Parent;
    Button? SpeechButton(string label) => Buttons(SpeechPanel()).SingleOrDefault(b => Name(b) == label);
    bool OnlyEditorWindow() => Application.Current.Windows.Count == 1 && Application.Current.Windows[0] == window;

    void ClickSpeechButton(string label)
    {
        var button = SpeechButton(label) ?? throw new Exception($"Missing speech control {label}");
        window.UpdateLayout();
        button.BringIntoView();
        window.UpdateLayout();
        var center = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), window);
        if (!button.IsVisible || !button.IsEnabled || window.InputHitTest(center) is not DependencyObject hit ||
            !(hit == button || button.IsAncestorOf(hit))) throw new Exception($"Unreachable speech control {label} at {center}");
        Hit(button);
        window.UpdateLayout();
        if (!OnlyEditorWindow()) throw new Exception($"Unexpected dialog after clicking {label}");
    }

    async Task OpenSpeechPanelAsync()
    {
        ClickSpeechButton("本地语音识别");
        await Task.Delay(330);
        window.UpdateLayout();
        CheckThat(OnlyEditorWindow() && SpeechButton("Tiny") is { IsVisible: true } && Window.GetWindow(SpeechPanel()) == window,
            "Local transcription opens inside the editor");
    }

    async Task CheckSpeechModelsAsync(string[] args)
    {
        var tour = Project();
        await WaitForPreview();
        var captions = DockPart<ContentControl>(true, "View");
        var right = DockPart<ContentControl>(false, "View");
        async Task ClosePanel()
        {
            var prior = right.Content;
            ClickSpeechButton("本地语音识别");
            await Task.Delay(100);
            CheckThat(OnlyEditorWindow() && SpeechButton("Tiny") == null && captions.IsVisible &&
                Buttons(captions).Any(b => Name(b) == "添加") && ReferenceEquals(prior, right.Content),
                "Collapsing transcription keeps the caption editor and right inspector intact");
        }
        void CheckLayout()
        {
            window.UpdateLayout();
            Rect Bounds(FrameworkElement item) => item.TransformToAncestor(window).TransformBounds(new Rect(item.RenderSize));
            var inline = Bounds(SpeechPanel());
            var left = Bounds(captions);
            var preview = Bounds(Value<Image>("screen"));
            Console.WriteLine($"Caption layout at {window.Width}px: panel {left}, speech {inline}, preview {preview}");
            CheckThat(OnlyEditorWindow() && captions.IsVisible && captions.IsAncestorOf(SpeechPanel()) &&
                inline.Width > 0 && inline.Left >= left.Left - 1 && inline.Right <= left.Right + 1 &&
                preview.Width > 0 && inline.Right <= preview.Left && SpeechButton("Tiny") is { IsVisible: true },
                $"Transcription expands within the left caption panel at {window.Width}px");
        }
        Tab("Captions");
        await Task.Delay(330);
        var rightContent = right.Content;
        var stage = (Grid)Value<Image>("screen").Parent;
        double width = stage.ActualWidth;
        await OpenSpeechPanelAsync();
        CheckLayout();
        CheckThat(right.IsVisible && ReferenceEquals(rightContent, right.Content) && Math.Abs(width - stage.ActualWidth) < 1,
            "Expanding transcription preserves the right inspector and preview width");
        string[] choices = ["Tiny", "Small", "本地文件…", "自动", "中文", "English", "本地语音识别", "下载 Tiny"];
        CheckThat(choices.All(label => SpeechButton(label) is { IsEnabled: true }), "Tiny is the default download in the model list");
        ClickSpeechButton("Small");
        ClickSpeechButton("中文");
        CheckThat(SpeechButton("下载 Small") is { IsEnabled: true } && !Directory.Exists(Path.Combine(ProjectStore.Home, "Models")),
            "Switching model and language does not start a download");
        var stored = ProjectStore.LoadPreferences();
        CheckThat(stored.Language == "zh" && stored.Model == SpeechModel.Small.FilePath,
            "The selected model and language persist");
        await Save("Speech");
        window.Width = 860;
        window.Height = 574;
        await Task.Delay(330);
        CheckLayout();
        ClickSpeechButton("English");
        CheckThat(ProjectStore.LoadPreferences().Language == "en", "English remains selectable in the narrow editor");
        ClickSpeechButton("自动");
        ClickSpeechButton("Tiny");
        CheckThat(ProjectStore.LoadPreferences().Language == "auto" && !File.Exists(SpeechModel.Tiny.FilePath),
            "Returning to automatic language detection leaves Tiny uninstalled");
        await Save("SpeechSmall");
        await ClosePanel();
        window.Width = 1470;
        window.Height = 936;
        Hit(Buttons(right).Single(b => Name(b) == "收起面板"));
        await Task.Delay(330);
        width = stage.ActualWidth;
        await OpenSpeechPanelAsync();
        CheckLayout();
        CheckThat(!right.IsVisible && Math.Abs(width - stage.ActualWidth) < 1,
            "Transcription leaves a closed right inspector closed");
        await Save("SpeechLeft");
        var section = SpeechPanel();
        Tab("Mixer");
        await Task.Delay(330);
        CheckLayout();
        CheckThat(right.IsVisible && ReferenceEquals(section, SpeechPanel()) && Buttons(right).Any(b => Name(b) == "导入音频"),
            "Opening audio preserves the expanded model list in captions");
        await ClosePanel();
        var local = Path.Combine(ProjectStore.Home, "external.bin");
        Kit.Prefs.Model = local;
        await OpenSpeechPanelAsync();
        CheckThat(SpeechButton("重新选择文件") is { IsEnabled: true }, "Missing custom files do not start a download");
        await ClosePanel();
        File.WriteAllText(local, "stub");
        await OpenSpeechPanelAsync();
        CheckThat(SpeechButton("生成字幕") is { IsEnabled: true }, "Local files bypass download");
        await ClosePanel();
        File.Delete(local);
        Kit.Prefs.Model = SpeechModel.Tiny.FilePath;
        CheckThat(ReferenceEquals(Project(), tour) && !Value<History>("history").CanUndo,
            "Changing transcription preferences leaves the project untouched");
        int fixture = Array.IndexOf(args, "--speech-fixture");
        if (fixture >= 0) await CheckSpeechRecognitionAsync(Path.GetFullPath(args[fixture + 1]));
    }

    async Task CheckSpeechRecognitionAsync(string directory)
    {
        var model = SpeechModel.Tiny;
        Directory.CreateDirectory(Path.GetDirectoryName(model.FilePath)!);
        File.Copy(Path.Combine(directory, "ggml-tiny.bin"), model.FilePath);
        var path = Path.Combine(directory, "voice.mkv");
        await window.OpenAsync(path);
        window.WindowState = WindowState.Normal;
        window.Width = 1470;
        window.Height = 936;
        var original = Project();
        CheckThat(original.Source == path && original.HasAudio && original.Captions.Length == 0,
            "Opened the generated voice fixture with an empty caption track");
        // Raw media is unsaved. Keep the test project exclusively in the isolated profile.
        typeof(StudioWindow).GetField("projectPath", Flags)!.SetValue(window, Path.Combine(ProjectStore.Home, "voice.miostudio"));
        Run("Save", false);
        Tab("Captions");
        await Task.Delay(330);
        await OpenSpeechPanelAsync();
        async Task WaitUntilReady(string operation)
        {
            var deadline = Environment.TickCount64 + 120_000;
            while (Value<bool>("working") || SpeechButton("生成字幕") is not { IsEnabled: true, IsVisible: true })
            {
                if (!OnlyEditorWindow() || !SpeechPanel().IsVisible) throw new Exception($"Unexpected window during {operation}");
                if (Environment.TickCount64 >= deadline) throw new TimeoutException(operation);
                await Task.Delay(20);
            }
            CheckThat(OnlyEditorWindow() && SpeechPanel().IsVisible, $"{operation} leaves the speech panel ready");
        }
        await WaitUntilReady("Tiny verification");
        CheckThat(await model.IsInstalledAsync(default), "Installed Tiny matches its published checksum");
        ClickSpeechButton("生成字幕");
        ClickSpeechButton("取消");
        await WaitUntilReady("Cancellation");
        CheckThat(ReferenceEquals(Project(), original) && !Value<History>("history").CanUndo,
            "Cancelling transcription leaves the original timeline untouched");

        ClickSpeechButton("生成字幕");
        var progress = Tree(SpeechPanel()).OfType<ProgressBar>().Single();
        CheckThat(progress is { IsVisible: true, Minimum: 0, Maximum: 100, IsIndeterminate: false } &&
            DockPart<ContentControl>(true, "View").IsAncestorOf(progress) &&
            !DockPart<ContentControl>(false, "View").IsAncestorOf(progress),
            "Speech progress is shown inside the left caption panel as a percentage");
        var readings = new List<double> { progress.Value };
        void RecordProgress(object sender, RoutedPropertyChangedEventArgs<double> e) => readings.Add(e.NewValue);
        progress.ValueChanged += RecordProgress;
        try
        {
            await Save("SpeechProgress");
            await WaitUntilReady("Transcription");
        }
        finally { progress.ValueChanged -= RecordProgress; }
        Console.WriteLine("Speech progress (%) " + string.Join(", ", readings.Select(v => v.ToString("0.##"))));
        CheckThat(readings.Any(v => v is > 0 and < 100), "Transcription reports intermediate progress");
        var generated = Project().Captions;
        CheckThat(generated.Length > 0 && generated.All(c => c.End > c.Start && !string.IsNullOrWhiteSpace(c.Text)),
            $"Generated {generated.Length} timed captions");
        await Save("SpeechResult");
        Run("Travel", false);
        CheckThat(ReferenceEquals(Project(), original) && !Value<History>("history").CanUndo,
            "One undo removes the generated captions");
    }

    async Task CheckCaptionCardsAsync(bool exportSample)
    {
        var beforeCards = Project();
        var timed = new Caption(.25, 1.53, "Look at this.")
            { Beats = [new(0, 0), new(5, .17), new(8, .34)] };
        var demo = beforeCards with
        {
            Captions = [timed, new(1.77, 2.5, "MioStudio"), new(2.5, 3.87, "光标移动更自然。"),
                new(4.15, 5.12, "物理阴影"), new(5.12, 6.20, "快速标注")],
            Zooms = [], Annotations = [], Clips = [new(0, 6.6)]
        };
        Run("Commit", demo, null!, false);
        Run("Reveal", Lane.Caption, 2);
        var panel = Value<ContentControl>("inspector");
        Slider Control(string label) => Tree(panel).OfType<Slider>().Single(x => Name(x) == label);
        Button[] BackgroundColors() => Buttons(panel).Where(b => Name(b).StartsWith("背景色 #", StringComparison.Ordinal)).ToArray();
        string? SelectedBackground() => BackgroundColors().SingleOrDefault(b =>
            b.Content is Border { BorderThickness.Left: 3 })?.Tag as string;
        bool HasWordSwitch() => Buttons(panel).Any(b => Name(b) == "逐词滑动");
        void RoundTrip(string name)
        {
            var project = Project();
            var preset = StylePreset.Take(project);
            CheckThat(preset.Apply(beforeCards).CaptionStyle == project.CaptionStyle, $"{name} preset round trip");
            var file = Path.Combine(ProjectStore.Home, name + ".miostudio");
            ProjectStore.Save(file, project);
            var loaded = ProjectStore.Load(file);
            CheckThat(loaded.CaptionStyle == project.CaptionStyle && loaded.Captions[0].Beats!.SequenceEqual(timed.Beats!),
                $"Reopening {name} keeps the caption style and speech timing");
        }

        CheckThat(!Project().CaptionStyle.IsSliding && !HasWordSwitch(), "Classic captions hide the word switch");
        Toggle("滑动");
        var initial = Project().CaptionStyle;
        CheckThat(initial is { IsSliding: true, WordSlide: false, Card.Y: .65f, Card.BackgroundColor: null } &&
            HasWordSwitch(), "Sliding starts with whole captions and an automatic background");
        CheckThat(Control("背景不透明度") is { Minimum: 0, Maximum: 1 } && Control("背景不透明度").Value == initial.Card.Background,
            "The slide background opacity slider covers the full range");
        window.UpdateLayout();
        var colors = BackgroundColors();
        CheckThat(colors.Length == 8 && colors.All(b => b.IsVisible && b.IsEnabled) &&
            colors.Select(b => b.Tag).SequenceEqual(Buttons(panel).Where(b => Name(b).StartsWith('#')).Select(b => b.Tag)) &&
            colors.Select(b => b.TranslatePoint(new Point(), panel).Y).Distinct().Count() == 1 &&
            !Buttons(panel).Any(b => Name(b) == "选择背景色") &&
            !Tree(panel).OfType<TextBox>().Any(t => Name(t) == "背景色"),
            "Background and text use matching swatch rows without a custom color picker");
        var legacy = initial with { Card = initial.Card with { BackgroundColor = "#FFDF8F" } };
        Run("Commit", Project() with { CaptionStyle = legacy }, null!, true);
        RoundTrip("cards-legacy-color");
        CheckThat(SelectedBackground() == null && Project().CaptionStyle == legacy,
            "Opening the palette preserves a legacy color outside the available swatches");
        Run("Travel", false);
        Toggle("背景色 #FFCE53");
        var colored = Project().CaptionStyle;
        CheckThat(colored == (initial with { Card = initial.Card with { BackgroundColor = "#FFCE53" } }) &&
            SelectedBackground() == "#FFCE53", "Choosing a background leaves text and classic captions unchanged");
        Control("背景不透明度").Value = .84;
        var sentence = Project().CaptionStyle;
        CheckThat(sentence == (colored with { Card = colored.Card with { Background = .84f } }),
            "Slide opacity changes independently of its color");
        Run("Travel", false);
        CheckThat(Project().CaptionStyle == colored, "Undo opacity while keeping the selected background");
        Run("Travel", false);
        CheckThat(Project().CaptionStyle == initial && SelectedBackground() == null, "Undo color restores automatic contrast");
        Run("Travel", true);
        Run("Travel", true);
        CheckThat(Project().CaptionStyle == sentence && SelectedBackground() == "#FFCE53",
            "Redo restores the selected background and its highlighted swatch");
        Run("Seek", 3.13, true);
        await WaitForPreview();
        window.UpdateLayout();
        Control("背景不透明度").BringIntoView();
        await Save("SlideCaption");
        RoundTrip("cards-slide");

        var reset = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = UIElement.MouseLeftButtonDownEvent };
        typeof(MouseButtonEventArgs).GetProperty(nameof(reset.ClickCount))!.SetValue(reset, 2);
        Tree(panel).OfType<TextBlock>().Single(t => t.Text == "背景色").RaiseEvent(reset);
        CheckThat(Project().CaptionStyle.Card is { BackgroundColor: null, Background: .84f },
            "Double-click restores automatic color without resetting opacity");
        Run("Travel", false);
        CheckThat(Project().CaptionStyle == sentence, "Undo restores the caption background color");

        Toggle("逐词滑动");
        var words = Project().CaptionStyle;
        CheckThat(words is { IsSliding: true, WordSlide: true } && words.Card == sentence.Card,
            "Word-by-word animation keeps the whole-caption styling");
        Run("Travel", false);
        CheckThat(Project().CaptionStyle == sentence, "Word animation can be undone in one step");
        Run("Travel", true);
        CheckThat(Project().CaptionStyle == words, "Redo restores word animation");
        await Save("WordSlide");
        Control("字号").Value = 75;
        Toggle("常规");
        CheckThat(Project().CaptionStyle is { IsSliding: false, WordSlide: true } && !HasWordSwitch() &&
            Project().CaptionStyle.Size == beforeCards.CaptionStyle.Size,
            "Classic styling stays intact while remembering the word switch");
        RoundTrip("cards-classic");
        Control("字号").Value = 55;
        Toggle("滑动");
        CheckThat(Project().CaptionStyle is { IsSliding: true, WordSlide: true, Size: 55, Card.Size: 75 } &&
            SelectedBackground() == "#FFCE53", "Slide and classic modes keep independent styles");
        Toggle("逐词滑动");
        CheckThat(Project().CaptionStyle is { IsSliding: true, WordSlide: false, Card.Background: .84f },
            "Turning off word animation keeps whole-caption sliding active");
        Toggle("逐词滑动");
        RoundTrip("cards");
        Run("Reveal", Lane.Caption, 0);
        var field = Tree(panel).OfType<TextBox>().Single(t => t.Text == timed.Text);
        field.Text = "Replace words";
        CheckThat(Project().Captions[0].Beats == null, "Text changes drop stale speech offsets");
        if (exportSample)
        {
            foreach (var (name, style) in new[] { ("SlideCaption", sentence), ("WordSlide", words) })
            {
                var sample = demo with { CaptionStyle = style, HasAudio = false, Sounds = new(), Audio = [] };
                var path = Path.Combine(folder, name + ".mp4");
                await Exporter.ExportAsync(sample, path, 1280, 800, 60, 2, new Progress<double>(), default, hardware: false);
                CheckThat(new FileInfo(path).Length > 0, $"Exported {name} sample");
            }
        }
        while (Value<History>("history").CanUndo) Run("Travel", false);
        CheckThat(Project() == beforeCards, "All subtitle changes can be undone");
    }
}
