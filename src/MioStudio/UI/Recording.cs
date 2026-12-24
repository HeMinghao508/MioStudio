using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using MioStudio.Capture;
using MioStudio.Core;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    CaptureTarget? target;
    readonly RecordingAudio mic, speaker;
    AudioDevice? camera;
    WebcamWindow? webcamWindow;
    bool homeMaximized;

    void CloseWebcam()
    {
        var window = webcamWindow;
        camera = null;
        webcamWindow = null;
        if (window == null) return;
        Prefs.Webcam = window.Feed.Placement;
        window.Close();
    }

    void ChooseWebcam(AudioDevice? device)
    {
        CloseWebcam();
        if (device == null || target == null) return;
        var feed = new WebcamFeed(device, Prefs.Webcam);
        try
        {
            var window = new WebcamWindow(target, feed, Prefs.WebcamRoundness, Prefs.WebcamMirror)
                { EdgeMargin = Prefs.WebcamMargin };
            webcamWindow = window;
            camera = device;
            window.Failed += error =>
            {
                if (working || webcamWindow != window) return;
                CloseWebcam();
                Home();
                App.Log(error);
                Info(L("摄像头不可用", "Camera unavailable"), L("请检查摄像头连接、权限及其他应用的占用情况。", "Check the connection, permissions and other camera apps."));
            };
            window.Closed += (_, _) =>
            {
                if (webcamWindow != window) return;
                Prefs.Webcam = feed.Placement;
                webcamWindow = null;
                camera = null;
                if (!working && history == null) Home();
            };
            window.Show();
        }
        catch (Exception ex)
        {
            CloseWebcam();
            feed.Dispose();
            Error(ex);
        }
    }

    void Home()
    {
        ReleaseEditor();
        body.Content = null;
        bool returning = history != null;
        if (returning) ForgetRecovery();
        history = null;
        saved = null;
        projectPath = null;
        UpdateTitle();
        // Opening an editor maximizes the window. Rebuilding the recorder for a
        // menu choice or theme change must leave the current window alone.
        if (returning) WindowState = homeMaximized ? WindowState.Maximized : WindowState.Normal;

        var viewport = GridOf([0]).Pad(16, 6, 16, 16);
        var root = GridOf([0, 14, 0]);
        root.ColumnDefinitions[0].Width = new(1.65, GridUnitType.Star);
        root.ColumnDefinitions[2].MinWidth = 322;
        root.Children.Add(Box(RecordingOptions(), "Panel", 17));
        root.Children.Add(Box(Projects().Pad(12, 10, 12, 14), "Panel", 17).At(2));
        viewport.Children.Add(root);
        viewport.SizeChanged += (_, e) =>
        {
            // Keep the outside gutters independent of the controls' scale.
            double scale = Math.Clamp(Math.Min(e.NewSize.Width / 1120, e.NewSize.Height / 660), 1, 1.25);
            root.LayoutTransform = scale == 1 ? Transform.Identity : new ScaleTransform(scale, scale);
        };
        body.Content = viewport;
    }

    Grid RecordingOptions()
    {
        var content = GridOf([0], 0, 0, -1, 0, 0, 0, 0, 0, -1).Pad(20, 8, 20, 18);
        var rows = content.RowDefinitions;
        rows[0].Height = new(2.5, GridUnitType.Star);
        rows[1].Height = new(1.15, GridUnitType.Star);
        rows[7].MaxHeight = 74;
        content.Children.Add(new Viewbox
        {
            Child = Wordmark(48, 27), MaxHeight = 62, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 20, 0, 14)
        });

        try { if (target == null && RecorderService.GetTargets() is { Count: > 0 } targets) target = targets[0]; }
        catch (Exception e) { App.Log(e); }
        var fps = DevicePicker.Choice($"{Prefs.CaptureFps} fps", () => Preferences.CaptureRates.Select(n => ($"{n} fps", (Action)(() => { Prefs.CaptureFps = n; Home(); }))));
        var select = DevicePicker.Choice(target?.Name ?? L("选择录制来源", "Select source"), () =>
            RecorderService.GetTargets().Select(t => ((t.IsWindow ? L("窗口  ·  ", "Window  ·  ") : "") + t.Name, (Action)(() =>
            {
                target = t;
                webcamWindow?.Retarget(t);
                Home();
            }))), 192);
        var source = Pair(Txt(L("录制来源", "Source"), 14, "Text", true), Row(select, fps.Pad(8, 0, 0, 0)));
        content.Children.Add(source.At(0, 1));
        content.Children.Add(Separator().Pad(0, 4, 0, 6).At(0, 2));
        for (int i = 3; i <= 6; i++)
        {
            var rule = Separator().Pad(0, 0, 0, 0);
            rule.VerticalAlignment = VerticalAlignment.Bottom;
            rule.Opacity = .45;
            rule.IsHitTestVisible = false;
            content.Children.Add(rule.At(0, i));
        }
        content.Children.Add(speaker.View().At(0, 3));
        content.Children.Add(mic.View().At(0, 4));
        content.Children.Add(DevicePicker.Create("\uE714", L("摄像头 · 叠加", "Camera overlay"), camera,
            RecorderService.GetCameras, device => { ChooseWebcam(device); Home(); })
            .Tip(L("拖动小窗定位，滚轮调大小。开录后预览自动隐藏。", "Drag to position, scroll to resize. The preview hides when recording starts.")).At(0, 5));
        var clock = DevicePicker.Choice(Prefs.Countdown == 0 ? L("关闭", "Off") : Prefs.Countdown + " s", () =>
            Preferences.Countdowns.Select(n => (n == 0 ? L("关闭", "Off") : n + " s", (Action)(() => { Prefs.Countdown = n; Home(); }))));
        content.Children.Add(Pair(Row(Glyph("\uE916", 16, "Muted").Pad(0, 0, 12, 0), Txt(L("倒计时", "Countdown"))), clock).At(0, 6));

        var keyRow = GridOf([28, 0]);
        keyRow.Children.Add(Glyph("\uE765", 16, "Muted"));
        keyRow.Children.Add(Toggle(L("显示所有按键", "Show all keys"), Prefs.ShowAllKeysOnCapture, enabled =>
        {
            Prefs.ShowAllKeysOnCapture = enabled;
            SavePrefs();
        }).At(1));
        content.Children.Add(keyRow.Tip(L("开启后，录制会保存单键和组合键的键名。", "When enabled, recordings save individual key names and shortcuts.")).At(0, 7));

        var record = Btn(Row(new Ellipse { Width = 13, Height = 13, Fill = Brushes.White },
            Txt(L("开始录制", "Start recording"), 15, "#FFFFFF", true).Pad(10, 0, 0, 0)), () => _ = RecordAsync(), "#DA464A");
        record.Height = 44;
        content.Children.Add(record.Pad(0, 12, 0, 0).At(0, 8));
        return content;
    }

    Task StopHomePreview()
    {
        CancelCovers();
        return Task.WhenAll(mic.StopAsync(), speaker.StopAsync());
    }

    async Task RecordAsync()
    {
        if (working) return;
        if (target == null) { Info(L("没有可用的录制来源", "No source"), L("请先选择屏幕或窗口。", "Select a display or window first.")); return; }
        if (mic.Blocked || speaker.Blocked)
        {
            Info(L("音频设备未就绪", "Audio device not ready"),
                L("请等待连接完成，或切换、关闭不可用的音频设备。", "Wait for the device to connect, or switch or disable the unavailable input."));
            return;
        }
        working = true;
        body.IsEnabled = false;
        var micId = mic.RecordingId;
        var speakerId = speaker.RecordingId;
        if (webcamWindow != null) Prefs.Webcam = webcamWindow.Feed.Placement;
        SavePrefs();
        bool showAllKeys = Prefs.ShowAllKeysOnCapture;
        var hud = new RecorderBar(target, showAllKeys);
        string? file = null;
        PointerTrack? track = null;
        WebcamTrack? webcam = null;
        string? cameraError = null, microphoneError = null, microphonePath = null;
        Exception? failure = null;
        string? recovered = null;
        try
        {
            Directory.CreateDirectory(ProjectStore.Videos);
            await StopHomePreview();
            file = RecentProjects.NewRecording(ProjectStore.Videos, DateTime.Now);
            webcamWindow?.HideForRecording();
            Hide();
            hud.ShowControls();
            using var recorder = new RecorderService(webcamWindow?.Feed, hud.ControlHandle, showAllKeys);
            track = await hud.Run(recorder, () => recorder.StartAsync(target, file, Prefs.CaptureFps, micId, speakerId));
            recovered = recorder.RecoveryReason;
            if (recorder.Webcam is { } captured)
                webcam = captured with { Roundness = Prefs.WebcamRoundness, Mirror = Prefs.WebcamMirror,
                    Margin = Prefs.WebcamMargin, AvoidCursor = true };
            cameraError = recorder.WebcamError;
            microphonePath = recorder.MicrophonePath;
            microphoneError = recorder.MicrophoneError;
            if (track == null && hud.Started)
            {
                if (File.Exists(file)) File.Delete(file);
                if (recorder.WebcamPath is { } sidecar) File.Delete(sidecar);
                if (microphonePath != null) File.Delete(microphonePath);
            }
        }
        catch (Exception e) { failure = e; }
        finally
        {
            CloseWebcam();
            hud.Finish();
            working = false;
            body.IsEnabled = true;
            Show();
            Activate();
        }
        // Close the topmost HUD before any modal error or recovery message.
        if (failure != null)
        {
            App.Log(failure);
            string detail = failure is TimeoutException ? L("设备未在限定时间内响应。", "A capture device did not respond in time.") : failure.Message;
            if (file != null && File.Exists(file))
                detail += L($"\n\n已保留录制文件，部分片段可能不完整。\n{file}", $"\n\nThe recording was retained and may be incomplete.\n{file}");
            Home();
            Info(L("录制未能正常完成", "Recording interrupted"), detail);
            return;
        }
        if (track != null && file != null)
        {
            await OpenAsync(file, track, webcam, microphonePath);
            if (history == null) Home();
            if (microphoneError != null)
            {
                App.Log(new IOException(microphoneError));
                Info(L("麦克风录制中断", "Microphone interrupted"),
                    L("录屏已保留，麦克风音轨未正常完成。请检查麦克风连接和权限。",
                      "Screen capture saved. The microphone track was interrupted. Check the connection and permissions."));
            }
            if (speakerId != null && history != null && !P.SystemAudio)
                Info(L("未录到系统声音", "System audio missing"),
                    L("录屏中没有系统音轨，请检查播放设备。", "The recording has no system audio track. Check the playback device."));
            if (cameraError != null)
            {
                App.Log(new IOException(cameraError));
                Info(L("摄像头录制中断", "Camera interrupted"),
                    L("屏幕录制已保留。摄像头文件未正常完成，未加入工程。", "Screen capture saved. The incomplete camera file was left out of the project."));
            }
            if (recovered != null)
            {
                App.Log(new IOException(recovered));
                if (history != null)
                    Info(L("已恢复录制", "Recording recovered"),
                        L("设备未正常结束。已恢复写完的片段，最后几秒可能缺失，请检查片尾。", "Recovered completed fragments. Check the end of the recording for missing frames."));
            }
        }
        else Home();
    }
}
