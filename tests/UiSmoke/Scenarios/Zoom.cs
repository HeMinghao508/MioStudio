using System.Windows;
using System.Windows.Controls;
using MioStudio.Media;
using MioStudio.Core;
using MioStudio.Rendering;
using MioStudio.UI;

sealed partial class UiScenarios
{
    async Task CheckRecordingStartAsync()
    {
        var original = Project();
        Directory.CreateDirectory(ProjectStore.Home);
        string CopyVideo(string name)
        {
            var copy = Path.Combine(ProjectStore.Home, name + Path.GetExtension(original.Source));
            File.Copy(original.Source, copy);
            return copy;
        }

        async Task ShowEditor(string capture, bool compact = false)
        {
            window.WindowState = WindowState.Normal;
            window.Width = compact ? window.MinWidth : 1470;
            window.Height = compact ? window.MinHeight : 936;
            await WaitForPreview();
            await Save(capture);
            if (compact) CheckThat(window.ActualWidth < 900, $"{capture} exercises the narrow layout");
        }

        Button Entry(string stage, bool? guide)
        {
            window.UpdateLayout();
            var workspace = Value<Grid>("workspace");
            var button = Buttons(workspace).Single(b => Name(b) == Kit.L("自动运镜", "Auto zoom"));
            var play = Value<Button>("play");
            var playback = (FrameworkElement)play.Parent;
            Rect Area(FrameworkElement e) => e.TransformToAncestor(workspace).TransformBounds(new Rect(e.RenderSize));
            bool Reachable(Button b)
            {
                var center = b.TranslatePoint(new Point(b.ActualWidth / 2, b.ActualHeight / 2), window);
                return b.IsVisible && b.IsEnabled && b.ActualWidth > 0 && b.ActualHeight > 0 &&
                    window.InputHitTest(center) is DependencyObject hit && (b == hit || b.IsAncestorOf(hit));
            }
            var bounds = Area(button);
            bool Separate(FrameworkElement other)
            {
                var overlap = Rect.Intersect(bounds, Area(other));
                return overlap.Width < .5 || overlap.Height < .5;
            }
            CheckThat(Reachable(button) && Reachable(play) && new Rect(workspace.RenderSize).Contains(bounds) &&
                Separate(playback) && Buttons(playback.Parent).Where(b => b != button && b.IsVisible).All(Separate),
                $"{stage} keeps one reachable Auto zoom action clear of playback and timeline buttons");
            var prompts = Tree(button).OfType<TextBlock>().Where(t => t.IsVisible && t.Text.Any(char.IsLetter)).ToArray();
            bool labeled = prompts is [var text] && text.Text == Kit.L("添加自动运镜", "Add auto zoom") &&
                text.ActualWidth > 0 && text.ActualHeight > 0 && bounds.Contains(Area(text));
            CheckThat(guide switch { true => labeled, false => prompts.Length == 0, null => labeled || prompts.Length == 0 },
                $"{stage} uses the expected localized label or compact icon");
            return button;
        }

        var video = CopyVideo("Recording");
        var path = Path.ChangeExtension(video, ".miostudio");
        await window.OpenAsync(video, original.Pointer);
        var start = Project();
        var history = Value<History>("history");
        bool Fresh(Project p) => p.Source == video && p.Scene.Padding == 0 && p.Zooms.Length == 0 &&
            p.Pointer.Clicks.Length > 0 && p.Pointer.Clicks.SequenceEqual(original.Pointer.Clicks);
        CheckThat(Fresh(start) && Fresh(ProjectStore.Load(path)) && !history.CanUndo && !history.CanRedo &&
            !Value<bool>("Dirty"), "Recording opens and saves with clicks intact, no padding, no zooms and no edits");

        await ShowEditor("RecordingStart");
        Entry("New recording", true);
        Run("SwitchLanguage");
        await ShowEditor("RecordingStartEnglish");
        CheckThat(Kit.Prefs.English, "Language change activates English in the rebuilt editor");
        Entry("English recording", true);
        await ShowEditor("RecordingStartEnglishSmall", compact: true);
        Entry("Compact English recording", null);
        Run("SwitchLanguage");
        await ShowEditor("RecordingStartSmall", compact: true);
        CheckThat(!Kit.Prefs.English, "Language change restores Chinese in the narrow editor");
        Entry("Compact Chinese recording", null);

        // Keep enough footage to generate a shot, but trim away every click.
        window.Width = 1470;
        window.Height = 936;
        Run("Seek", start.Pointer.Clicks[^1].Time + 1 / start.Fps, true);
        Value<Timeline>("timeline").TrimToHead(true);
        var trimmed = Project();
        CheckThat(trimmed.Duration >= ZoomSuggestions.MinimumTimeline && trimmed.Pointer.Clicks.Length > 0 &&
            !trimmed.Events(trimmed.Pointer.Clicks, c => c.Time).Any(), "Only the retained footage loses its clicks");
        await Save("RecordingTrimmed");
        Entry("All clicks trimmed", false);
        Run("Travel", false);
        CheckThat(Project() == start && !history.CanUndo, "Undo restores the unedited recording");
        Hit(Entry("Clicks restored", true));
        var generated = Project();
        CheckThat(generated.Zooms.Length > 0 && generated.Zooms.SequenceEqual(Camera.Suggest(start)) &&
            history.CanUndo && !history.CanRedo, "One click adds the suggested camera shots");
        await Save("RecordingAutoZoom");
        Entry("Generated shots", false);
        Run("Travel", false);
        CheckThat(Project() == start && !history.CanUndo && history.CanRedo, "One undo removes all generated shots");
        Entry("Undone shots", true);
        Run("Travel", true);
        CheckThat(Project() == generated && !history.CanRedo, "Redo restores all generated shots");
        Entry("Redone shots", false);
        Run("Save", false);
        await window.OpenAsync(path);
        await ShowEditor("RecordingReopened");
        CheckThat(Project().Zooms.SequenceEqual(generated.Zooms) && Project().Scene.Padding == 0 &&
            Project().Pointer.Clicks.SequenceEqual(original.Pointer.Clicks) && !Value<History>("history").CanUndo,
            "Saved camera shots and source clicks survive reopening");
        Entry("Reopened recording", false);

        await window.OpenAsync(CopyVideo("NoClicks"), original.Pointer with { Clicks = [] });
        await ShowEditor("RecordingNoClicks");
        CheckThat(Project() is { Pointer.Clicks.Length: 0, Pointer.Samples.Length: > 0, Zooms.Length: 0 },
            "Pointer movement alone leaves the zoom track empty");
        Entry("Recording without clicks", false);
    }

