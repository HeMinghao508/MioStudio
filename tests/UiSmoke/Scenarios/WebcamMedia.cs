using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using MioStudio.Capture;
using MioStudio.Media;
using MioStudio.Core;
using MioStudio.UI;

sealed partial class UiScenarios
{
    async Task CheckWebcamPreflightAsync()
    {
        // An invisible synthetic feed exercises the real preflight UI without opening a device.
        double CountdownY() => Tree(window).OfType<TextBlock>().Single(t => t.Text == "倒计时")
            .TranslatePoint(new Point(), window).Y;
        var before = CountdownY();
        var target = new CaptureTarget(window.Title, new WindowInteropHelper(window).Handle);
        var area = target.GetBounds();
        CheckThat(Kit.Prefs is { Webcam: { X: 0, Y: 1, Size: .3f }, WebcamMargin: 35, WebcamRoundness: .45f, WebcamMirror: false },
            "A new profile starts capture with the bottom-left inset from No padding");
        // Explicit user sizing must override the starter size.
        var initial = WebcamPlacement.Default;
        using var feed = new WebcamFeed(new string[][] { ["-re", "-f", "lavfi", "-i", "testsrc2=size=320x240:rate=30"] }, initial);
        var popup = new WebcamWindow(target, feed) { Opacity = 0, Topmost = false, IsHitTestVisible = false };
        typeof(StudioWindow).GetField("camera", Flags)!.SetValue(window, new AudioDevice("Studio Camera", "synthetic"));
        typeof(StudioWindow).GetField("webcamWindow", Flags)!.SetValue(window, popup);
        popup.Show();
        Run("Home");
        await feed.Ready.WaitAsync(TimeSpan.FromSeconds(8));
        await Save("HomeWithWebcam");
        var captions = Tree(window).OfType<TextBlock>().Select(t => t.Text).ToArray();
        CheckThat(captions.Contains("Studio Camera") && !captions.Any(t => t is "小窗边距" or "小窗圆角" or "水平镜像")
            && Math.Abs(before - CountdownY()) < 1, "Selecting a camera keeps the recording panel compact");
        var overlay = new CaptureTarget(popup.Title, new WindowInteropHelper(popup).Handle);
        var box = overlay.GetBounds();
        CheckThat(popup.HasFrame && Math.Abs(box.Width - Math.Min(area.Width, area.Height) * .24) <= 1
            && box.Height == box.Width && feed.Placement == initial, "Compact 24% preview retains 36% output size");
        popup.MoveInset(area.Left + (area.Width - box.Width) / 2, area.Top + (area.Height - box.Height) / 2);
        CheckThat(Math.Abs(feed.Placement.X - .5) < .01 && Math.Abs(feed.Placement.Y - .5) < .01 &&
            feed.Placement.Size == initial.Size, "Dragging the preview preserves size and normalized position");
        popup.HideForRecording();
        CheckThat(!popup.IsVisible, "Preflight preview hides for recording");
        Run("CloseWebcam");
    }

    async Task CheckWebcamMediaAsync()
    {
        var panel = Value<ContentControl>("inspector");
        Task Import(string file, bool image) => (Task)typeof(StudioWindow).GetMethod("ReplaceWebcamAsync", Flags)!
            .Invoke(window, [file, image])!;
        Hit(Buttons(Value<StackPanel>("rail")).Single(b => Name(b) == "摄像头"));
        CheckThat(Project().Webcam == null && Buttons(panel).Select(b => Name(b)).Contains("图片") &&
            Buttons(panel).Select(b => Name(b)).Contains("视频"), "Image/video choices available without a recording");
        ApplyPreset("无留白");
        CheckThat(Project().Webcam == null && Project().PendingWebcamStyle != null,
            "Applying No padding before adding an inset keeps the editor free of dummy media");
        var photo = Path.Combine(AppContext.BaseDirectory, "Tour", "cover.jpg");
        await Import(photo, true);
        CheckThat(Project().Webcam?.Replacement is { IsImage: true } && Project().Webcam?.Path == null,
            "Attach a standalone picture");
        CheckThat(Project().Webcam!.Style == StylePreset.NoPadding.Webcam && Project().PendingWebcamStyle == null &&
            Project().Webcam!.At(0) == new WebcamPlacement(0, 1, .3f),
            "A later image inset inherits the entire preset including bottom-left placement");
        CheckThat(new[] { "小窗大小", "小窗边距", "小窗圆角", "水平镜像" }.All(label =>
            Tree(panel).Any(control => Name(control) == label)), "Webcam appearance controls remain in the editor");
        Toggle("右上");
        await Save("WebcamImage");
        Toggle("移除小窗");
        CheckThat(Project().Webcam == null, "Remove an imported inset");
        Run("Travel", false);
        CheckThat(Project().Webcam?.Fixed is { X: 1, Y: 0 }, "Undo restores the inset and placement");
        var shot = Project() with { Webcam = new WebcamTrack(Project().Source, Project().SourceDuration,
            [new(0, new(1, 1, .4f))]) { Mirror = true, Margin = 42 } };
        Run("CommitAppearance", shot, null!);
        await Import(photo, true);
        var picture = Project().Webcam;
        Directory.CreateDirectory(ProjectStore.Home);
        var clip = await Task.Run(() => WebcamDemo.Create(Path.Combine(ProjectStore.Home, "Clip.mp4")));
        await Import(clip.Path!, false);
        await Save("WebcamVideo");
        CheckThat(Project().Webcam is { Replacement.IsImage: false, Mirror: true, Margin: 42 } &&
            Value<TextBlock>("notice").Text.Length == 0, "Replace an image with video and retain webcam settings");
        // Put the aperture across the edge of the synthetic avatar and
        // a bright arrow so the same mask can be inspected on both.
        var insetScene = Project() with
        {
            Zooms = [], Captions = [],
            Annotations = [new(0, 3, "arrow", X: .49f, Y: .68f, Width: .34f, Height: .13f, Size: 12)]
        };
        Run("CommitAppearance", insetScene, null!);
        Run("Seek", 1.25, true);
        var view = Value<Image>("screen");
        await Save("InsetBeforeSpotlight", view);
        var aperture = new Annotation(0, 3, "spotlight", X: .68f, Y: .64f, Width: .38f)
            { Spot = new(Follow: false, Feather: .15f) };
        Run("CommitAppearance", insetScene with { Annotations = [aperture, .. insetScene.Annotations] }, null!);
        await Save("InsetWithSpotlight", view);
        Run("Travel", false);
        Run("Travel", false);
        Run("Travel", false);
        CheckThat(Project().Webcam == picture, "Undo returns to image");
        Run("Travel", true);
        Toggle("恢复原摄像头");
        CheckThat(Project().Webcam == shot.Webcam, "Restore the original camera");
        ReturnToHome();
    }
}
