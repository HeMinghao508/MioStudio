using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MioStudio.Capture;
using MioStudio.Core;
using MioStudio.Media;
using MioStudio.UI;
using NAudio.CoreAudioApi;

internal sealed class RecordingHome
{
    // Optional enumeration only. Don't open capture or loopback clients.
    internal static void CheckEndpointIds()
    {
        using var devices = new MMDeviceEnumerator();
        foreach (bool input in new[] { false, true })
        {
            var endpoints = input ? RecorderService.GetMicrophones() : RecorderService.GetSpeakers();
            foreach (var item in endpoints)
            {
                using var endpoint = devices.GetDevice(item.Id);
                if (endpoint.DataFlow != (input ? DataFlow.Capture : DataFlow.Render))
                    throw new InvalidOperationException("Recorder endpoint does not match its audio meter.");
            }
            Console.WriteLine($"PASS {endpoints.Count} {(input ? "input" : "output")} IDs, no audio clients started");
        }
    }

    private sealed class Meter(int seed) : IAudioLevelMonitor
    {
        private readonly Random random = new(seed);
        public int Samples;
        public float Peak => MathF.Pow(MathF.Abs(MathF.Sin(++Samples * .157f)), 2) * random.NextSingle() * .84f;
        public AudioLevelState State { get; set; } = AudioLevelState.Ready;
        public bool Closed;
        public void Dispose() => Closed = true;
        public Task StopAsync() { Dispose(); return Task.CompletedTask; }
    }

    private readonly Meter input = new(42), output = new(138);
    private RecordingAudio mic = null!, system = null!;
    private string[] paths = [];
    private readonly List<string> recycleRequests = [];
    private bool allowRecycle;

    public StudioWindow Create()
    {
        var tour = ProjectStore.Load(TourFixture.FileName);
        string[] names = ["设计演示", "Mio 2026-12-17 22-55-06-125", "20261218-142756", "色彩与图形", "界面设计演示与操作说明", "短片", "20261218-123401", "封面", "片头", "最后一项"];
        paths = names.Select(n => Path.Combine(ProjectStore.Home, n + ".miostudio")).ToArray();
        double[] start = [0, 4.4, 8.3, 6, 1.6, 7.5, 3, 5, 9];
        for (int i = 0; i < start.Length; i++)
            ProjectStore.Save(paths[i], tour with { Clips = [new(start[i], 11)] });
        Kit.Prefs.Recent = paths;
        Kit.Prefs.Pinned = [paths[0]];
        mic = new(true, () => [new AudioDevice("Studio USB Microphone", "mic")], (_, _) => input);
        system = new(false, () => [new AudioDevice("扬声器 (Realtek Audio)", "out")], (_, _) => output);
        return new StudioWindow(mic, system, path =>
        {
            recycleRequests.Add(path);
            if (!allowRecycle || path != paths[1]) return false;
            File.Move(path, path + ".recycled");
            return true;
        });
    }

