using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MioStudio.Core;
using MioStudio.UI;

sealed partial class UiScenarios
{
    StackPanel Rail() => Value<StackPanel>("rail");
    StackPanel QuickRail() => Value<StackPanel>("quickRail");

    void CheckModuleOrder()
    {
        CheckThat(Buttons(Rail()).Select(Name).SequenceEqual(
            ["画布与背景", "光标", "快捷键显示", "标注", "摄像头", "音频", "设置", "反馈与关于"]),
            "Feedback follows Settings on the right rail");
        CheckThat(Buttons(QuickRail()).Select(Name).SequenceEqual(["字幕", "智能口播剪辑"]),
            "Only captions and speech editing are on the left");
    }

    T DockPart<T>(bool left, string name)
    {
        var dock = Value<object>(left ? "leftDock" : "rightDock");
        return (T)dock.GetType().GetProperty(name, Flags | System.Reflection.BindingFlags.Public)!.GetValue(dock)!;
    }

    void CheckPaneCollapsed()
    {
        CheckThat(Value<bool>("paneHidden") && new[] { true, false }.All(left =>
            !DockPart<ContentControl>(left, "View").IsVisible &&
            Math.Abs(DockPart<ColumnDefinition>(left, "Column").ActualWidth - 60) < 1) &&
            Rail().IsVisible && QuickRail().IsVisible, "Collapsing properties keeps both module rails available");
    }

