using System.Windows;
using System.Windows.Controls;
using MioStudio.Core;

sealed partial class UiScenarios
{
    async Task CheckKeyDisplayAsync(bool exportSample)
    {
        // Simulate the editor hand-off with fixed keycap labels. No input devices are sampled.
        var source = Project().Source;
        Directory.CreateDirectory(ProjectStore.Home);
        var video = Path.Combine(ProjectStore.Home, "keys" + Path.GetExtension(source));
        var path = Path.ChangeExtension(video, ".miostudio");
        File.Copy(source, video);
        KeyEvent[] shortcuts = [new(2.5, "Ctrl + C")];
        KeyEvent[] display = [new(.5, "F6"), new(1.5, "Space"), shortcuts[0], new(3.5, "Shift + F8"),
            new(4.5, "Tab"), new(5.5, "Ctrl + Alt + F9")];
        var track = new PointerTrack([], [], shortcuts) { DisplayKeys = display, Taps = display.Select(k => k.Time).ToArray() };
        await window.OpenAsync(video, track);
        var original = Project();
        var first = ProjectStore.Load(path);
        CheckThat(first is { Cursor.ShowKeys: true, ShowAllKeys: true } && first.DisplayedKeys.SequenceEqual(display) &&
            first.Pointer.Keys.SequenceEqual(shortcuts) && first.Pointer.Taps.SequenceEqual(track.Taps) &&
            original.DisplayedKeys.SequenceEqual(display) && !Value<History>("history").CanUndo,
            "An opted-in recording saves all keycaps and the separate shortcut track before any edits");

        window.WindowState = WindowState.Normal;
        window.Width = 1470;
        window.Height = 680;
        Tab("Input");
        await WaitForPreview();
        ContentControl Pane() => Value<ContentControl>("inspector");
        Button Control(string name) => Buttons(Pane()).Single(b => Name(b) == name);
        Button? Entry(string text) => Buttons(Pane()).SingleOrDefault(b => Tree(b).OfType<TextBlock>().Any(t => t.Text == text));
        Slider? Margin() => Tree(Pane()).OfType<Slider>().SingleOrDefault(s => Name(s) == "顶部边距");
        void Reach(FrameworkElement item)
        {
            window.UpdateLayout();
            item.BringIntoView();
            window.UpdateLayout();
            var center = item.TranslatePoint(new Point(item.ActualWidth / 2, item.ActualHeight / 2), window);
            if (!item.IsVisible || !item.IsEnabled || window.InputHitTest(center) is not DependencyObject hit ||
                !(item == hit || item.IsAncestorOf(hit))) throw new Exception($"Unreachable key display control at {center}");
        }
        void Click(Button button)
        {
            Reach(button);
            Hit(button);
        }
        void Jump(KeyEvent key)
        {
            Click(Entry(key.Text) ?? throw new Exception("Missing keycap row"));
            double time = Value<double>("time");
            CheckThat(time >= key.Time && time < key.Time + .8, "A keycap row seeks to its visible interval");
        }

        CheckThat(Margin() == null && display.All(key => Entry(key.Text) != null),
            "The list includes individual keys and chords, without an island slider in drift mode");
        Jump(display[^1]);
        CheckThat(Tree(Pane()).OfType<ScrollViewer>().First().VerticalOffset > 0,
            "The inspector scrolls to a lower keycap row in a short window");
        Click(Control("显示所有按键"));
        CheckThat(!Project().ShowAllKeys && Project().Cursor.ShowKeys && Project().DisplayedKeys.SequenceEqual(shortcuts) &&
            Entry(shortcuts[0].Text) != null && Entry(display[0].Text) == null && Project().Pointer == original.Pointer,
            "Filtering to shortcuts leaves both recorded tracks intact");
        Run("Travel", false);
        CheckThat(Project() == original && Entry(display[0].Text) != null, "Undo restores the complete keycap list");
        Click(Control("显示快捷键"));
        CheckThat(!Project().Cursor.ShowKeys && Project().Pointer == original.Pointer, "Hiding the overlay retains its source");
        Run("Travel", false);
        window.Height = 936;
        Jump(display[0]);
        Tree(Pane()).OfType<ScrollViewer>().First().ScrollToTop();
        await Save("KeyDisplay");

        Click(Control("灵动岛"));
        var island = Project();
        var margin = Margin() ?? throw new Exception("Missing island top margin");
        Reach(margin);
        margin.Value = 120;
        CheckThat(Project().Shortcuts == (island.Shortcuts with { IslandTopMargin = 120 }),
            "The top margin changes independently of island size and motion");
        Run("Travel", false);
        CheckThat(Project() == island, "One undo restores the original island spacing");
        Run("Travel", true);
        Jump(display[3]);
        Tree(Pane()).OfType<ScrollViewer>().First().ScrollToTop();
        CheckThat(Margin()?.Value == 120, "Redo restores the margin slider");
        await Save("IslandMargin");
        if (exportSample)
        {
            var sample = Project() with { Clips = [new(0, 6.6)], HasAudio = false, SystemAudio = false, Sounds = new(), Audio = [] };
            var output = Path.Combine(folder, "KeyDisplay.mp4");
            await MioStudio.Media.Exporter.ExportAsync(sample, output, 1280, 800, 60, 2, new Progress<double>(), default, hardware: false);
            CheckThat(new FileInfo(output).Length > 0, "Exported all-key island sample");
        }
        Run("Save", false);
        await window.OpenAsync(path);
        CheckThat(Project() is { Cursor.ShowKeys: true, ShowAllKeys: true, Shortcuts: { Animation: "island", IslandTopMargin: 120 } } &&
            Project().DisplayedKeys.SequenceEqual(display) && Project().Pointer.Keys.SequenceEqual(shortcuts) &&
            !Value<History>("history").CanUndo, "Reopening restores the island and the selected key display mode");

        var prefs = ProjectStore.LoadPreferences();
        prefs.Styles["keys"] = StylePreset.Take(Project());
        ProjectStore.SavePreferences(prefs);
        var recipient = original with { ShowAllKeys = false, Cursor = original.Cursor with { ShowKeys = false } };
        var styled = ProjectStore.LoadPreferences().Styles["keys"].Apply(recipient);
        CheckThat(styled.Shortcuts == Project().Shortcuts && !styled.Cursor.ShowKeys && !styled.ShowAllKeys &&
            styled.Pointer == recipient.Pointer, "Presets carry island spacing without enabling display or transferring recorded input");

        Tab("Input");
        var single = Project() with { Pointer = new PointerTrack([], [], []) { DisplayKeys = [display[0]] } };
        Run("Commit", single, null!, true);
        Click(Control("显示所有按键"));
        Click(Control("显示所有按键"));
        CheckThat(Project().ShowAllKeys && Entry(display[0].Text) != null,
            "A recording containing only a single key can return from an empty shortcut filter");
        KeyEvent[] many = Enumerable.Range(0, 123).Select(i => new KeyEvent(i * .05, $"F{i % 12 + 1}")).ToArray();
        Run("Commit", single with { Pointer = single.Pointer with { DisplayKeys = many } }, null!, true);
        Click(Control("下一页"));
        Click(Control("下一页"));
        CheckThat(!Control("下一页").IsEnabled && Control("上一页").IsEnabled,
            "Key display can page past 120 events and stops at the final page");
        Jump(many[^1]);
        Click(Control("上一页"));
        CheckThat(Control("下一页").IsEnabled && Control("上一页").IsEnabled, "Previous page returns to the middle");
        while (Value<History>("history").CanUndo) Run("Travel", false);
    }
}