    public async Task Verify(StudioWindow win, Func<string, FrameworkElement?, Task> save, Action<bool,string> check)
    {
        static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T match) yield return match;
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
                foreach (var hit in Find<T>(child)) yield return hit;
        }
        Button Control(string name) => Find<Button>(win).First(b => b.IsVisible && AutomationProperties.GetName(b) == name);
        void Click(string name) => Control(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void SelectDevice(string label, Key position)
        {
            var button = Find<Button>(win).Single(b => AutomationProperties.GetName(b).StartsWith(label + " · "));
            var picker = PressMenu.Toggle(button)!;
            picker.Navigate(position);
            picker.Navigate(Key.Enter);
        }
        async Task Wait(Func<bool> done, string reason)
        {
            for (int i = 0; i < 180 && !done(); i++) await Task.Delay(40);
            check(done(), reason);
        }
        bool Has(string label) => Find<TextBlock>(win).Any(t => t.Text == label);
        bool KeyChoice(bool enabled) =>
            Kit.Prefs.ShowAllKeysOnCapture == enabled && ProjectStore.LoadPreferences().ShowAllKeysOnCapture == enabled &&
            Control("显示所有按键").Content is Border track && track.Background == Kit.B(enabled ? "Accent" : "Track");
        int Images() => Find<Surface>(win).Count(s => s.Fill is ImageBrush);
        Button FrameRate() => Find<Button>(win).Single(b => b.IsVisible &&
            Find<TextBlock>(b).Any(t => t.Text == $"{Kit.Prefs.CaptureFps} fps"));
        void CheckRecordingHeader()
        {
            win.UpdateLayout();
            var shell = (FrameworkElement)win.Content;
            Rect Bounds(FrameworkElement e) => e.TransformToVisual(shell).TransformBounds(new Rect(e.RenderSize));
            var wordmarks = Find<TextBlock>(shell).Where(t => t.IsVisible && t.Text == "MioStudio").ToArray();
            var images = Find<Image>(shell).Where(i => i.IsVisible && i.Source != null).Select(Bounds).ToArray();
            var chrome = Bounds(Control("设置"));
            var heading = Bounds(Find<TextBlock>(shell).Single(t => t.IsVisible && t.Text == "新建录制"));
            var open = Find<Button>(shell).Single(b => b.IsVisible && Find<TextBlock>(b).Any(t => t.Text == "打开工程或视频"));
            var action = Bounds(open);
            bool InTitleBar(Rect bounds) => bounds.Width > 0 && bounds.Height > 0 &&
                chrome.Top <= bounds.Top + bounds.Height / 2 && bounds.Top + bounds.Height / 2 <= chrome.Bottom;
            check(InTitleBar(heading) && InTitleBar(action) && open.IsEnabled &&
                heading.Right <= action.Left && action.Right <= chrome.Left,
                $"Recording heading and open button share the title bar at {win.Width}×{win.Height}");
            check(wordmarks.Length == 1 && images.All(i => i.Top >= chrome.Bottom),
                "Recording home has one wordmark and no duplicate logo in the title bar");
            var name = Bounds(wordmarks.Single());
            var logo = images.Single(i => i.Right <= name.Left && i.Top < name.Bottom && i.Bottom > name.Top);
            check(logo.Width > 0 && Math.Abs(logo.Width - logo.Height) < 1 &&
                Math.Abs(logo.Top + logo.Height / 2 - name.Top - name.Height / 2) < name.Height * .25,
                "Square logo and MioStudio text share a horizontal centerline");
            var brand = Rect.Union(logo, name);
            var record = Bounds(Find<Button>(shell).Single(b => b.IsVisible && Find<TextBlock>(b).Any(t => t.Text == "开始录制")));
            var keys = Bounds(Control("显示所有按键"));
            check(keys.Width > 0 && keys.Top >= Bounds(Find<TextBlock>(shell).Single(t => t.Text == "倒计时")).Bottom &&
                keys.Bottom < record.Top && keys.Right <= record.Right + 1 &&
                !Find<TextBlock>(shell).Any(t => t.IsVisible && t.Text.Length > 0 &&
                    Bounds(t).Top >= keys.Bottom && Bounds(t).Bottom <= record.Top && Bounds(t).Right <= record.Right + 1),
                "The keyboard switch fits above the record button without an extra text row");
            var source = Bounds(Find<TextBlock>(shell).Single(t => t.IsVisible && t.Text == "录制来源"));
            check(brand.Top >= chrome.Bottom && brand.Bottom <= source.Top && brand.Left >= record.Left &&
                brand.Right <= record.Right && Math.Abs(brand.Left + brand.Width / 2 - record.Left - record.Width / 2) < record.Width * .04,
                $"Brand centered in the recording card at {win.Width}×{win.Height}");
            var picker = FrameRate();
            var fps = Bounds(picker);
            check(picker.IsEnabled && fps.Width > 0 && fps.Height > 0 && new Rect(shell.RenderSize).Contains(fps)
                && fps.Left >= source.Right && fps.Top < source.Bottom && fps.Bottom > source.Top && !brand.IntersectsWith(fps),
                "Frame-rate picker stays on the source row and clear of branding");
        }
        await Wait(() => Images() >= 5, "Visible projects decode thumbnails");
        CheckRecordingHeader();
        check(KeyChoice(false), "A fresh profile starts with key display off");
        check(Images() < paths.Length && !Has("Mio 2026-12-17 22-55-06-125") && Has("00:06   ·   1920 × 1200"),
            "Compact title, trimmed duration and limited prefetch");
        var first = await ProjectThumbnail.LoadAsync(paths[0], default);
        var other = await ProjectThumbnail.LoadAsync(paths[1], default);
        byte[] Bytes(BitmapSource s) { byte[] data = new byte[s.PixelWidth*s.PixelHeight*4]; s.CopyPixels(data, s.PixelWidth*4, 0); return data; }
        check(first != null && first.Image.IsFrozen && first == await ProjectThumbnail.LoadAsync(paths[0], default)
            && other != null && !Bytes(other.Image).SequenceEqual(Bytes(first.Image)), "Cached thumbnail pixels reflect different cuts");
        check(!mic.Blocked && mic.RecordingId == null && system.RecordingId == null && input.Samples == 0 && output.Samples == 0, "Audio off on launch");
        SelectDevice("系统声音", Key.End);
        await Wait(() => output.Samples >= 8, "System meter alone");
        check(system.RecordingId == "out" && input.Samples == 0, "Independent audio routing");
        await save("RecordingOne", null);
        SelectDevice("麦克风", Key.End);
        await Wait(() => input.Samples >= 12, "Simultaneous meters");
        check(mic.RecordingId == "mic" && !mic.Blocked && Find<AudioBars>(win).Count(g => g.IsVisible) == 2, "Active devices show two compact meters");
        await save("Recording", null);
        input.State = AudioLevelState.Muted;
        await Wait(() => Has("已静音"), "Muted is distinct from off");
        output.State = AudioLevelState.Unavailable;
        await Wait(() => Has("不可用") && system.Blocked, "Unavailable device is visible");
        SelectDevice("系统声音", Key.Home);
        check(output.Closed && !system.Blocked && system.RecordingId == null && !Find<AudioBars>(win).Any(g => g.IsVisible), "Stopping one channel releases it");
        Click("搜索工程");
        var filter = Find<TextBox>(win).Single(t => AutomationProperties.GetName(t) == "搜索工程");
        filter.Text = "最后一项";
        await Wait(() => Has("文件已移动或丢失"), "Search finds missing project");
        filter.Text = "设计演示";
        await Wait(() => Images() == 2, "Search lazily loads matching covers");
        filter.Clear();
        Click("搜索工程");
        input.State = AudioLevelState.Ready;
        win.Width = win.MinWidth;
        win.Height = win.MinHeight;
        await save("RecordingSmall", null);
        CheckRecordingHeader();
        Click("显示所有按键");
        check(KeyChoice(true), "Enabling all keys updates the switch and saves immediately");
        CheckRecordingHeader();
        await save("RecordingAllKeys", null);
        Click("显示所有按键");
        check(KeyChoice(false), "Disabling all keys saves immediately");
        var manage = Find<Button>(win).Where(b => AutomationProperties.GetName(b) == "管理工程").ToArray();
        var menu = PressMenu.Toggle(manage[1])!;
        menu.Navigate(Key.Home);
        menu.Navigate(Key.Enter);
        await Wait(() => Kit.Prefs.Pinned.First() == paths[1], "Management menu pins selected project");
        win.UpdateLayout();
        void Delete(FrameworkElement control) => control.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(win), Environment.TickCount, Key.Delete) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        void Answer(string caption, string? expected = null)
        {
            win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, () =>
            {
                var prompt = win.OwnedWindows.Cast<Window>().Single(w => w.IsVisible);
                prompt.Opacity = 0;
                var choice = Find<Button>(prompt).SingleOrDefault(b => Equals(b.Content, caption));
                if (choice == null || expected != null && !Find<TextBlock>(prompt).Any(t => t.Text.Contains(expected)))
                {
                    prompt.Close();
                    throw new InvalidOperationException("Wrong project or confirmation dialog");
                }
                choice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
        }
        string deletion = RecentProjects.Title(paths[1]);
        Click(deletion);
        await save("RecentSelected", null);
        Answer("取消", paths[1]);
        Delete(Control(deletion));
        check(recycleRequests.Count == 0 && File.Exists(paths[1]) && Has(deletion), "Cancelling leaves project and recent entry intact");
        Answer("移到回收站", paths[1]);
        Answer("知道了");
        Delete(Control(deletion));
        check(recycleRequests.SequenceEqual([paths[1]]) && Kit.Prefs.Pinned.Contains(paths[1]) && Has(deletion),
            "Failed recycling keeps the pinned entry");
        Click("搜索工程");
        filter.Text = "12-17";
        Delete(filter);
        check(recycleRequests.Count == 1 && File.Exists(paths[1]), "Del in search never recycles a project");
        Click("搜索工程");
        Click(deletion);
        allowRecycle = true;
        Answer("移到回收站", paths[1]);
        Delete(Control(deletion));
        check(recycleRequests.SequenceEqual([paths[1], paths[1]]) && File.Exists(paths[1] + ".recycled") &&
            !RecentProjects.Entries(ProjectStore.LoadPreferences()).Contains(paths[1]) && !Has(deletion) && File.Exists(paths[0]),
            "Successful recycling clears only the selected project from pinned and recents");
        win.Width = 950;
        win.Height = 638;
        typeof(StudioWindow).GetMethod("Theme", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(win, ["light"]);
        await Wait(() => Images() >= 5, "Light theme restores thumbnails");
        await save("RecordingLight", null);
        CheckRecordingHeader();
        Click("显示所有按键");
        int nextFps = Kit.Prefs.CaptureFps == 60 ? 30 : 60;
        var rates = PressMenu.Toggle(FrameRate())!;
        rates.Navigate(nextFps == 30 ? Key.Home : Key.End);
        rates.Navigate(Key.Enter);
        check(Kit.Prefs.CaptureFps == nextFps && Has($"{nextFps} fps"), "Frame-rate selection updates the recording home");
        await Task.Yield();
        win.UpdateLayout();
        check(KeyChoice(true), "Changing frame rate preserves the saved key display choice");
        bool Selected(Button row) => AutomationProperties.GetItemStatus(row) == "已选中";
        string previous = Path.GetFileNameWithoutExtension(paths[3]);
        string projectName = Path.GetFileNameWithoutExtension(paths[0]);
        Click(previous);
        await Task.Yield();
        check(Selected(Control(previous)) && Has("开始录制") && !input.Closed && mic.RecordingId == "mic",
            "Single click selects a project and keeps the recording home with live audio preview");
        Click(projectName);
        var selected = Control(projectName);
        check(Selected(selected) && !Selected(Control(previous)) && selected.IsEnabled,
            "Choosing another project clears the previous selection");
        selected.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = Button.MouseDoubleClickEvent
        });
        await Wait(() => win.Title.StartsWith(projectName, StringComparison.Ordinal) && !Has("开始录制"),
            "Left double-click opens the selected project in the editor");
        check(input.Closed && mic.RecordingId == null, "Opening editor releases the preview");
        typeof(StudioWindow).GetMethod("Home", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(win, null);
        win.UpdateLayout();
        check(KeyChoice(true), "Returning from the editor keeps the recording preference");
        Click("显示所有按键");
        check(KeyChoice(false), "Turning the switch back off persists after returning home");
    }
}
