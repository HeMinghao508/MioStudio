using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using MioStudio.Core;
using MioStudio.Rendering;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    bool paneHidden;
    const double RailWidth = 60, RailGap = 10, RailSpace = RailWidth + RailGap;
    sealed record ToolDock(ColumnDefinition Column, Surface Panel, GridSplitter Divider)
    {
        internal ContentControl View { get; } = new()
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        internal Tab? Page;
        internal Tab? Rendered;
        internal double? Width;
    }
    static bool IsLeft(Tab page) => page is Tab.Captions or Tab.SpeechCut;
    ToolDock Dock(Tab page) => IsLeft(page) ? leftDock : rightDock;
    ContentControl inspector => Dock(tab).View;
    ToolDock leftDock = null!, rightDock = null!;
    UIElement[] editingControls = [];
    double paneWidth;
    Button audioToggle = null!;
    Slider volumeTrack = null!;
    TextBlock volumeLabel = null!;
    double previousVolume = 1;
    Grid workspace = null!;
    TextBlock? projectLabel;
    Action? refreshZoomHint;

    // StudioWindow also hosts the recorder. A single child retained here
    // keeps the whole editor alive via its WPF parent, including the project.
    void ReleaseWorkspace()
    {
        if (workspace == null) return;
        ReleaseSpeechSection();
        editingControls = [];
        timeline?.Dispose();
        if (screen != null)
        {
            if (screen.IsMouseCaptured) screen.ReleaseMouseCapture();
            screen.Source = null;
        }
        foreach (var dock in new[] { leftDock, rightDock })
        {
            dock.Column.BeginAnimation(ColumnDefinition.WidthProperty, null);
            dock.Panel.BeginAnimation(OpacityProperty, null);
            dock.View.Content = null;
        }
        if (body.Content == workspace) body.Content = null;

        drawButtons.Clear();
        refreshZoomHint = null;
        styleHint = timelineTips = projectLabel = null;
        timeline = null!;
        screen = null!;
        overlay = null!;
        position = length = meterLabel = notice = volumeLabel = null!;
        play = undo = redo = audioToggle = null!;
        meter = null!;
        volumeTrack = null!;
        rail = quickRail = null!;
        leftDock = rightDock = null!;
        toolbar = workspace = null!;

        // Navigation and spotlight sampling cache the last project and track.
        navigator = new();
        stagePointer = new();
        dragLayout = default;
        customThumbnail = default;
    }

    void Editor()
    {
        // A theme/language refresh rebuilds the shell in place. Opening a
        // different project already released both docks and their decisions.
        var previousLeft = workspace == null ? null : leftDock.Page;
        var previousRight = workspace == null ? null : rightDock.Page;
        var review = speechReview;
        ReleaseEditor();
        var shell = workspace = GridOf([0], 52, 12, 0, 12, 212).Pad(12, 2, 12, 11);
        shell.RowDefinitions[2].MinHeight = 170;
        var tracks = shell.RowDefinitions[4];
        toolbar = GridOf([-1, 0, -1]);
        shell.Children.Add(Box(toolbar.Pad(10, 0, 10, 0), "Panel", 16));
        Toolbar();

        var work = GridOf([RailWidth, 12, 0, 12, RailWidth]);
        work.ColumnDefinitions[2].MinWidth = 258;
        var splitRows = new GridSplitter
        {
            Background = Brushes.Transparent,
            Height = 12,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ResizeDirection = GridResizeDirection.Rows,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext
        };
        splitRows.DragCompleted += (_, _) => { Prefs.TimelineHeight = tracks.ActualHeight; SavePrefs(); };
        splitRows.MouseDoubleClick += (_, _) => { Prefs.TimelineHeight = null; ArrangePanels(); SavePrefs(); };
        static Border GripBar(bool horizontal) => new() { Width = horizontal ? 34 : 3, Height = horizontal ? 3 : 34, CornerRadius = new(2), Background = B("Track"), IsHitTestVisible = false };
        shell.Children.Add(splitRows.At(0, 3));
        shell.Children.Add(GripBar(true).At(0, 3));
        void SelectModule(Tab section)
        {
            if (Dock(section).Page == section)
            {
                HideDock(Dock(section));
                return;
            }
            if (section == Tab.SpeechCut) Pause();
            OpenTab(section);
        }
        ToolDock AddDock(ModuleRail tools, int column, int separator)
        {
            var split = new GridSplitter
            {
                Background = Brushes.Transparent, IsEnabled = false,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ResizeDirection = GridResizeDirection.Columns,
                ResizeBehavior = GridResizeBehavior.PreviousAndNext
            };

            work.Children.Add(split.At(separator));
            var grip = GripBar(false);
            grip.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(IsEnabled))
                { Source = split, Converter = new BooleanToVisibilityConverter() });
            work.Children.Add(grip.At(separator));
            var side = GridOf([RailWidth, RailGap, 0]);
            side.ClipToBounds = true;
            var railBox = Box(tools, "Panel", 15);
            railBox.VerticalAlignment = VerticalAlignment.Top;
            side.Children.Add(railBox);
            var panel = new Surface
            {
                Fill = B("Panel"), Stroke = B("Line"), Radius = 16, MinWidth = 260,
                Visibility = Visibility.Collapsed
            };
            side.Children.Add(panel.At(2));
            work.Children.Add(side.At(column));
            var dock = new ToolDock(work.ColumnDefinitions[column], panel, split);
            panel.Child = dock.View;
            dock.View.PreviewMouseDown += (_, _) =>
            {
                if (dock.Page is not { } page || working || page == tab) return;
                tab = page;
                SyncStage();
            };
            split.DragCompleted += (_, _) =>
            {
                Prefs.InspectorWidth = dock.Width = dock.Column.ActualWidth - RailSpace;
                SavePrefs();
            };
            split.MouseDoubleClick += (_, _) =>
            {
                dock.Width = Prefs.InspectorWidth = null;
                ArrangePanels();
                SavePrefs();
            };
            return dock;
        }
        quickRail = new ModuleRail(SelectModule, left: true);
        rail = new ModuleRail(SelectModule, left: false);
        leftDock = AddDock(quickRail, 0, 1);
        rightDock = AddDock(rail, 4, 3);
        var stage = Stage();
        work.Children.Add(stage.At(2));
        leftDock.Page = previousLeft;
        rightDock.Page = previousRight;
        if (!paneHidden) Dock(tab).Page = tab;
        shell.Children.Add(work.At(0, 2));

        void ArrangePanels()
        {
            if (shell != workspace) return;
            double width = shell.ActualWidth, height = shell.ActualHeight;
            double max = Math.Max(268, Math.Min(600, width - 360 - 2 * RailSpace));
            paneWidth = Math.Clamp(Prefs.InspectorWidth ?? (width <= 940 ? 268 : width <= 1200 ? 288 : Math.Clamp(width * .23, 306, 418)), 268, max);
            tracks.MaxHeight = Math.Max(tracks.MinHeight, height - 265);
            tracks.Height = new(Math.Clamp(Prefs.TimelineHeight ?? height * .257, tracks.MinHeight, tracks.MaxHeight));
            leftDock.Column.MaxWidth = rightDock.Column.MaxWidth = max + RailSpace;
            SetPanelExtent(false);
        }
        shell.SizeChanged += (_, _) => ArrangePanels();
        const double transportHeight = 42, bottomPadding = 8;
        var lower = GridOf([0], transportHeight, 0);
        timeline = new(P, selection);
        if (review != null && review.Matches(P) && leftDock.Page == Tab.SpeechCut)
        {
            speechReview = review;
            timeline.ShowSpeechCuts(review);
        }
        void ReserveRows() => tracks.MinHeight = timeline.MinimumViewHeight + transportHeight + bottomPadding;
        ReserveRows();
        timeline.VideoHeightChanged += ReserveRows;
        timeline.Started += Pause;
        timeline.Seek += value => Seek(value);
        timeline.SelectionChanged += SelectTrack;
        timeline.Edited += value => Commit(value);
        timeline.ZoomRequested += AddZoomAt;
        lower.Children.Add(Transport());
        lower.Children.Add(timeline.Pad(8, 0, 8, bottomPadding).At(0, 1));
        editingControls = [toolbar, quickRail, rail, stage, leftDock.View, rightDock.View, lower];
        shell.Children.Add(Box(lower, "Panel", 16).At(0, 4));
        body.Content = shell;
        ScaleWorkspace();
        ArrangePanels();
        Inspect();
        ResetPreview();
        thumbnailJob = new();
        _ = LoadOverview(P, timeline, thumbnailJob.Token);
        Fade(shell);
    }

    void ScaleWorkspace()
    {
        if (workspace == null) return;
        double scale = Math.Min(Prefs.InterfaceScale / 100d, Math.Min(Math.Max(1, body.ActualWidth / 835), Math.Max(1, body.ActualHeight / 512)));
        workspace.LayoutTransform = scale == 1 ? Transform.Identity : new ScaleTransform(scale, scale);
    }

    // Keep both inspectors mounted. On a compact desktop scale their contents
    // only as far as needed to leave a usable preview between the rails.
    void SetPanelExtent(bool animate)
    {
        bool left = leftDock.Page != null;
        bool right = rightDock.Page != null;
        double room = Math.Max(0, workspace.ActualWidth - 2 * RailSpace - 24);
        double budget = Math.Max(2, room - Math.Clamp(room - 536, 258, 350));
        double a = left ? leftDock.Width ?? paneWidth : 0;
        double b = right ? rightDock.Width ?? paneWidth : 0;
        if (left && right && a + b > budget)
        {
            a = Math.Min(a, Math.Max(budget / 2, budget - b));
            b = budget - a;
        }
        Layout(leftDock, left, Math.Min(budget, a));
        Layout(rightDock, right, Math.Min(budget, b));
        rail.Highlight(rightDock.Page);
        quickRail.Highlight(leftDock.Page);

        void Layout(ToolDock dock, bool open, double width)
        {
            var (column, panel, divider) = dock;
            double target = open ? width + RailSpace : RailWidth;
            double previous = column.ActualWidth;
            double opacity = panel.Visibility == Visibility.Visible ? panel.Opacity : 0;
            column.BeginAnimation(ColumnDefinition.WidthProperty, null);
            panel.BeginAnimation(OpacityProperty, null);
            panel.Opacity = open ? 1 : 0;
            panel.IsHitTestVisible = open;
            divider.IsEnabled = open && width >= 268;
            panel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            if (open)
            {
                double scale = Math.Clamp(width / 268, .1, 1);
                panel.LayoutTransform = scale == 1 ? Transform.Identity : new ScaleTransform(scale, scale);
            }
            double minimum = open ? RailSpace + Math.Min(268, width) : RailWidth;
            column.MinWidth = minimum;
            column.Width = new(target);
            if (!animate || !SystemParameters.ClientAreaAnimation || Math.Abs(previous - target) < 1) return;
            panel.Visibility = Visibility.Visible;
            panel.BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, panel.Opacity,
                TimeSpan.FromMilliseconds(180)) { FillBehavior = FillBehavior.Stop });
            column.MinWidth = RailWidth;
            var slide = new WidthTween(previous, target) { FillBehavior = FillBehavior.Stop };
            slide.Completed += (_, _) =>
            {
                if (column.Width.Value != target) return;
                column.MinWidth = minimum;
                if (!open) panel.Visibility = Visibility.Collapsed;
            };
            column.BeginAnimation(ColumnDefinition.WidthProperty, slide);
        }
    }

    sealed class WidthTween(double start, double target) : AnimationTimeline
    {
        public override Type TargetPropertyType => typeof(GridLength);
        protected override Freezable CreateInstanceCore() => new WidthTween(start, target);
        public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue, AnimationClock clock)
        {
            double p = clock.CurrentProgress ?? 1;
            return new GridLength(target + (start - target) * Math.Pow(1 - p, 4));
        }
        protected override Duration GetNaturalDurationCore(Clock clock) => new(TimeSpan.FromMilliseconds(260));
    }

    void SetPane(bool hide)
    {
        if (speechJob != null) { speechJob.Cancel(); return; }
        if (paneHidden == hide) return;
        if (hide) HideDock(Dock(tab));
        else { paneHidden = false; Inspect(); }
    }

    void HideDock(ToolDock dock)
    {
        if (speechJob != null) { speechJob.Cancel(); return; }
        if (dock == leftDock)
        {
            ReleaseSpeechSection();
            ClearSpeechReview();
        }
        dock.Page = null;
        dock.Rendered = null;
        dock.View.Content = null;
        var other = dock == leftDock ? rightDock : leftDock;
        paneHidden = other.Page == null;
        if (other.Page is { } remaining) tab = remaining;
        SyncStage();
        SetPanelExtent(true);
    }

    Surface Stage()
    {
        var stage = GridOf([0], 0, 43);
        screen = new Image { Stretch = Stretch.Uniform, Margin = new(11, 10, 11, 0), ClipToBounds = true, Focusable = true };
        PressMenu.AttachContext(screen, PreviewTools);
        screen.MouseLeftButtonDown += PreviewDown;
        screen.MouseMove += PreviewDrag;
        screen.MouseLeftButtonUp += PreviewUp;
        screen.LostMouseCapture += (_, _) => { if (drawing != null || framing != null || webcamDraft != null) CancelCanvas(); };
        stage.Children.Add(screen);
        overlay = new Viewfinder(this);
        stage.Children.Add(overlay);
        screen.SizeChanged += (sender, e) =>
        {
            if (sender != screen) return;
            screen.Clip = Surface.Contour(e.NewSize, 8);
            overlay.InvalidateVisual();
        };
        notice = Note("");
        notice.HorizontalAlignment = HorizontalAlignment.Center;
        notice.IsHitTestVisible = false;
        stage.Children.Add(notice);

        stage.Children.Add(PreviewToolbar().At(0, 1));
        return Box(stage, "Stage", 14);
    }

    string ProjectName() => RecentProjects.Title(projectPath ?? P.Source) + (Dirty ? "  •" : "");

    void SetAspect(double ratio) => Commit(P.WithAspect(ratio), inspect: true);

    void Toolbar()
    {
        toolbar.Children.Clear();
        undo = KeyTool("\uE7A7", L("撤销", "Undo"), EditKey.Undo, () => Travel(false));
        redo = KeyTool("\uE7A6", L("重做", "Redo"), EditKey.Redo, () => Travel(true));
        undo.IsEnabled = history!.CanUndo;
        redo.IsEnabled = history.CanRedo;
        (string Name, double Ratio)[] ratios = [(L("原始", "Original"), 0), .. SceneStyle.FixedRatios];
        var aspect = MenuButton(ratios.FirstOrDefault(r => r.Ratio == P.Scene.Aspect).Name ?? L("画幅", "Aspect"),
            () => ratios.Select(r => (r.Name, (Action)(() => SetAspect(r.Ratio)))), 68, "\uE91B");
        void ReturnHome() { if (MayLeave()) Home(); }
        var back = ActionButton("\uE72B", L("返回重新录制", "Back to capture"), ReturnHome);
        back.Background = Brushes.Transparent;
        var backCompact = Tool("\uE72B", L("返回录制", "Back"), ReturnHome);
        var crop = ActionButton("\uE7A8", L("裁剪画面", "Crop source"), ShowCrop);
        crop.Background = Brushes.Transparent;
        var cropCompact = Tool("\uE7A8", L("裁剪画面", "Crop source"), ShowCrop);
        var left = Row(back, backCompact, KeyTool("\uE8B7", L("打开", "Open"), EditKey.Open, OpenDialog), Separator(true), undo, redo, Separator(true),
            aspect, Separator(true), crop, cropCompact);
        toolbar.Children.Add(left);
        var save = KeyTool("\uE74E", L("保存", "Save"), EditKey.Save, () => Save());
        var saveAs = KeyTool("\uE792", L("另存为", "Save as"), EditKey.SaveAs, () => Save(true));
        var projectName = projectLabel = Txt(ProjectName(), 13, "Text", true);
        var name = Btn(Row(Glyph("\uE8A5", 11, "Muted").Pad(0, 0, 6, 0), projectLabel, Txt(".miostudio", 11, "Dim").Pad(4, 1, 0, 0)), () => Save(true)).Tip(L("点击另存为", "Save as"));
        name.HorizontalContentAlignment = HorizontalAlignment.Center;
        name.HorizontalAlignment = HorizontalAlignment.Center;
        Grid.SetColumnSpan(name, 3);
        toolbar.Children.Add(name);
        var preset = MenuTrigger(L("预设", "Presets"), 68, "\uE735").Pad(6, 0, 7, 0);
        PressMenu.AttachPanel(preset, PresetPanel);
        preset.Background = Brushes.Transparent;
        var export = ActionButton("\uE898", L("导出", "Export"), ExportDialog, true);
        export.ToolTip = L("导出", "Export");
        export.ToolTipOpening += (_, _) => export.ToolTip = EditorKeys.Hint(EditKey.Export, L("导出", "Export"));
        export.Padding = new(22, 5, 22, 5); export.Tag = "round"; export.Height = 32;
        var right = Row(save, saveAs, Separator(true), preset, export);
        toolbar.Children.Add(right.At(2));
        var host = toolbar;
        void Fit()
        {
            bool compact = host.ActualWidth < 1010;
            back.Visibility = crop.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            backCompact.Visibility = cropCompact.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
            saveAs.Visibility = host.ActualWidth < 980 ? Visibility.Collapsed : Visibility.Visible;
            var room = host.ActualWidth - 2 * Math.Max(left.ActualWidth, right.ActualWidth) - 25;
            name.Visibility = room >= 132 ? Visibility.Visible : Visibility.Collapsed;
            projectName.MaxWidth = Math.Max(20, room - 102);
        }
        left.SizeChanged += (_, _) => Fit(); right.SizeChanged += (_, _) => Fit(); host.SizeChanged += HeaderSized;
        void HeaderSized(object sender, SizeChangedEventArgs e) => Fit();
        name.Unloaded += (_, _) => host.SizeChanged -= HeaderSized;
        Fit();
    }

    Grid Transport()
    {
        var panel = GridOf([0, -1, 0]);
        var add = MenuButton(L("添加图层", "Add layer"), () => [
            (EditorKeys.Hint(EditKey.Zoom, L("缩放镜头","Zoom"), "\t"),AddZoom),(EditorKeys.Hint(EditKey.Caption, L("字幕","Caption"), "\t"),AddCaption),
            (EditorKeys.Hint(EditKey.Loupe, MarkName("loupe"), "\t"), () => AddMark("loupe")),
            (EditorKeys.Hint(EditKey.Text, L("文字","Text"), "\t"),()=>AddMark("text")),(EditorKeys.Hint(EditKey.Arrow, L("箭头","Arrow"), "\t"),()=>AddMark("arrow")),
            (EditorKeys.Hint(EditKey.Rectangle, L("矩形","Rectangle"), "\t"),()=>AddMark("rect")),(EditorKeys.Hint(EditKey.Line, L("线条","Line"), "\t"),()=>AddMark("line")),
            (EditorKeys.Hint(EditKey.Spotlight, L("聚光灯","Spotlight"), "\t"),()=>AddMark("spotlight")),(EditorKeys.Hint(EditKey.Blur, L("模糊","Blur"), "\t"),()=>AddMark("blur")),(L("音频","Audio"),()=>_=AddAudio())], 80, "\uE710");
        var snap = Tool("\uE71B", L("吸附 · 按 Alt 临时关闭", "Snap · Alt to bypass"), () => { }, true);
        snap.Click += (_, _) => { timeline.Snap = !timeline.Snap; snap.Background = B(timeline.Snap ? "Tint" : "Transparent"); };
        Button view = null!;
        view = MenuButton(L("缩略图", "Filmstrip"), () => [
            (L("缩略图","Filmstrip"),()=>ToggleFrames(true)),
            (L("紧凑轨道","Compact"),()=>ToggleFrames(false))
        ], 72, "\uE8B9");
        void ToggleFrames(bool enabled)
        {
            timeline.ShowFrames = enabled;
            PressMenu.SetCurrent(view, enabled ? L("缩略图", "Filmstrip") : L("紧凑轨道", "Compact"));
            if (view.Content is StackPanel v && v.Children[1] is TextBlock label)
                label.Text = enabled ? L("缩略图", "Filmstrip") : L("紧凑", "Compact");
        }
        var zoomTitle = L("自动运镜", "Auto zoom");
        var zoomHelp = L("根据录制时的点击位置放大画面，可一次撤销。", "Zoom in on recorded clicks. Undo all shots in one step.");
        var bolt = Glyph("\uE945", 15);
        bolt.Width = 31;
        bolt.TextAlignment = TextAlignment.Center;
        var prompt = Txt(L("添加自动运镜", "Add auto zoom"), 12, "Text", true).Pad(-1, 0, 10, 0);
        var magic = Btn(Row(bolt, prompt), SuggestZooms).Tip(zoomTitle);
        magic.Padding = new(0);
        System.Windows.Automation.AutomationProperties.SetName(magic, zoomTitle);
        var duplicate = KeyTool("\uE8C8", L("创建副本", "Duplicate"), EditKey.Duplicate, Duplicate);
        var remove = KeyTool("\uE74D", L("删除 / 波纹删除区间", "Delete / ripple delete range"), EditKey.Delete, Remove);
        var heading = Txt(L("时间轴", "Timeline"), 12, "Muted", true).Pad(2, 0, 10, 0);
        var actions = Row(heading, view, add.Pad(4, 0, 0, 0), Separator(true), magic, SpeechCutButton(true),
            KeyTool("\uE8C6", L("分割", "Split"), EditKey.Split, Split), duplicate, remove, snap);
        panel.Children.Add(actions);
        play = KeyTool("\uE768", L("播放 / 暂停", "Play / Pause"), EditKey.Play, Play, 32);
        play.Background = B("Text"); play.Tag = "round"; play.Content = Glyph("\uE768", 14, "Base");
        position = Txt("", 12, "Text", true); position.MinWidth = 66;
        length = Txt("", 12, "Muted"); length.MinWidth = 60;
        var playback = Row(position, KeyTool("\uE892", L("上一帧", "Step back"), EditKey.Back, () => Step(-1)), play,
            KeyTool("\uE893", L("下一帧", "Step forward"), EditKey.Forward, () => Step(1)), length.Pad(7, 0, 0, 0));
        panel.Children.Add(playback.At(1));
        var zoom = new EditorSlider { Width = 110, Minimum = 0, Maximum = 1 };
        bool syncing = false;
        timeline.ViewChanged += () =>
        {
            syncing = true;
            zoom.Value = Math.Log(timeline.Zoom) / Math.Log(timeline.MaxZoom);
            syncing = false;
        };
        zoom.ValueChanged += (_, _) => { if (!syncing) timeline.ZoomTo(Math.Pow(timeline.MaxZoom, zoom.Value)); };
        var tips = timelineTips = Txt("", 11, "Dim").Pad(0, 0, 12, 0);
        tips.MaxWidth = 215;
        UpdateKeyHints();
        var nav = Row(tips, KeyTool("\uE71F", L("缩小", "Zoom out"), EditKey.ZoomOut, () => timeline.Magnify(2d / 3)), zoom,
            KeyTool("\uE8A3", L("放大", "Zoom in"), EditKey.ZoomIn, () => timeline.Magnify(1.5)), KeyTool("\uE9A6", L("适应时间轴", "Fit timeline"), EditKey.Fit, timeline.Fit));
        nav.HorizontalAlignment = HorizontalAlignment.Right;
        panel.Children.Add(nav.At(2));
        // Reserve the actual width of the centered clocks. English labels and
        // long takes can otherwise push an edit button under the play controls.
        // Expand the existing command only on an empty, eligible shot track.
        // Do not scan the take again on unrelated edits or window resizes.
        (VideoClip[], ClickEvent[], SkiaSharp.SKRect, bool) Inputs() =>
            (P.Clips, P.Pointer.Clicks, Camera.Crop(P.Scene), P.Zooms.Length == 0);
        var inputs = Inputs();
        bool offer = P.Zooms.Length == 0 && ZoomSuggestions.CanSuggest(P);
        double full = 0, noHeading = 0, noView = 0, extra = 0, minimum = 0;
        void FitActions()
        {
            if (full == 0)
            {
                extra = prompt.DesiredSize.Width;
                full = actions.Children.Cast<UIElement>().Sum(element => element.DesiredSize.Width) - extra;
                noHeading = full - heading.DesiredSize.Width;
                noView = noHeading - view.DesiredSize.Width;
                minimum = noView - duplicate.DesiredSize.Width - remove.DesiredSize.Width;
            }
            double room = (panel.ActualWidth - playback.ActualWidth) * .5 - 6;
            bool expand = offer && room >= minimum + extra;
            prompt.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
            if (expand) room -= extra;
            heading.Visibility = tips.Visibility = room >= full ? Visibility.Visible : Visibility.Collapsed;
            view.Visibility = room >= noHeading ? Visibility.Visible : Visibility.Collapsed;
            duplicate.Visibility = remove.Visibility = room >= noView ? Visibility.Visible : Visibility.Collapsed;
        }
        void StyleZoom()
        {
            magic.Background = B(offer ? Dark ? "#443673" : "#E5DEFF" : "Transparent");
            bolt.Foreground = prompt.Foreground = B(offer ? Dark ? "#F1EDFF" : "#4527AC" : "Text");
            magic.ToolTip = offer ? zoomHelp : zoomTitle;
            System.Windows.Automation.AutomationProperties.SetHelpText(magic, offer ? zoomHelp : "");
        }
        StyleZoom();
        refreshZoomHint = () =>
        {
            var next = Inputs();
            if (inputs == next) return;
            inputs = next;
            offer = P.Zooms.Length == 0 && ZoomSuggestions.CanSuggest(P);
            StyleZoom();
            if (full != 0) FitActions();
        };
        panel.SizeChanged += (_, _) => FitActions();
        playback.SizeChanged += (_, _) => FitActions();
        return panel.Pad(11, 0, 9, 0);
    }
}
