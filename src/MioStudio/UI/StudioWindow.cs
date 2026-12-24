using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;
using MioStudio.Core;
using MioStudio.Media;
using static MioStudio.UI.Kit;
using Path = System.IO.Path;

namespace MioStudio.UI;

public sealed partial class StudioWindow : Window
{
    static readonly string Sample = Path.Combine(AppContext.BaseDirectory, "Tour", "示例工程.miostudio");
    const string ProjectFilter = "MioStudio|*.miostudio";
    const string ImageFilter = "Image|*.png;*.jpg;*.jpeg;*.webp;*.bmp";
    const string VideoFilter = "Video|*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v;*.gif";
    Project? saved;
    string? projectPath;
    History? history;
    Project P => history!.Current;
    bool Dirty => history != null && !ReferenceEquals(saved, P);
    bool working;
    readonly DispatcherTimer autosave = new() { Interval = TimeSpan.FromSeconds(2) };
    const double LogoSide = 24, TitleInset = 8, TitleHeight = LogoSide + 2 * TitleInset;
    readonly Grid layout = GridOf([0], TitleHeight, 0);
    readonly ContentControl body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    StackPanel editorBrand = null!;
    TextBlock homeTitle = null!;
    StackPanel homeTools = null!;
    TextBlock maximizeIcon = null!;
    string MaximizeGlyph => WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
    TextBlock title = null!;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint handle, int attribute, ref int value, int size);

    public StudioWindow() : this(new(true), new(false)) { }

    internal StudioWindow(RecordingAudio microphone, RecordingAudio system, Func<string, bool>? recycle = null)
    {
        mic = microphone;
        speaker = system;
        recycleProject = recycle ?? (path => ProjectRecycleBin.Move(path, new WindowInteropHelper(this).Handle));
        Title = "MioStudio";
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        MinWidth = 840;
        Width = 912;
        Height = 520;
        const double resizeGrip = 6;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = TitleHeight - resizeGrip, CornerRadius = new(0), GlassFrameThickness = new(0), ResizeBorderThickness = new(resizeGrip), UseAeroCaptionButtons = false });
        SourceInitialized += (_, _) => NativeTheme();
        Content = layout;
        DrawShell();
        StateChanged += (_, _) => maximizeIcon.Text = MaximizeGlyph;
        AllowDrop = true;
        Drop += async (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) await OpenAsync(files[0]);
        };
        autosave.Tick += (_, _) => { autosave.Stop(); Recover(); };
        PreviewKeyDown += Shortcuts;
        PreviewKeyUp += (_, e) =>
        {
            if (e.Key is Key.LeftShift or Key.RightShift)
                ConstrainDrawing(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        };
        Closing += CloseCheck;
        Closed += (_, _) => { _ = StopHomePreview(); CloseWebcam(); ReleaseEditor(); SavePrefs(); };
        body.SizeChanged += (_, _) => { if (history != null && body.Content == workspace) ScaleWorkspace(); };
        Home();
    }

    void NativeTheme()
    {
        int value = Dark ? 1 : 0;
        var handle = new WindowInteropHelper(this).Handle;
        App.LogShellFailure(DwmSetWindowAttribute(handle, 20, ref value, sizeof(int)));
        int rounded = 2;
        App.LogShellFailure(DwmSetWindowAttribute(handle, 33, ref rounded, sizeof(int)));
    }

    void DrawShell()
    {
        layout.Background = Background = B("Base");
        Foreground = B("Text");
        var head = GridOf([-1, 0, -1]);
        editorBrand = Wordmark(LogoSide, 13).Pad(TitleInset, 0, 6, 0);
        head.Children.Add(editorBrand);
        homeTitle = Txt(L("新建录制", "New recording"), 17, "Text", true).Pad(16, 0, 0, 0);
        head.Children.Add(homeTitle);
        title = Txt("", 12, "Muted");
        title.HorizontalAlignment = HorizontalAlignment.Center;
        head.Children.Add(title.At(1));
        var settings = Tool("\uE713", L("设置", "Settings"), () => { });
        PressMenu.Attach(settings, SettingsMenu);
        var open = ActionButton("\uE8E5", L("打开工程或视频", "Open project or video"), OpenDialog);
        homeTools = Row(open.Pad(0, 0, 8, 0), settings, FeedbackMenu.Trigger().Pad(5, 0, 8, 0));
        var maximize = Tool(MaximizeGlyph, L("切换最大化", "Maximize / Restore"),
            () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        maximizeIcon = (TextBlock)maximize.Content;
        var buttons = Row(
            homeTools,
            Tool("\uE921", L("最小化", "Minimize"), () => WindowState = WindowState.Minimized),
            maximize,
            Tool("\uE8BB", L("关闭", "Close"), Close)).Pad(0, 0, TitleInset, 0);
        foreach (var b in buttons.Children.OfType<Button>())
            if (b.Content is TextBlock symbol) { symbol.FontSize = 11; symbol.Foreground = B("Muted"); }
        WindowChrome.SetIsHitTestVisibleInChrome(buttons, true);
        head.Children.Add(buttons.At(2));
        layout.Children.Clear();
        layout.Children.Add(head);
        layout.Children.Add(body.At(0, 1));
        UpdateTitle();
    }

    void UpdateTitle()
    {
        Title = history == null ? "MioStudio" : $"{RecentProjects.Title(projectPath ?? P.Source)} • MioStudio";
        title.Text = "";
        MinHeight = history == null ? 480 : 560;
        editorBrand.Visibility = history == null ? Visibility.Collapsed : Visibility.Visible;
        homeTitle.Visibility = homeTools.Visibility = history == null ? Visibility.Visible : Visibility.Collapsed;
        if (history != null && projectLabel != null) projectLabel.Text = ProjectName();
    }

    void RedrawPreferences()
    {
        bool resume = clock.IsRunning && audition == null;
        SavePrefs();
        SetTheme();
        NativeTheme();
        DrawShell();
        if (history != null) { Editor(); if (Dirty) autosave.Start(); if (resume) Play(); }
        else Home();
    }

    void Theme(string theme) { Prefs.Theme = theme; RedrawPreferences(); }
    void SwitchLanguage() { Prefs.English = !Prefs.English; RedrawPreferences(); }

    IEnumerable<(string Label, Action Action)> SettingsMenu()
    {
        if (working) return [];
        return [
            (L("深色","Dark"), () => Theme("dark")),
            (L("浅色","Light"), () => Theme("light")),
            (L("跟随系统","Use system theme"), () => Theme("system")),
            (Prefs.English ? "简体中文" : "English", SwitchLanguage),
            (L("快捷键","Keyboard shortcuts"), ShortcutHelp)
        ];
    }

    void Recover()
    {
        if (!Dirty) return;
        try { ProjectStore.Save(ProjectStore.Recovery, P); }
        catch (Exception ex) { App.Log(ex); title.Text += L(" · 自动保存失败", " · Autosave failed"); }
    }
    static void ForgetRecovery()
    {
        try { if (File.Exists(ProjectStore.Recovery)) File.Delete(ProjectStore.Recovery); } catch (Exception ex) { App.Log(ex); }
    }
    void CloseCheck(object? sender, CancelEventArgs e)
    {
        if (speechJob != null) speechJob.Cancel();
        if (working) { e.Cancel = true; return; }
        if (!MayLeave()) e.Cancel = true;
        else if (history != null) ForgetRecovery();
    }
    bool MayLeave()
    {
        Pause();
        if (!Dirty) return true;
        var answer = Ask(L("保存工程更改？", "Save changes?"), L("原始素材不会被修改。", "The original media will be preserved."),
            L("取消", "Cancel"), L("不保存", "Discard"), L("保存", "Save"));
        return answer == 1 || (answer == 2 && Save());
    }
    static void Recent(string path)
    {
        RecentProjects.Remember(Prefs, path);
        SavePrefs();
    }
    bool Save(bool copy = false)
    {
        if (history == null) return false;
        Pause();
        var path = copy ? null : projectPath;
        if (path == null)
        {
            var d = new SaveFileDialog { Filter = ProjectFilter, DefaultExt = ".miostudio", FileName = Path.GetFileNameWithoutExtension(projectPath ?? P.Source) + ".miostudio", InitialDirectory = P.Source.StartsWith(Path.GetDirectoryName(Sample)!, StringComparison.OrdinalIgnoreCase) ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : Path.GetDirectoryName(P.Source) };
            if (d.ShowDialog(this) != true) return false;
            path = d.FileName;
        }
        try
        {
            if (!path.EndsWith(".miostudio", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(".miostudio");
            ProjectStore.Save(path, P);
            saved = P;
            projectPath = path;
            Recent(path);
            ForgetRecovery();
            UpdateTitle();
            return true;
        }
        catch (Exception e) { Error(e); return false; }
    }

    string? Pick(string filter)
    {
        Pause();
        var d = new OpenFileDialog { Filter = filter, CheckFileExists = true };
        return d.ShowDialog(this) == true ? d.FileName : null;
    }
    void OpenDialog()
    {
        if (working) return;
        if (Pick("MioStudio & Video|*.miostudio;*.mp4;*.mov;*.mkv;*.avi;*.webm;*.m4v;*.gif|" + ProjectFilter + "|" + VideoFilter) is { } path)
            _ = OpenAsync(path);
    }

    public async Task OpenAsync(string path, PointerTrack? track = null, WebcamTrack? webcam = null, string? microphonePath = null)
    {
        if (working || !MayLeave()) return;
        if (webcamWindow != null) { CloseWebcam(); Home(); }
        working = true;
        body.IsEnabled = false;
        title.Text = L("正在载入…", "Opening…");
        try
        {
            path = Path.GetFullPath(path);
            if (!ProjectStore.Local(path)) throw new InvalidDataException(L("请选择本地素材。", "Choose local media."));
            var isFile = path.EndsWith(".miostudio", StringComparison.OrdinalIgnoreCase);
            Project project;
            if (isFile) project = await Task.Run(() => ProjectStore.Load(path));
            else
            {
                var media = await MediaProbe.ReadAsync(path);
                if (media.Width == 0) throw new InvalidDataException(L("未找到视频轨道。", "No video track."));
                string? pointerPath = null;
                if (track != null)
                {
                    pointerPath = Path.ChangeExtension(path, ".miopointer");
                    await Task.Run(() => ProjectStore.SavePointer(pointerPath, track));
                }
                project = Prefs.ApplyToNewProject(new Project
                {
                    Source = path,
                    Width = media.Width,
                    Height = media.Height,
                    Fps = media.Fps,
                    SourceDuration = media.Duration,
                    Clips = [new(0, media.Duration)],
                    HasAudio = media.HasAudio,
                    SystemAudio = track != null && media.HasAudio,
                    Microphone = microphonePath == null ? null : new(microphonePath),
                    Pointer = track ?? PointerTrack.Empty,
                    Webcam = webcam,
                    PointerPath = pointerPath
                }, recording: track != null);
                if (track != null)
                {
                    if (track.DisplayKeys is { Length: > 0 })
                        project = project with { ShowAllKeys = true, Cursor = project.Cursor with { ShowKeys = true } };
                    path = Path.ChangeExtension(path, ".miostudio");
                    ProjectStore.Save(path, project);
                    isFile = true;
                }
            }
            if (history == null)
            {
                await StopHomePreview();
                homeMaximized = WindowState == WindowState.Maximized;
            }
            ReleaseEditor();
            if (history != null) ForgetRecovery();
            bool example = path.Equals(Sample, StringComparison.OrdinalIgnoreCase);
            projectPath = isFile && path != ProjectStore.Recovery && !example ? path : null;
            saved = projectPath == null && !example ? null : project;
            if (projectPath != null) Recent(projectPath);
            history = new(project);
            time = 0;
            toolTab = tab = project.Webcam != null ? Tab.Webcam : project.Pointer.Samples.Length > 0 ? Tab.Cursor : Tab.Scene;
            paneHidden = false;
            selection.Clear();
            if (WindowState != WindowState.Maximized) WindowState = WindowState.Maximized;
            Editor();
            if (Dirty) Recover();
        }
        catch (Exception ex) { Error(ex); }
        finally { working = false; body.IsEnabled = true; UpdateTitle(); }
    }

    internal void Error(Exception ex)
    {
        App.Log(ex);
        Info(L("操作未完成", "Could not finish"), ex.GetBaseException().Message);
    }
    void Info(string headline, string message) => Ask(headline, message, L("知道了", "OK"));
    int Ask(string headline, string message, params string[] labels)
    {
        int answer = -1;
        var buttons = Row();
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        var dialog = Dialog(headline, Stack(Note(message).Pad(0, 8, 0, 24), buttons));
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            var primary = i == labels.Length - 1;
            buttons.Children.Add(Btn(labels[i], () => { answer = index; dialog.Close(); }, primary ? "Text" : "Field", primary ? "Base" : "Text").Pad(6, 0, 0, 0));
        }
        dialog.ShowDialog();
        return answer;
    }
    Window Dialog(string headline, UIElement content, double width = 440, bool closeOnEscape = true)
    {
        var win = new Window
        {
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = width,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.None,
            Background = B("Panel"),
            Foreground = B("Text"),
            ShowInTaskbar = false,
            Title = headline
        };
        var header = Pair(Txt(headline, 18, "Text", true), Tool("\uE8BB", L("关闭", "Close"), win.Close)).Pad(0, 0, 0, 12);
        header.MouseLeftButtonDown += (_, _) => win.DragMove();
        win.AllowsTransparency = true;
        win.Background = System.Windows.Media.Brushes.Transparent;
        win.Content = Box(Stack(header, content).Inset(20), "Panel", 17);
        if (closeOnEscape) win.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) win.Close(); };
        return win;
    }
}
