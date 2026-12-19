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
        if (history != null) ForgetRecovery();
        history = null;
        saved = null;
        projectPath = null;
        UpdateTitle();
        if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
        var root = GridOf([0, 14, 322]);
        root.MaxWidth = 1080;
        root.MaxHeight = 550;
        root.Margin = new(16, 6, 16, 16);
        var content = Stack();
        var record = Btn(Row(new Ellipse { Width = 13, Height = 13, Fill = Brushes.White }, Txt(L("开始录制", "Start recording"), 15, "#FFFFFF", true).Pad(10, 0, 0, 0)),
            () => _ = RecordAsync(), "#DA464A");
        record.Height = 44;
        var capture = GridOf([0], 0, -1);
        capture.Children.Add(Scroll(content.Pad(18, 14, 18, 0)));
        capture.Children.Add(record.Pad(18, 10, 18, 17).At(0, 1));
        root.Children.Add(Box(capture, "Panel", 17));
        try { if (target == null && RecorderService.GetTargets() is { Count: > 0 } targets) target = targets[0]; }
        catch (Exception e) { App.Log(e); }
        var brand = Wordmark(48, 27);
        brand.HorizontalAlignment = HorizontalAlignment.Center;
        content.Children.Add(brand);
        var fps = MenuButton($"{Prefs.CaptureFps} fps", () => Preferences.CaptureRates.Select(n => ($"{n} fps", (Action)(() => { Prefs.CaptureFps = n; Home(); }))));
        var select = MenuButton(target?.Name ?? L("选择录制来源", "Select source"), () =>
            RecorderService.GetTargets().Select(t => ((t.IsWindow ? L("窗口  ·  ", "Window  ·  ") : "") + t.Name, (Action)(() =>
            {
                target = t;
                webcamWindow?.Retarget(t);
                Home();
            }))), 192);
        var source = Pair(Txt(L("录制来源", "Source"), 14, "Text", true), Row(select, fps.Pad(8, 0, 0, 0)));
        var divider = Separator();
        content.Children.Add(source);
        content.Children.Add(divider);
        content.Children.Add(speaker.View());
        content.Children.Add(mic.View());
        content.Children.Add(DevicePicker.Create("\uE714", L("摄像头 · 叠加", "Camera overlay"), camera,
            RecorderService.GetCameras, device => { ChooseWebcam(device); Home(); })
            .Tip(L("拖动小窗定位，滚轮调大小。开录后预览自动隐藏。", "Drag to position, scroll to resize. The preview hides when recording starts.")));
        var clock = MenuButton(Prefs.Countdown == 0 ? L("关闭", "Off") : Prefs.Countdown + " s", () =>
            Preferences.Countdowns.Select(n => (n == 0 ? L("关闭", "Off") : n + " s", (Action)(() => { Prefs.Countdown = n; Home(); }))));
        content.Children.Add(Pair(Row(Glyph("\uE916", 16, "Muted").Pad(0, 0, 12, 0), Txt(L("倒计时", "Countdown"))), clock).Pad(0, 6, 0, 0));

        var keyRow = GridOf([28, 0]);
        keyRow.Children.Add(Glyph("\uE765", 16, "Muted"));
        keyRow.Children.Add(Toggle(L("显示所有按键", "Show all keys"), Prefs.ShowAllKeysOnCapture, enabled =>
        {
            Prefs.ShowAllKeysOnCapture = enabled;
            SavePrefs();
        }).At(1));
        content.Children.Add(keyRow.Tip(L("开启后，录制会保存单键和组合键的键名。", "When enabled, recordings save individual key names and shortcuts.")));

        capture.SizeChanged += (_, e) =>
        {
            bool compact = e.NewSize.Height < 440;
            brand.Margin = new(0, compact ? 8 : 16, 0, compact ? 18 : 28);
            divider.Margin = new(0, compact ? 6 : 9, 0, compact ? 6 : 9);
            keyRow.Margin = new(0, compact ? 8 : 12, 2, 4);
        };

        root.Children.Add(Box(Projects().Pad(12, 10, 12, 14), "Panel", 17).At(2));
        body.Content = root;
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
