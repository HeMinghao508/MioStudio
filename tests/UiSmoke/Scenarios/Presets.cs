using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using MioStudio.Core;
using MioStudio.UI;

sealed partial class UiScenarios
{
    async Task CheckPresetsAsync()
    {
        var beforeStyle = Project();
        var presetPrefs = Kit.Prefs;
        bool legacy = Environment.GetCommandLineArgs().Contains("--legacy-profile");
        var panel = PresetPanel();
        Button Control(string label) => PresetControl(panel, label);
        TextBox Input() => Tree(panel).OfType<TextBox>().Single(t => Name(t) == "预设名称");
        void Rename(string title)
        {
            var input = Input();
            Tree(panel).OfType<TextBox>().Single(t => t != input).Text = title;
            ClickVisible(Control("确定"));
        }
        void ClickVisible(Button button) => ClickPanelButton(panel, button);
        void ClosePanel()
        {
            Press(panel, Key.Escape);
            if (CurrentMenuPanel() != null) throw new Exception("Escape did not dismiss the preset panel");
        }
        IEnumerable<Grid> PersonalRows() => Tree(panel).OfType<Grid>()
            .Where(g => g.Tag is string key && presetPrefs.Styles.ContainsKey(key));
        Button RowAction(string title, string action)
        {
            var row = PersonalRows().Single(r => Buttons(r).Any(b => Name(b) == title));
            return Buttons(row).Single(b => Name(b) == action);
        }
        void CheckOrder(string reason, params string[] names)
        {
            var rows = PersonalRows().Select(row => Buttons(row).Single(b => names.Contains(Name(b))));
            CheckThat(rows.Select(Name).SequenceEqual(names), reason);
        }
        void CreateStyle(string title)
        {
            panel = PresetPanel();
            Input().Text = title;
            ClickVisible(Control("保存"));
            if (CurrentMenuPanel() != null) throw new Exception("Saving a preset did not close the list");
        }
        Press(Control("无留白"), Key.Delete);
        CheckThat(presetPrefs.UseDefaultPreset == !legacy && CurrentMenuPanel() == panel && Input().Text == "预设 1" &&
            Control("无留白").IsVisible && Tree(panel).OfType<TextBlock>().Single(t => t.Text == "内置").IsVisible &&
            !Buttons(panel).Any(b => Name(b) is "默认" or "删除" or "确认删除" or "恢复默认外观" or "保存与管理预设…") &&
            !Tree(panel).OfType<TextBlock>().Any(t => t.Text is "恢复默认外观" or "保存与管理预设…"),
            "The editor offers a single built-in 无留白 on an empty preset list");
        await Save("PresetMenu");
        ClosePanel();
        presetPrefs.English = true;
        panel = PresetPanel();
        CheckThat(Control("No padding").IsVisible && !Buttons(panel).Any(b => Name(b) == "Default") &&
            Control("Save").IsEnabled, "The preset panel follows the UI language");
        ClosePanel();
        presetPrefs.English = false;
        var sounds = new ActionSounds(true, true, "mechanical", .62f, .37f);
        var framed = beforeStyle.Scene with { Aspect = .8, CropLeft = .125f, CropTop = .25f, CropAspect = null,
            Border = true, BorderColor = "#4983BC", BorderWidth = 4.5f, BorderOpacity = .5f };
        Run("Commit", beforeStyle with { Sounds = sounds, Scene = framed }, null!, true);
        CreateStyle("软件演示");
        var saved = ProjectStore.LoadPreferences().Styles;
        CheckThat(saved["All1"].Sounds == sounds, "Saved both effects to the settings file");
        Run("Travel", false);
        presetPrefs.Styles = saved;
        ApplyPreset("软件演示");
        CheckThat(Project().Sounds == sounds && Project().Pointer == beforeStyle.Pointer, "Apply restores audio but keeps recorded events");
        CheckThat(saved["All1"].IncludesFraming && Project().Scene == framed,
            "A new preset restores the canvas border, color, thickness, opacity and off-center free crop");
        Run("Travel", false);
        CheckThat(Project() == beforeStyle, "Preset application undoes framing and sound in one step");
        panel = PresetPanel();
        CheckThat(Input().Text == "预设 2", "The save field suggests the next free preset name");
        CheckThat(Control("软件演示").ToolTip is string tip && tip.Contains("机械 62%") && tip.Contains("键盘 37%"),
            "Preset audio details on hover");
        Input().Text = " 软件演示 ";
        ClickVisible(Control("保存"));
        CheckThat(panel.IsVisible && presetPrefs.Styles.Count == 1, "Duplicate names do not overwrite");
        ClickVisible(Control("重命名"));
        Rename("设计稿");
        CheckThat(ProjectStore.LoadPreferences().Styles["All1"] is { Name:"设计稿", Sounds.MouseVolume:.62f },
            "Rename retains the saved sound");
        ClickVisible(Control("更新为当前设置"));
        ClickVisible(Control("取消"));
        CheckThat(presetPrefs.Styles["All1"].Sounds == sounds, "Cancelled update keeps the prior mix");
        ClickVisible(Control("更新为当前设置"));
        using (var locked = File.OpenRead(Path.Combine(ProjectStore.Home, "settings.json")))
            ClickVisible(Control("确认更新"));
        CheckThat(presetPrefs.Styles["All1"].Sounds == sounds && ProjectStore.LoadPreferences().Styles["All1"].Sounds == sounds &&
            Tree(panel).OfType<TextBlock>().Any(t => t.Text.StartsWith("无法写入设置") && t.Visibility == Visibility.Visible),
            "Failed write keeps both copies and offers a retry");
        ClickVisible(Control("确认更新"));
        var updated = ProjectStore.LoadPreferences().Styles["All1"];
        CheckThat(updated.Sounds == beforeStyle.Sounds && updated.Apply(beforeStyle with { Scene = framed }).Scene == beforeStyle.Scene,
            "Update captures current mix, original aspect and full source frame");
        ClickVisible(Control("删除"));
        CheckThat(presetPrefs.Styles.Count == 1, "Deletion requires confirmation");
        ClickVisible(Control("确认删除"));
        CheckThat(ProjectStore.LoadPreferences().Styles.Count == 0, "Confirmed deletion persists");
        ClosePanel();
        presetPrefs.Styles["All4"] = new StylePreset(Camera: new(Blur: 1.25f));
        ApplyPreset("预设 4");
        CheckThat(Project().Camera.Blur == 1.25f && Project().Sounds == beforeStyle.Sounds,
            "Legacy numbered slot works without clearing sounds");
        Run("Travel", false);
        presetPrefs.Styles["All2"] = new StylePreset(Name: "旧版");
        CreateStyle("测试甲");
        CreateStyle("测试乙");
        presetPrefs.Styles = ProjectStore.LoadPreferences().Styles;
        panel = PresetPanel();
        CheckOrder("Recent saves first after reload, including legacy fallbacks", "测试乙", "测试甲", "旧版", "预设 4");
        ClickVisible(RowAction("测试甲", "重命名"));
        Rename("改名");
        CheckOrder("Rename keeps the previous position", "测试乙", "改名", "旧版", "预设 4");
        ClickVisible(RowAction("预设 4", "更新为当前设置"));
        ClickVisible(Control("确认更新"));
        CheckOrder("Updating an old preset moves it to the top", "预设 4", "测试乙", "改名", "旧版");
        ClickVisible(RowAction("改名", "删除"));
        CheckThat(!Control("保存").IsEnabled, "Save cannot recreate a preset during confirmation");
        ClickVisible(Control("取消"));
        CheckOrder("Cancel keeps all rows", "预设 4", "测试乙", "改名", "旧版");
        Press(Control("改名"), Key.Delete);
        CheckThat(Control("确认删除").IsVisible && !Control("保存").IsEnabled, "Delete opens confirmation inline");
        Press(Control("确认删除"), Key.Escape);
        CheckThat(CurrentMenuPanel() == panel && Control("保存").IsEnabled && presetPrefs.Styles.Count == 4,
            "Escape cancels without closing the panel or writing changes");
        ClickVisible(RowAction("改名", "删除"));
        using (var locked = File.OpenRead(Path.Combine(ProjectStore.Home, "settings.json")))
            ClickVisible(Control("确认删除"));
        CheckThat(presetPrefs.Styles.Count == 4 && ProjectStore.LoadPreferences().Styles.Count == 4,
            "A blocked deletion leaves the data intact");
        ClickVisible(Control("确认删除"));
        ClosePanel();
        presetPrefs.Styles = ProjectStore.LoadPreferences().Styles;
        panel = PresetPanel();
        CheckOrder("Retry deletes only the selected preset and survives reopening", "预设 4", "测试乙", "旧版");
        ClosePanel();
        CreateStyle("新录屏");
        panel = PresetPanel();
        CheckOrder("Reusing a vacant preset key still puts a new save first", "新录屏", "预设 4", "测试乙", "旧版");
        await Save("Presets");
        Hit(Buttons(Value<Grid>("toolbar")).Single(b => Name(b) == "预设"));
        CheckThat(CurrentMenuPanel() == null, "The toolbar trigger closes an already open preset panel");
        for (int i = 5; i < 14; i++)
            presetPrefs.Styles["All" + i] = new StylePreset(Name: "项目 " + i) { SavedOrder = i };
        var longName = new string('演', 28);
        presetPrefs.Styles["All13"] = presetPrefs.Styles["All13"] with { Name = longName };
        panel = PresetPanel();
        ClickVisible(RowAction("旧版", "删除"));
        await Save("PresetDelete");
        ClickVisible(Control("确认删除"));
        CheckThat(!ProjectStore.LoadPreferences().Styles.ContainsKey("All2") && !Buttons(panel).Any(b => Name(b) == "旧版") &&
            presetPrefs.Styles.Count == 12, "Scrolling to the legacy row and deleting it persists");
        ClosePanel();
        panel = PresetPanel();
        ClickVisible(RowAction(longName, "删除"));
        ClickVisible(Control("确认删除"));
        CheckThat(!ProjectStore.LoadPreferences().Styles.ContainsKey("All13"), "Long labels leave trash and confirmation reachable");
        ClosePanel();
        // Old ratio-only presets were saved with zeroes on all four sides.
        presetPrefs.Styles["Legacy"] = new StylePreset(Scene: new(), Name: "4比3");
        ProjectStore.SavePreferences(presetPrefs);
        presetPrefs.Styles = ProjectStore.LoadPreferences().Styles;
        ApplyPreset("4比3");
        var upgraded = Project();
        var scene = upgraded.Scene;
        double cw = upgraded.Width * (1d - scene.CropLeft - scene.CropRight);
        double ch = upgraded.Height * (1d - scene.CropTop - scene.CropBottom);
        CheckThat(scene.Aspect == 4d / 3 && scene.CropAspect == 4d / 3 && Math.Abs(cw / ch - 4d / 3) < 1e-6 &&
            scene.CropLeft == 0 && scene.CropBottom == 0 && ch == upgraded.Height && Math.Abs(scene.CropRight - 1d / 6) < 1e-6,
            "Repaired preset restores a 4:3 canvas and the largest bottom-left 4:3 source crop");
        async Task CheckCanvas(Project expected, string label)
        {
            bool FrameReady() => Value<Image>("screen").Source is BitmapSource image &&
                Math.Abs(image.PixelWidth - image.PixelHeight * expected.Aspect) <= 2;
            for (int i = 0; i < 100 && !FrameReady(); i++) await Task.Delay(50);
            var visible = Buttons(Value<Grid>("toolbar")).Any(b => b.IsVisible && Tree(b).OfType<TextBlock>().Any(t => t.Text == label));
            CheckThat(Project() == expected && visible && FrameReady(), $"Preset updates project, toolbar and preview to {label}");
        }
        await CheckCanvas(upgraded, "4:3");
        Run("Travel", false);
        await CheckCanvas(beforeStyle, "原始");
        Run("Travel", true);
        await CheckCanvas(upgraded, "4:3");
        Run("Travel", false);
        presetPrefs.Styles["Personal"] = new(Camera: new(Blur: 1.75f), Name: "默认");
        ApplyPreset("默认");
        CheckThat(Project().Camera.Blur == 1.75f, "A personal preset named 默认 remains usable");
        Run("Travel", false);
        panel = PresetPanel();
        CheckThat(Control("无留白").IsVisible && Tree(panel).OfType<TextBlock>().Count(t => t.Text == "默认") == 1,
            "A personal 默认 does not hide the recording preset");
        ClickVisible(RowAction("默认", "重命名"));
        Rename("无留白");
        CheckThat(Tree(panel).OfType<TextBlock>().Count(t => t.Text == "无留白") == 1 &&
            !Tree(panel).OfType<TextBlock>().Any(t => t.Text == "内置") &&
            ProjectStore.LoadPreferences().ApplyToNewProject(beforeStyle, recording: true).Camera.Blur == 1.75f,
            "Renaming a personal preset to 无留白 takes precedence for recordings without a duplicate");
        Input().Text = "No padding";
        ClickVisible(Control("保存"));
        CheckThat(CurrentMenuPanel() == panel && RowAction("无留白", "更新为当前设置").IsEnabled,
            "A second language alias cannot replace an editable recording preset");
        ClosePanel();
        presetPrefs.English = true;
        panel = PresetPanel();
        CheckThat(Control("无留白").IsVisible && !Buttons(panel).Any(b => Name(b) == "No padding"),
            "Changing language preserves the personal name and hides the translated fallback");
        ClosePanel();
        presetPrefs.English = false;
        panel = PresetPanel();
        ClickVisible(RowAction("无留白", "重命名"));
        Rename("自定义");
        CheckThat(Control("无留白").IsVisible && Tree(panel).OfType<TextBlock>().Any(t => t.Text == "内置"),
            "Renaming the personal recording style restores the built-in fallback");
        ClickVisible(Control("无留白"));
        var applied = Project();
        CheckThat(applied is
            {
                Scene: { Wallpaper: "Midnight", Padding: 0, Border: false, BorderWidth: .5f },
                Cursor: { Size: 2, Smooth: .37f }, Camera: { Motion: MotionMode.Responsive, Tuning.Tracking: .5f },
                Shortcuts: { Animation: "dissolve", Size: .9f, Hold: .8f },
                Webcam: null, PendingWebcamStyle: { Margin: 35, Roundness: .45f, Size: .3f }
            } && applied.Pointer == beforeStyle.Pointer &&
            applied.Cursor.ShowKeys == beforeStyle.Cursor.ShowKeys && applied.Cursor.UseReal == beforeStyle.Cursor.UseReal &&
            applied.Cursor.OriginalPrimary == beforeStyle.Cursor.OriginalPrimary,
            "No padding updates the artwork and shortcuts while preserving recorded input and visibility switches");
        Run("Travel", false);
        CheckThat(Project() == beforeStyle, "Undo restores the original project after applying No padding");

        await window.OpenAsync(beforeStyle.Source);
        var imported = Project();
        if (legacy)
            CheckThat(imported.Camera.Motion == MotionMode.Responsive && imported.Scene == new SceneStyle(),
                "Showing 无留白 leaves legacy import preferences intact");
        else CheckThat(imported.Scene is { Padding: .059577662f, Border: true } && imported.Camera == new CameraStyle(Blur: 3) &&
            imported.Sounds == applied.Sounds && imported.Cursor is { Sway: 1, Blur: .3f } &&
            !Value<History>("history").CanUndo, "Import keeps its prior appearance and starts with no edit history");
        var path = Path.Combine(ProjectStore.Home, "import.miostudio");
        typeof(StudioWindow).GetField("projectPath", Flags)!.SetValue(window, path);
        Tab("Settings");
        Toggle("灵敏");
        CheckThat(ProjectStore.LoadPreferences().ApplyToNewProject(imported) == imported.WithMotion(MotionMode.Responsive),
            "Selecting motion explicitly takes precedence on the next import");
        var custom = imported.Scene with { Radius = 7, Border = false };
        Run("Commit", Project() with { Scene = custom }, null!, true);
        Run("Save", false);
        await window.OpenAsync(path);
        CheckThat(Project().Camera.Motion == MotionMode.Responsive && Project().Scene == custom,
            "Opening a saved project never reapplies the starter style");
    }
}