    async Task ExportZoomDemoAsync()
    {
        // A reproducible timing review using the synthetic tour, with
        // a short pulse, a constant-scale pan and a three-way blend.
        var demo = Project().WithMotion(MotionMode.Smooth) with
        {
            Camera = new(Connect: true, Motion: MotionMode.Smooth),
            Annotations = [], Pointer = PointerTrack.Empty,
            Zooms = [
                new(1.1, 1.4, 1.65f, .47f, .43f, false),
                new(3.75, 5.4, 1.8f, .36f, .5f, false),
                new(5.45, 6.85, 1.8f, .76f, .5f, false),
                new(6.9, 7.17, 2.2f, .58f, .48f, false),
                new(7.21, 9.9, 1.55f, .43f, .52f, false)
            ],
            Captions = [
                new(.27, 3.15, "短镜头   ·   图层时长 0.30 秒"),
                new(3.6, 6.48, "同倍率平移   ·   间隔 0.05 秒"),
                new(6.57, 9.94, "连续变焦   ·   中间镜头 0.27 秒")
            ]
        };
        var movie = Path.Combine(folder, "ZoomMotion.mp4");
        await Exporter.ExportAsync(demo, movie, 1280, 800, 60, 2, new Progress<double>(), default);
        CheckThat(File.Exists(movie), "Export short and adjacent zoom demo");
    }

    Button ZoomButton(string text) =>
        Buttons(Value<ContentControl>("inspector")).Single(b => b.Content is TextBlock t && t.Text == text);

    async Task CheckZoomAndFramingAsync()
    {
        Tab("Settings");
        Toggle("预览安全区");
        Run("Reveal",Lane.Zoom,0);
        CheckThat(Slots()==0,"No annotation slots on lens panel");
        var originalLens = Project().Zooms[0];
        var neighbor = Project().Zooms[1];
        foreach(float factor in new[]{1.25f, 1.5f, 2f, 2.5f, 3f, 4f})
        {
            Toggle($"{factor:0.##}×");
            CheckThat(Project().Zooms[0]==(originalLens with {Scale=factor}) && Project().Zooms[1]==neighbor,
                $"Change only the selected zoom scale to {factor:0.##}x");
        }
        Run("Travel",false);
        CheckThat(Project().Zooms[0].Scale==3, "One-click magnification has its own undo step");
        for (int j=0;j<5;j++) Run("Travel",false);
        Run("Reveal",Lane.Zoom,0);
        CheckThat(Project().Zooms[0]==originalLens, "Restore original zoom and timing");
        var zoomPanel=(Grid)Value<ContentControl>("inspector").Content;
        var zoomContent=(StackPanel)zoomPanel.Children.OfType<ScrollViewer>().Single().Content;
        var magnification=zoomContent.Children.OfType<StackPanel>().SelectMany(p=>p.Children.OfType<Slider>())
            .Single(b=>Name(b)=="缩放倍率");
        magnification.Value=1.75;
        CheckThat(Project().Zooms[0].Scale==1.75f && ZoomButton("1.25×").Background==ZoomButton("1.5×").Background,
            "Fine zoom adjustments clear preset selection");
        magnification.Value=1.25;
        CheckThat(Project().Zooms[0].Scale==1.25f && ZoomButton("1.25×").Background!=ZoomButton("1.5×").Background,
            "Slider selects matching zoom preset");
        Run("Travel",false);
        Run("Reveal",Lane.Zoom,0);
        Run("Seek",4.98,true);
        await Task.Delay(460);
        await Save("Lens");
        Tab("Settings");
        Toggle("预览安全区");
        Run("Reveal",Lane.Zoom,0);
        Run("SetZoomMode",false);
        var lens=Project().Zooms[0];
        CheckThat(lens.X==.5f && lens.Y==.5f && !lens.Follow,"manual lens centered");
        Run("BeginCanvas",new Point(.45,.47),false);
        Run("DragCanvas",new Point(.60,.58));
        CheckThat(Project().Zooms[0]==lens,"framing remains a draft");
        Run("EndCanvas",new Point(.60,.58));
        CheckThat(Project().Zooms[0].X>.64 && Project().Zooms[0].Y>.60,"manual frame follows drag with grab offset");
        await Save("Framing");
        Run("Travel",false);
        CheckThat(!Project().Zooms[0].Follow, "manual focus");
        Run("Travel",false);
    }
}
