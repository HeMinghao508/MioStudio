using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using MioStudio.Capture;
using MioStudio.Core;
using MioStudio.Media;
using MioStudio.UI;
using System.Reflection;
using ScreenRecorderLib;

// Run from the repository root on an interactive Windows desktop:
// dotnet run --project tests/CaptureSmoke -c Release
// Default tests use a generated window and no audio or webcam. --devices is
// an explicit opt-in to a single short camera + microphone capture.
internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        string folder = Path.GetFullPath(Path.Combine(".tools", $"capture-ui-{Guid.NewGuid():N}"));
        AppContext.SetData("MioStudio.Profile", folder);
        if (args.Contains("--synthetic-mic"))
        {
            VerifyPendingStartAsync().GetAwaiter().GetResult();
            MicrophoneTests.Run();
            return 0;
        }
        var application = new Application();
        bool hudOnly = args.Contains("--hud-only");
        var animation = new TranslateTransform();
        var window = new Window
        {
            Title = "MioStudio · Capture test",
            Width = 440,
            Height = 260,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowActivated = false,
            ShowInTaskbar = false,
            Opacity = hudOnly ? 0 : 1,
            Background = Brushes.Blue,
            Content = new TextBlock
            {
                Text = "MioStudio   /   Capture test",
                FontSize = 16,
                Foreground = Brushes.White,
                RenderTransform = animation,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        window.Loaded += async (_, _) =>
        {
            int exit = 1;
            try
            {
                if (hudOnly)
                {
                    VerifyKeycapOverlay();
                    await VerifyPlacementAsync(window);
                    application.Shutdown(0);
                    return;
                }
                CheckConfiguration();
                animation.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(10, 200, TimeSpan.FromSeconds(.75))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                });
                if (args.Contains("--split-devices")) await VerifySplitDevicesAsync(window);
                else if (args.Contains("--camera-only")) await VerifyWebcamAsync(window, true);
                else if (args.Contains("--synthetic-camera")) await VerifyWebcamAsync(window, false);
                else if (args.Contains("--devices")) await VerifyShutdownAsync(window, true);
                else
                {
                    await VerifyShutdownAsync(window, false);
                    await CaptureAsync(window);
                    await VerifyWebcamAsync(window, false);
                    await VerifyControlsAsync(window, folder);
                }
                exit = 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); }
            application.Shutdown(exit);
        };
        return application.Run(window);
    }

    // The input enumerator never yields a device or command. Startup must be
    // cancellable without waiting for a first frame or closing the shared feed.
    private static async Task VerifyPendingStartAsync()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IEnumerable<string[]> WaitingCamera()
        {
            release.Task.WaitAsync(TimeSpan.FromSeconds(6)).GetAwaiter().GetResult();
            yield break;
        }
        string file = Path.GetFullPath(Path.Combine(".tools", $"pending-{Guid.NewGuid():N}.mp4"));
        using var feed = new WebcamFeed(WaitingCamera(), WebcamPlacement.Default);
        using var recorder = new RecorderService(feed);
        var target = new CaptureTarget("Pending camera", 0);
        try
        {
            Task start = recorder.StartAsync(target, file, 30, null, null);
            Check(!start.IsCompleted, "Startup did not wait for a first frame.");
            try
            {
                await recorder.StartAsync(target, file, 30, null, null).WaitAsync(TimeSpan.FromSeconds(2));
                throw new Exception("Concurrent start was accepted.");
            }
            catch (InvalidOperationException) { }
            recorder.Dispose();
            try
            {
                await start.WaitAsync(TimeSpan.FromSeconds(2));
                throw new Exception("Startup completed after disposal.");
            }
            catch (OperationCanceledException) { }
            Check(!feed.Ready.IsCompleted && recorder.WebcamPath == null && !File.Exists(file),
                "Disposed startup acquired media or closed the shared feed.");
            Console.WriteLine("PASS pending camera start cancelled and duplicate start rejected, no devices opened");
        }
        finally { release.TrySetResult(); }
    }

    // Two transparent HWNDs, no capture session, no global shortcuts or device access.
    private static async Task VerifyPlacementAsync(Window window)
    {
        static CaptureTarget.Bounds Area(int x, int y, int width, int height) =>
            new() { Left = x, Top = y, Right = x + width, Bottom = y + height };
        var offscreen = Area(1242, 1709, 387, 68);
        var desktop = Area(0, 38, 2560, 1562);
        Check(RecorderBar.Placement(offscreen, desktop, 1.75, false) == (1086, 1490), "Off-screen recovery failed");
        Check(RecorderBar.Placement(Area(-2000, -300, 516, 90), Area(-1920, -250, 1920, 1000), 2, true)
            == (-1218, 612), "Secondary screen with a negative origin");
        Check(RecorderBar.Placement(Area(2490, 1550, 452, 79), desktop, 1.75, false) == (2108, 1521),
            "Partially clipped controls");
        Check(RecorderBar.Placement(Area(40, 50, 452, 79), desktop, 1.75, false) == (40, 50),
            "User position was reset");
        foreach (double dpi in new[] { 1, 1.25, 1.5, 1.75, 2, 2.5, 3 })
        {
            var barSize = Area(0, 0, (int)(258 * dpi), (int)(45 * dpi));
            var (x, y) = RecorderBar.Placement(barSize, desktop, dpi, true);
            Check(Math.Abs(2 * x + barSize.Width - desktop.Width) <= 1 &&
                y + barSize.Height == desktop.Bottom - (int)Math.Round(24 * dpi), "DPI placement " + dpi);
        }

        Application.Current.Resources = new ResourceDictionary { Source = new Uri("/MioStudio;component/UI/Theme.xaml", UriKind.Relative) };
        Kit.SetTheme();
        var target = new CaptureTarget(window.Title, new WindowInteropHelper(window).Handle);
        var hud = new RecorderBar(target) { ShowActivated = false, Opacity = 0 };
        try
        {
            hud.ShowControls();
            await Task.Delay(150);
            var hwnd = new WindowInteropHelper(hud).Handle;
            VerifyControlPointer(hud, target);
            var work = CaptureTarget.WorkArea(hwnd, target);
            CaptureTarget.Bounds Read()
            {
                Check(CaptureTarget.GetWindowRect(hwnd, out var b) && b.Width > 0 && b.Height > 0, "Empty HUD");
                Check(hud.IsVisible && b.Left >= work.Left && b.Right <= work.Right &&
                    b.Top >= work.Top && b.Bottom <= work.Bottom, $"HUD not in work area at ({b.Left},{b.Top})");
                return b;
            }
            var initial = Read();
            var dpi = VisualTreeHelper.GetDpi(hud).DpiScaleY;
            Console.WriteLine($"HUD {initial.Width}x{initial.Height} at {initial.Left},{initial.Top}, work {work.Left},{work.Top}..{work.Right},{work.Bottom}, DPI {dpi * 96}");
            Check(Math.Abs(initial.Left + initial.Right - work.Left - work.Right) <= 2 &&
                Math.Abs(work.Bottom - initial.Bottom - 24 * dpi) <= 2, "HUD was not centered after WPF layout");
            hud.Top -= 36;
            var moved = Read();
            void CheckMinimized()
            {
                Check(hud.ShowInTaskbar && hud.Owner == null && hud.IsVisible && hud.WindowState == WindowState.Minimized,
                    "Hiding controls must leave a minimized taskbar window");
                Check(!CaptureTarget.Visible(hwnd), "Minimized controls still allow demonstration keys");
            }
            void CheckRestored()
            {
                var restored = Read();
                Check(hud.ControlHandle == hwnd && hud.WindowState == WindowState.Normal && CaptureTarget.Visible(hwnd) &&
                    Math.Abs(restored.Left - moved.Left) <= 1 && Math.Abs(restored.Top - moved.Top) <= 1,
                    "Restore changed the recording window or the user's position");
            }
            hud.ToggleVisibility();
            CheckMinimized();
            SystemCommands.RestoreWindow(hud);
            await Task.Delay(100);
            CheckRestored();
            hud.ToggleVisibility();
            CheckMinimized();
            hud.ToggleVisibility();
            await Task.Delay(70);
            CheckRestored();
            Console.WriteLine("PASS native taskbar restore command and shortcut toggle preserve the recording window and position");
            hud.Hide();
            hud.Top = 20000;
            hud.ToggleVisibility();
            await Task.Delay(100);
            Read();
            Console.WriteLine("PASS native control position, hide, restore and off-screen recovery");
        }
        finally { hud.Finish(); }
    }

    private static void VerifyKeycapOverlay()
    {
        var overlay = new KeycapOverlay();
        var down = new bool[256];
        void At(double time, params int[] keys)
        {
            Array.Clear(down);
            foreach (var key in keys) down[key] = true;
            overlay.Update(time, down);
        }
        At(0, 0x41); At(.05, 0x41); At(.1);
        At(.2, 0x41); At(.3, 0x41); At(.4); At(.45, 0x41); At(.46);
        At(.5, 17); At(.52, 17, 16); At(.56, 17, 16, 0x4B); At(.59);
        At(.7, 18); At(.75); At(.8, 32); At(.9);
        At(1, 0x57, 0x44); At(1.1); At(1.2, 91, 16, 0x53); At(1.3);
        At(1.4, 17, 16, 0x78);
        overlay.Leave();
        overlay.IncludeShortcut(new(1.5, "Ctrl + C"));
        At(1.7, 0x4B); At(1.8, 0x4B, 0x70); At(1.85); At(1.9, 0x61);
        var events = overlay.Finish();
        Check(events.Select(k => k.Text).SequenceEqual(["A", "A", "Ctrl + Shift + K", "Alt", "Space",
            "D + W", "Win + Shift + S", "Ctrl + C", "F1", "Num 1"]) && events[0].Time == .2,
            "Synthetic keycap events did not match");
        Console.WriteLine("PASS single keys, repeat edges, solo modifiers, chords, recorder controls and re-entry");
    }

    private static void VerifyControlPointer(RecorderBar bar, CaptureTarget window)
    {
        var handle = new WindowInteropHelper(bar).Handle;
        Check(handle != 0 && handle == bar.ControlHandle, "The recorder must pass the live control handle");
        static Cursor? Query(FrameworkElement element)
        {
            var e = new QueryCursorEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.QueryCursorEvent };
            element.RaiseEvent(e);
            return e.Cursor;
        }
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        FrameworkElement Part(string name) => (FrameworkElement)typeof(RecorderBar).GetField(name, flags)!.GetValue(bar)!;
        Check(Query(Part("status")) == Cursors.Arrow && Query(Part("cancel")) == Cursors.Hand,
            "Control background and buttons need visible cursors");

        var display = RecorderService.GetTargets().First(t => !t.IsWindow);
        foreach (var source in new[] { display, window })
        {
            Check(!source.IncludesCommands(handle), "Controls must not record keyboard input");
            var filter = new PointerSampler.PointerFilter(source, handle);
            Check(filter.Resolve(handle, true, 0, 0) == (true, true, 0, false), "Hover hid the pointer");
            Check(filter.Resolve(handle, true, 1, 1) == (true, true, 0, false), "Control click leaked");
            Check(!filter.Resolve(handle, false, 0, 1).Visible, "Outside target bounds");
            Check(!filter.Resolve(0, true, 0, 0).Visible, "Missing window must stay hidden");
            Check(!new PointerSampler.PointerFilter(source, 0).Resolve(handle, true, 0, 0).Visible,
                "A session without a bar cannot opt other windows into capture");
        }
        var drag = new PointerSampler.PointerFilter(window, handle);
        drag.Resolve(handle, false, 1, 1);
        Check(drag.Resolve(window.Handle, true, 0, 1) == (true, false, 0, false), "Control drag leaked a press");
        Check(drag.Resolve(window.Handle, true, 2, 3) == (true, false, 2, true), "An independent click was lost");
        drag.Resolve(window.Handle, true, 0, 0);
        Check(drag.Resolve(window.Handle, true, 1, 1) == (true, false, 1, true), "Next normal click missing");
        Check(drag.Resolve(handle, true, 0, 1) == (true, true, 0, true), "Crossing controls broke a source drag");
        Check(!new PointerSampler.PointerFilter(display, handle).Resolve(window.Handle, true, 1, 1).Visible,
            "Other app-owned windows must remain excluded");
        var archive = new CursorArchive();
        Check(archive.Arrow(0).Shape == "arrow", "The overlay should record a normal arrow");
        Console.WriteLine("PASS visible live and recorded control cursors, target boundaries, drag and click isolation");
    }

    private static void CheckConfiguration()
    {
        var targets = RecorderService.GetTargets();
        Check(targets.Count > 0 && !targets[0].IsWindow, "Default target is not a display.");
        using var display = targets[0].CreateSource();
        Check(display is DisplayRecordingSource { IsCursorCaptureEnabled: false }, "Display cursor is baked in.");
        MicrophoneTests.CheckRouting();
        var original = new CaptureTarget.Bounds { Right = 1920, Bottom = 1080 };
        var resized = new CaptureTarget.Bounds { Left = -800, Top = 200, Right = 0, Bottom = 1000 };
        var (x, y) = PointerSampler.MapToVideo(original, resized, -800, 600);
        Check(Math.Abs(x - .21875f) < .00001f && y == .5f, "Resized cursor mapping failed.");
    }

    private static async Task CaptureAsync(Window window)
    {
        var test = new CaptureTarget(window.Title, new WindowInteropHelper(window).Handle);
        using var source = test.CreateSource();
        Check(source is WindowRecordingSource { IsCursorCaptureEnabled: false }, "Window cursor is baked in.");
        string path = Path.GetFullPath(Path.Combine(".tools", $"test-{Guid.NewGuid():N}.mp4"));
        try
        {
            using var service = new RecorderService();
            await service.StartAsync(test, path, 60, null, null);
            var active = Stopwatch.StartNew();
            async Task PausedRedAsync(Brush next)
            {
                Check(await service.SetPausedAsync(true), "Pause was not acknowledged");
                active.Stop();
                Check(await service.SetPausedAsync(true), "Repeated pause failed");
                window.Background = Brushes.Red;
                await Task.Delay(400);
                window.Background = next;
                await Task.Delay(100);
                Check(await service.SetPausedAsync(false), "Resume was not acknowledged");
                active.Start();
                Check(await service.SetPausedAsync(false), "Repeated resume failed");
            }
            await Task.Delay(600);
            await PausedRedAsync(Brushes.Blue);
            await Task.Delay(600);
            await PausedRedAsync(Brushes.Lime);
            await Task.Delay(1200);
            active.Stop();
            var track = await service.StopAsync();
            Check(track.Samples.Length > 0 && track.Keys.Length == 0, "Unexpected input track.");
            double pointer = track.Samples[^1].Time;
            Check(Math.Abs(pointer - active.Elapsed.TotalSeconds) < .15, "Pointer clock included paused time.");
            await VerifyVideoAsync(path, pointer);
            await Task.Run(() => CursorTests.Run(path));
        }
        finally { File.Delete(path); }
    }

    // Explicit opt-in. Generated window only, no camera. Nothing is played,
    // logged from the recording, or retained after the format/timing checks.
    private static async Task VerifySplitDevicesAsync(Window window)
    {
        var target = new CaptureTarget(window.Title, new WindowInteropHelper(window).Handle);
        string path = Path.GetFullPath(Path.Combine(".tools", $"split-test-{Guid.NewGuid():N}.mp4"));
        string microphone = Path.ChangeExtension(path, ".mic.flac");
        try
        {
            using var service = new RecorderService();
            await service.StartAsync(target, path, 30, "", "");
            var elapsed = Stopwatch.StartNew();
            await Task.Delay(1400);
            Check(await service.SetPausedAsync(true), "Pause not acknowledged");
            elapsed.Stop();
            await Task.Delay(700);
            Check(await service.SetPausedAsync(false), "Resume not acknowledged");
            elapsed.Start();
            await Task.Delay(1600);
            elapsed.Stop();
            var timer = Stopwatch.StartNew();
            await service.StopAsync();
            timer.Stop();
            Check(service.MicrophonePath == microphone && service.MicrophoneError == null,
                service.MicrophoneError ?? "Microphone sidecar missing");
            Check(service.Webcam == null && service.RecoveryReason == null, "Unexpected stream or recovery");
            var screen = await MediaProbe.ReadAsync(path);
            var mic = await MediaProbe.ReadAsync(microphone);
            Console.WriteLine($"Split sources · active={elapsed.Elapsed.TotalSeconds:F3}s · screen={screen.Duration:F3}s · mic={mic.Duration:F3}s · stop={timer.Elapsed.TotalSeconds:F3}s");
            Check(screen.Width > 0 && screen.HasAudio && mic.Width == 0 && mic.HasAudio, "Incorrect stream routing");
            Check(Math.Abs(screen.Duration - elapsed.Elapsed.TotalSeconds) < .3 &&
                Math.Abs(mic.Duration - elapsed.Elapsed.TotalSeconds) < .15, "Pause leaked to a stream");
            foreach (var file in new[] { path, microphone })
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                using var decode = new MediaProcess(["-xerror", "-i", file, "-map", "0:a:0", "-ar", "48000",
                    "-ac", "1", "-f", "s16le", "pipe:1"], timeout.Token);
                var buffer = new byte[8192];
                long bytes = 0;
                int count;
                while ((count = decode.Output.Read(buffer)) > 0) bytes += count;
                decode.Finish(timeout.Token);
                double seconds = bytes / 96000d;
                Console.WriteLine($"{(file == path ? "Loopback" : "Microphone")} decoded {seconds:F3}s");
                Check(Math.Abs(seconds - elapsed.Elapsed.TotalSeconds) < .3, "Decoded stream duration differs");
            }
            Console.WriteLine("PASS isolated default microphone and loopback, pause/resume and stop");
        }
        finally
        {
            File.Delete(path);
            File.Delete(microphone);
            Check(!File.Exists(path) && !File.Exists(microphone), "Split capture cleanup failed");
            Console.WriteLine("Removed temporary split recording.");
        }
    }

    private static async Task VerifyControlsAsync(Window window, string folder)
    {
        // Use a private profile so testing the actual editor never updates the
        // user's recent items, preferences, autosave or Videos directory.
        Check(MioStudio.Core.ProjectStore.Home == folder, "Test profile should be isolated");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "test.mp4");
        Application.Current.Resources = new ResourceDictionary { Source = new Uri("/MioStudio;component/UI/Theme.xaml", UriKind.Relative) };
        Kit.SetTheme();
        Kit.Prefs.Countdown = 0;
        var target = new CaptureTarget(window.Title, new WindowInteropHelper(window).Handle);
        try
        {
            var bar = new RecorderBar(target) { ShowActivated = false, Opacity = 0 };
            bar.ShowControls();
            using var service = new RecorderService(null, bar.ControlHandle);
            MioStudio.Core.PointerTrack? track;
            var timer = new Stopwatch();
            try
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                Button Control(string name) => (Button)typeof(RecorderBar).GetField(name, flags)!.GetValue(bar)!;
                var stop = Control("stop");
                var pause = Control("pause");
                var run = bar.Run(service, () => service.StartAsync(target, path, 60, null, null));
                for (int i = 0; !stop.IsEnabled && !run.IsCompleted && i < 200; i++) await Task.Delay(50);
                Check(stop.IsEnabled, "Stop button never enabled");
                await Task.Delay(400);
                var hide = Control("hide");
                Check(hide.IsEnabled, "Minimize must work even if the hotkey is unavailable");
                hide.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(500);
                Check(bar.ShowInTaskbar && bar.WindowState == WindowState.Minimized &&
                    !CaptureTarget.Visible(bar.ControlHandle) && !run.IsCompleted, "Recording stopped or controls stayed on screen");
                SystemCommands.RestoreWindow(bar);
                await Task.Delay(700);
                Check(CaptureTarget.Visible(bar.ControlHandle) && !run.IsCompleted && pause.IsEnabled && stop.IsEnabled,
                    "Controls unavailable after native taskbar restore");
                Console.WriteLine("PASS minimize button and native restore during recording");
                pause.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int i = 0; !pause.IsEnabled && i < 80; i++) await Task.Delay(20);
                Check(pause.IsEnabled && stop.IsEnabled, "Could not stop during pause");
                await Task.Delay(200);
                timer.Start();
                stop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(40);
                Check(!pause.IsEnabled && !stop.IsEnabled && !Control("cancel").IsEnabled, "Buttons still active during save");
                track = await run.WaitAsync(TimeSpan.FromSeconds(12));
                Check(track != null && service.RecoveryReason == null, "Stop button did not finalize a paused capture");
            }
            finally { bar.Finish(); }
            Check(!bar.IsVisible, "HUD stayed open");
            var editor = new StudioWindow { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
            editor.Show();
            try
            {
                await editor.OpenAsync(path, track);
                var project = MioStudio.Core.ProjectStore.Load(Path.ChangeExtension(path, ".miostudio"));
                Check(project.Source == path && project.SourceDuration is > 1.2 and < 1.95 && project.Pointer.Samples.Length > 0, "Missing editor project or cursor data");
                Console.WriteLine($"PASS pause → finish button → editor in {timer.Elapsed.TotalSeconds:F3}s with cursor data");
            }
            finally { editor.Close(); }
        }
        finally
        {
            foreach (var name in new[] { "test.mp4", "test.miostudio", "test.miopointer", "settings.json" })
                File.Delete(Path.Combine(folder, name));
            Directory.Delete(folder);
        }
    }

    private static async Task VerifyWebcamAsync(Window window, bool hardware)
    {
        var target = new CaptureTarget(window.Title, new WindowInteropHelper(window).Handle);
        var area = target.GetBounds();
        string file = Path.GetFullPath(Path.Combine(".tools", $"webcam-test-{Guid.NewGuid():N}.mp4"));
        var cameraPath = Path.ChangeExtension(file, ".camera.mp4");
        var initial = WebcamPlacement.Default;
        try
        {
            using var feed = hardware ? new WebcamFeed(RecorderService.GetCameras().First(), initial)
                : new WebcamFeed(new string[][] { ["-re", "-f", "lavfi", "-i", "testsrc2=size=960x540:rate=30"] }, initial);
            var popup = new WebcamWindow(target, feed);
            WebcamTrack? cam;
            PointerTrack? pointer;
            try
            {
                popup.Show();
                await feed.Ready.WaitAsync(TimeSpan.FromSeconds(12));
                await Task.Delay(180);
                Check(popup.HasFrame && popup.IsVisible, "No live camera preview");
                var overlay = new CaptureTarget(popup.Title, new WindowInteropHelper(popup).Handle);
                void CheckBounds(WebcamPlacement placement)
                {
                    var b = overlay.GetBounds();
                    Check(feed.Placement == placement, $"Preview changed capture placement: {feed.Placement} vs {placement}");
                    var expected = new MioStudio.Rendering.WebcamLayout(area.Width, area.Height,
                        placement.Size * (2f / 3f), BaseMargin: popup.EdgeMargin).Box(placement);
                    Check(Math.Abs(b.Left - area.Left - expected.Left) <= 1 && Math.Abs(b.Top - area.Top - expected.Top) <= 1
                        && Math.Abs(b.Width - expected.Width) <= 1 && Math.Abs(b.Height - expected.Height) <= 1,
                        $"Unexpected desktop placement ({b.Left-area.Left},{b.Top-area.Top},{b.Width}x{b.Height}) vs {expected}");
                }
                CheckBounds(initial);
                Check(popup.Excluded, "Capture exclusion unavailable");
                Console.WriteLine("PASS live preview and capture exclusion");
                for (int n=0;n<12;n++)
                {
                    popup.MoveInset(area.Left + n * area.Width / 11, area.Top + (11-n) * area.Height / 11);
                    await Task.Delay(35);
                }
                CheckBounds(initial with { X = 1, Y = 0 });
                popup.ResizeInset(.46f);
                await Task.Delay(60);
                CheckBounds(new WebcamPlacement(1, 0, .46f));
                popup.HideForRecording();
                Check(!popup.IsVisible, "Preview stayed open");
                using var service = new RecorderService(feed);
                await service.StartAsync(target, file, 30, null, null);
                await Task.Delay(870);
                popup.MoveInset(area.Left, area.Top);
                Check(await service.SetPausedAsync(true), "Camera pause");
                popup.ResizeInset(.31f);
                Check(!popup.IsVisible && feed.Placement == new WebcamPlacement(1,0,.46f), "Position changed after start");
                await Task.Delay(420);
                Check(await service.SetPausedAsync(false) && !popup.IsVisible, "Camera resume");
                await Task.Delay(710);
                var sw = Stopwatch.StartNew();
                pointer = await service.StopAsync();
                cam = service.Webcam;
                Check(cam != null && service.WebcamError == null, service.WebcamError ?? "No camera media");
                Console.WriteLine($"PASS preview drag, camera paused and resumed, stop {sw.Elapsed.TotalSeconds:F3}s");
            }
            finally { popup.Close(); }
            Check(cam!.Keys is [{ Time: 0, Placement: { X: 1, Y: 0, Size: .46f } }], "Position or size changed");
            var screen = await MediaProbe.ReadAsync(file);
            var inset = await MediaProbe.ReadAsync(cameraPath);
            Check(!inset.HasAudio && !screen.HasAudio && inset.Width == WebcamTrack.Edge && inset.Height == inset.Width, "Unexpected streams");
            Check(Math.Abs(inset.Duration - pointer!.Samples[^1].Time) < .10 &&
                Math.Abs(inset.Duration - screen.Duration)<.22, "Clock drift");
            Console.WriteLine($"PASS independent silent camera and screen, {inset.Duration:F3}s vs {screen.Duration:F3}s");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            using var raw = new MediaProcess(["-xerror", "-i", cameraPath, "-f", "null", "-"], timeout.Token);
            raw.Finish(timeout.Token);
            var model = new Project { Source = file, SourceDuration = screen.Duration, Clips=[new(0,screen.Duration)],
                Width=screen.Width, Height=screen.Height, Fps=screen.Fps, Webcam=cam };
            using var cameraDecoder = VideoDecoder.Webcam(model, WebcamTrack.Edge)!;
            using var frame = cameraDecoder.Frame(.42,timeout.Token);
            Check(frame.Width==WebcamTrack.Edge, "Could not decode the inset");
            Console.WriteLine("PASS camera stream fully decoded and seek verified");
        }
        finally
        {
            foreach (var temporary in new[] {file, cameraPath})
            {
                for(int attempt=0; ;attempt++)
                {
                    try { File.Delete(temporary); break; }
                    catch(IOException) when (attempt<30) { await Task.Delay(100); }
                }
                Check(!File.Exists(temporary),"Temporary camera test file still present");
            }
            Console.WriteLine("Removed temporary screen and camera recordings.");
        }
    }

    private static async Task VerifyShutdownAsync(Window window, bool devices)
    {
        AudioDevice? camera = null;
        string? microphone = null;
        if (devices)
        {
            var cameras = RecorderService.GetCameras();
            var microphones = RecorderService.GetMicrophones();
            Check(cameras.Count > 0 && microphones.Count > 0, "Camera or microphone is unavailable");
            camera = cameras[0];
            microphone = microphones[0].Id;
            Console.WriteLine("Opt-in hardware test, generated window with camera and microphone.");
        }
        var target = new CaptureTarget(window.Title, new WindowInteropHelper(window).Handle);
        string path = Path.GetFullPath(Path.Combine(".tools", $"capture-test-{Guid.NewGuid():N}.mp4"));
        try
        {
            using var feed = camera == null ? null : new WebcamFeed(camera, WebcamPlacement.Default);
            using var service = new RecorderService(feed);
            await service.StartAsync(target, path, 60, microphone, null);
            Console.WriteLine("Started capture at " + DateTime.Now.ToString("HH:mm:ss.fff"));
            await Task.Delay(devices ? 4800 : 6600);
            if (!devices)
            {
                // Keep the stop command buffered so the native worker never
                // acknowledges it. The service must time out, release the file,
                // recover completed fragments and accept a new session.
                var worker = (Process)typeof(RecorderService).GetField("_worker", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(service)!;
                worker.StandardInput.AutoFlush = false;
            }
            var timer = Stopwatch.StartNew();
            Console.WriteLine("Requested stop at " + DateTime.Now.ToString("HH:mm:ss.fff"));
            var stop = service.StopAsync();
            Check(ReferenceEquals(stop, service.StopAsync()), "Multiple stops must share a result");
            var track = await stop;
            timer.Stop();
            var info = await MediaProbe.ReadAsync(path);
            Console.WriteLine($"{(devices ? "Devices" : "Interrupted")} · stop={timer.Elapsed.TotalSeconds:F3}s · duration={info.Duration:F3}s · audio={info.HasAudio} · recovered={service.RecoveryReason != null}");
            Check(track.Samples.Length > 0 && info.Width > 0 && info.Duration > 0 && !info.HasAudio, "Missing video or baked microphone");
            if (devices)
            {
                Check(service.Webcam != null && service.WebcamError == null, "Missing camera track");
                Check(service.MicrophonePath != null && service.MicrophoneError == null, "Missing microphone track");
                Check(service.RecoveryReason == null && Math.Abs(info.Duration - 4.8) < .7, "Hardware stop was incomplete");
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                using var decode = new MediaProcess(["-xerror", "-i", path, "-i", service.MicrophonePath!,
                    "-map", "0:v:0", "-map", "1:a:0", "-f", "null", "-"], timeout.Token);
                decode.Finish(timeout.Token);
                Console.WriteLine("PASS both audio and video fully decoded");
            }
            else
            {
                Check(service.RecoveryReason?.Contains("stalled") == true, "Stop watchdog was not exercised");
                Check(timer.Elapsed.TotalSeconds is >= 7.9 and < 16, "Stop watchdog did not bound the wait");
                Check(info.Duration is > 4 and < 6.85, "Recovered footage should end at the original stop request");
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                using var decode = new MediaProcess(["-xerror", "-i", path, "-map", "0:v:0", "-f", "null", "-"], timeout.Token);
                decode.Finish(timeout.Token);
                Console.WriteLine("PASS recovered video fully decoded");
            }
        }
        finally
        {
            for (int retry = 0; ; retry++)
            {
                try { File.Delete(path); File.Delete(Path.ChangeExtension(path,".camera.mp4")); File.Delete(Path.ChangeExtension(path, ".mic.flac")); break; }
                catch (IOException) when (retry < 20) { await Task.Delay(100); }
            }
            Check(!File.Exists(path), "Capture test file still present");
            Console.WriteLine("Removed temporary recording.");
        }
    }

    private static async Task VerifyVideoAsync(string path, double pointer)
    {
        // Decode at 10 Hz to check timestamps and that a paused red frame never leaked.
        var info = new ProcessStartInfo(Path.GetFullPath(".tools/ffmpeg/ffmpeg.exe"))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
            ArgumentList = { "-v", "error", "-i", path, "-vf", "fps=10,scale=1:1", "-pix_fmt", "rgb24", "-f", "rawvideo", "-" }
        };
        using var decoder = Process.Start(info)!;
        using var rgb = new MemoryStream();
        await decoder.StandardOutput.BaseStream.CopyToAsync(rgb);
        await decoder.WaitForExitAsync();
        Check(decoder.ExitCode == 0, "MP4 decoding failed.");
        var pixels = rgb.ToArray();
        double duration = pixels.Length / 30d;
        int blue = 0, green = 0;
        for (int i = 0; i < pixels.Length; i += 3)
        {
            if (pixels[i + 2] > 160) blue++;
            if (pixels[i + 1] > 160) green++;
            Check(pixels[i] < 160, $"A paused frame leaked at {i / 30d:F1}s of {duration:F1}s.");
        }
        Console.WriteLine($"Window capture · video={duration:F1}s · cursor={pointer:F3}s · blue={blue} · green={green}");
        Check(blue >= 9 && green >= 9 && Math.Abs(pointer - duration) < .2, "Video or pause timing failed.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