    async Task CheckModulesAsync()
    {
        string[] tabs = ["Scene", "Cursor", "Input", "Mark", "Webcam", "Mixer", "Settings", "Captions", "SpeechCut"];
        ContentControl Inspector() => Value<ContentControl>("inspector");
        Button[] Tools() => [.. Buttons(Rail()), .. Buttons(QuickRail())];
        static bool OnLeft(string tab) => tab is "Captions" or "SpeechCut";
        bool Has(string label) => Tree(Inspector()).Any(node => Name(node) == label || node is TextBlock t && t.Text == label);
        Rect Bounds(FrameworkElement element) =>
            element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));

        void CheckLayout(string label, int columns = 1)
        {
            window.UpdateLayout();
            var workspace = Bounds(Value<Grid>("workspace"));
            var quick = Bounds(QuickRail());
            var rail = Bounds(Rail());
            var screen = Value<Image>("screen");
            var preview = Bounds(screen);
            var stage = Bounds((Grid)screen.Parent);
            CheckPreviewBar(label);
            var pane = Bounds(Inspector());
            Console.WriteLine($"{label} bounds: quick {quick}, stage {stage}, preview {preview}, rail {rail}, inspector {pane}");
            CheckThat(quick.Right <= stage.Left && preview.Width > 0 && preview.Height > 0 &&
                stage.Right <= rail.Left && preview.Right <= rail.Left && pane.Width > 0 &&
                pane.Right <= window.ActualWidth + 1, $"{label} keeps the preview between the two rails");
            var left = DockPart<ContentControl>(true, "View");
            var right = DockPart<ContentControl>(false, "View");
            CheckThat(stage.Width >= 257 && (!left.IsVisible || quick.Right <= Bounds(left).Left && Bounds(left).Right <= stage.Left + 1)
                && (!right.IsVisible || rail.Right <= Bounds(right).Left && Bounds(right).Right <= workspace.Right + 1),
                $"{label} keeps the inspectors on their own sides");
            if (OnLeft(CurrentTab()))
                CheckThat(left.IsVisible && right.IsVisible && left != right, $"{label} shows both inspectors");

            void CheckTargets(StackPanel strip, int count, int expectedColumns)
            {
                var bounds = Bounds(strip);
                var items = Buttons(strip).Select(Bounds).ToArray();
                CheckThat(items.Length == count && items.Select(r => r.Left).Distinct().Count() == expectedColumns &&
                    items.All(r => r.Width >= 24 && r.Height >= 24 && bounds.Contains(r)) &&
                    items.All(r => items.Count(r.IntersectsWith) == 1), $"{label} fits {count} separate module targets");
                if (strip != Rail()) return;
                var (settings, feedback) = (items[^2], items[^1]);
                if (expectedColumns == 2)
                    CheckThat(Math.Abs(settings.Top - feedback.Top) < 1 && Math.Abs(settings.Width - feedback.Width) <= 1 &&
                        settings.Left == items[0].Left && feedback.Left == items[1].Left && settings.Top > items[^3].Bottom,
                        $"{label} gives Settings and Feedback separate halves of the bottom row");
                else
                    CheckThat(feedback.Top > settings.Bottom, $"{label} places Feedback below Settings");
            }
            CheckTargets(QuickRail(), 2, 1);
            CheckTargets(Rail(), 8, columns);
        }

        async Task Open(string tab)
        {
            var button = Tools().Where(b => Name(b) != FeedbackLabel).ElementAt(Array.IndexOf(tabs, tab));
            button.BringIntoView();
            await Task.Yield();
            window.UpdateLayout();
            var center = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), window);
            if (!button.IsEnabled || !button.IsVisible || window.InputHitTest(center) is not DependencyObject hit ||
                !(button == hit || button.IsAncestorOf(hit))) throw new Exception($"Unreachable module {Name(button)} at {center}");
            var properties = DockPart<ContentControl>(OnLeft(tab), "View");
            bool reopening = Value<bool>("paneHidden") || OnLeft(CurrentTab()) != OnLeft(tab);
            Hit(button);
            if (reopening) await Task.Delay(330);
            window.UpdateLayout();
            CheckThat(CurrentTab() == tab && !Value<bool>("paneHidden") && Inspector().IsVisible && Inspector() == properties,
                $"Open {tab} from the module rail");
        }

        var tour = Project();
        await WaitForPreview();
        CheckModuleOrder();
        await Open("Settings");
        CheckLayout("Wide editor");
        CheckThat(Has("快速") && Has("连接相邻镜头") && Has("镜头运动模糊") && !Has("自动运镜") &&
            Buttons(Value<Grid>("workspace")).Count(b => Name(b) == "自动运镜") == 1,
            "Global motion controls are in Settings and auto zoom stays on the timeline");
        CheckThat(!Has("预览分辨率") && !Has("预览帧率") && Has("静帧模糊") && Has("预览安全区") &&
            Has("语言 (English)") && Has("主题"), "Settings keeps overlays and the bilingual language label");
        await CheckPreviewChoicesAsync();
        await CheckMotionInspectorAsync();
        await Open("Input");
        CheckThat(Has("显示快捷键") && Has("快捷键记录") && !Has("鼠标点击") && !Has("键盘输入"),
            "Shortcut appearance and event list are separate from action sounds");
        await Open("Mixer");
        CheckLayout("Audio");
        CheckThat(Has("全片音量") && Has("鼠标点击") && Has("键盘输入") && Has("导入音频") && !Has("显示快捷键"),
            "Action sounds and music import are in Audio");
        await Save("ModulesAudio");
        await Open("Captions");
        CheckLayout("Captions");
        await Open("SpeechCut");
        CheckLayout("Speech cut");
        CheckThat(Has("最短停顿") && Has("保留间隔") && Has("一键裁剪"), "Speech cut is directly reachable");
        await Save("Modules");
        Hit(Buttons(Rail()).Single(b => Name(b) == "音频"));
        await Task.Delay(330);
        CheckThat(!DockPart<ContentControl>(false, "View").IsVisible && CurrentTab() == "SpeechCut" && Has("最短停顿"),
            "Closing the right module preserves speech editing");
        await Open("Mixer");
        await Task.Delay(320);

        double width = DockPart<ColumnDefinition>(false, "Column").ActualWidth;
        Hit(Buttons(QuickRail()).Single(b => Name(b) == "智能口播剪辑"));
        await Task.Delay(330);
        CheckThat(!DockPart<ContentControl>(true, "View").IsVisible && CurrentTab() == "Mixer" && Has("导入音频"),
            "Closing speech keeps the right audio controls open");
        await Open("Scene");
        CheckThat(Math.Abs(DockPart<ColumnDefinition>(false, "Column").ActualWidth - width) < 1,
            "Another module reopens properties at the same width");
        Run("SetPane", true);
        await Task.Delay(330);
        Run("PickItem", Lane.Video, 0);
        await Task.Delay(330);
        CheckThat(!Value<bool>("paneHidden") && CurrentTab() == "Clip" && Has("播放速度"),
            "Timeline selection still opens clip properties");
        Run("PickItem", Lane.Zoom, 0);
        CheckThat(CurrentTab() == "Zoom" && Has("缩放倍率"), "Per-shot controls stay on the zoom track");
        var beforeCaption = Inspector();
        Run("PickItem", Lane.Caption, 0);
        await Task.Delay(330);
        CheckThat(CurrentTab() == "Captions" && Inspector() != beforeCaption && beforeCaption.IsVisible &&
            Tree(Inspector()).OfType<TextBox>().Any(field => field.Text == tour.Captions[0].Text),
            "A timeline caption opens its editor on the left without closing the right panel");
        CheckLayout("Timeline caption");

        window.Width = 1280;
        window.Height = 720;
        await Task.Delay(300);
        CheckLayout("Laptop editor");
        await Open("Mixer");
        CheckThat(Tools().All(b => Tree(b).OfType<TextBlock>().Any(t => t.IsVisible &&
            t.Text.Any(ch => ch is >= '一' and <= '龥') && Bounds(b).Contains(Bounds(t)))),
            "Laptop editor keeps the Chinese name visible inside every module");
        await Save("ModulesLaptop");
        window.Height = 680;
        await Task.Delay(250);
        CheckLayout("Short editor");
        await Open("Settings");
        window.Width = 860;
        window.Height = 574;
        await Task.Delay(300);
        CheckLayout("Compact editor");
        CheckCompactPreviewTools();
        await Save("PreviewSmall");
        await Open("Scene");
        var scroll = Tree(Inspector()).OfType<ScrollViewer>().First();
        scroll.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
            { RoutedEvent = UIElement.MouseWheelEvent });
        window.UpdateLayout();
        CheckThat(scroll.VerticalOffset > 0 && Tools().All(b => b.IsVisible),
            "Compact properties scroll without hiding any module");
        await Open("Settings");
        await Open("SpeechCut");
        await Save("ModulesSmall");
        var tracks = Value<Grid>("workspace").RowDefinitions[4];
        var initialHeight = tracks.Height;
        tracks.Height = new GridLength(tracks.MaxHeight);
        window.UpdateLayout();
        CheckLayout("Tall timeline", 2);
        foreach (var tab in tabs) await Open(tab);
        tracks.Height = initialHeight;
        window.UpdateLayout();
        CheckLayout("Restored timeline");
        Kit.Prefs.Theme = "light";
        Kit.Prefs.English = true;
        Kit.SetTheme();
        Run("DrawShell");
        Run("Editor");
        await WaitForPreview();
        CheckThat(Tools().Length == tabs.Length + 1 && Tools().Select(Name).Distinct().Count() == tabs.Length + 1 &&
            Tools().All(b => Name(b).Any(char.IsAsciiLetter)), "English rail labels are localized and unique");
        foreach (var tab in tabs) await Open(tab);
        CheckLayout("Compact English editor");
        CheckThat(Tree(DockPart<ContentControl>(false, "View")).OfType<TextBlock>().Any(t => t.Text == "Language (简体中文)"),
            "English settings identify the Chinese language switch");
        var tuning = Tree(DockPart<ContentControl>(false, "View")).OfType<DeveloperSettings>().Single();
        CheckThat(Tree(tuning).OfType<TextBlock>().Any(t => t.Text == "Developer settings" && t.IsVisible) &&
            Tree(tuning).OfType<Slider>().Select(Name).SequenceEqual(["Mass", "Stiffness", "Damping"]) &&
            !Buttons(tuning).Any(b => Name(b) is "Custom camera motion" or "Developer settings"),
            "English settings expose the spring controls directly below the heading");
        window.Width = 1470;
        window.Height = 936;
        await Task.Delay(300);
        await Save("PreviewEnglish");
        await Open("Mixer");
        await Open("Captions");
        await Open("SpeechCut");
        CheckLayout("Light editor");
        await Save("ModulesLight");
        CheckThat(ReferenceEquals(tour, Project()) && !Value<History>("history").CanUndo,
            "Navigation, resizing, and theme changes create no edits");
    }
}
