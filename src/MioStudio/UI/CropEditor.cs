using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MioStudio.Core;
using MioStudio.Media;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    void ShowCrop()
    {
        if (working || history == null || screen.IsMouseCaptured) return;
        Pause();
        CropDialog().ShowDialog();
    }

    Window CropDialog()
    {
        var project = P;
        var scene = project.Scene;
        double at = StageTime;
        var source = new Size(project.Width, project.Height);
        double original = source.Width / source.Height;
        double Resolve(double? value) => value == 0 ? original : value ?? 0;
        var cropAspect = scene.CropAspect;
        (string Name, double? Ratio)[] ratios =
            [(L("自由比例", "Free"), null), (L("原始比例", "Original"), 0),
             .. SceneStyle.FixedRatios.Select(r => (r.Name, (double?)r.Ratio))];
        var current = ratios.FirstOrDefault(r => r.Ratio == cropAspect, ratios[0]);
        var initial = new Rect(new Point(source.Width * scene.CropLeft, source.Height * scene.CropTop),
            new Point(source.Width * (1d - scene.CropRight), source.Height * (1d - scene.CropBottom)));
        var crop = new CropCanvas(source, initial, Resolve(current.Ratio));
        var status = Txt(L("正在读取画面…", "Loading frame…"), 13, "Muted");
        status.HorizontalAlignment = HorizontalAlignment.Center;
        double maxWidth = Math.Clamp(ActualWidth - 64, 600, 960);
        double maxHeight = Math.Clamp(ActualHeight - 178, 280, 640);
        double width = Math.Clamp((maxHeight - 32) * original + 72, 600, maxWidth);
        var stage = new Grid
        {
            Height = Math.Clamp((width - 72) / original + 32, 260, maxHeight),
            Children = { crop, status }
        };

        var footer = GridOf([-1, 0, -1]).Pad(0, 16, 0, 0);
        var dialog = Dialog(L("裁剪画面", "Crop source"), Stack(Box(stage, "Stage", 12), footer), width, false);
        var readout = Txt("", 13, "Muted");
        readout.HorizontalAlignment = HorizontalAlignment.Center;
        void MeasureCrop() => readout.Text = $"{Math.Max(1, Math.Round(crop.Selection.Width))} × {Math.Max(1, Math.Round(crop.Selection.Height))} px";
        crop.Changed += MeasureCrop;
        MeasureCrop();

        var choices = new List<(string, Action)>();
        var ratio = MenuButton(current.Name, () => choices, 110, "\uE91B");
        foreach (var item in ratios) choices.Add((item.Name, () => Select(item)));
        void Select((string Name, double? Ratio) choice, bool reset = false)
        {
            current = choice;
            crop.SetAspect(Resolve(choice.Ratio), reset);
            PressMenu.SetCurrent(ratio, choice.Name);
            if (ratio.Content is StackPanel row && row.Children[1] is TextBlock label) label.Text = choice.Name;
        }
        var reset = Btn(L("重置", "Reset"), () => Select(ratios[0], true));
        var cancel = Btn(L("取消", "Cancel"), dialog.Close, "Field");
        var apply = Btn(L("确认", "Apply"), Apply, "Text", "Base");
        apply.IsDefault = true;
        apply.MinWidth = cancel.MinWidth = 72;
        ratio.MinWidth = 110;
        foreach (var button in new[] { ratio, reset, cancel, apply }) button.Height = 32;
        footer.Children.Add(Row(ratio, reset.Pad(8, 0, 0, 0)));
        footer.Children.Add(readout.At(1));
        footer.Children.Add(Row(cancel, apply.Pad(8, 0, 0, 0)).At(2));
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (PressMenu.HandleKey(e) || e.Key != Key.Escape) return;
            e.Handled = true;
            if (!crop.End(cancel: true)) dialog.Close();
        };

        void Apply()
        {
            if (!crop.Ready) return;
            var r = crop.Selection;
            if (r != initial || current.Ratio != scene.CropAspect)
            {
                var next = scene with
                {
                    CropAspect = current.Ratio,
                    CropLeft = (float)(r.Left / source.Width),
                    CropRight = (float)Math.Max(0, 1 - r.Right / source.Width),
                    CropTop = (float)(r.Top / source.Height),
                    CropBottom = (float)Math.Max(0, 1 - r.Bottom / source.Height)
                };
                if (next != scene) Commit(project with { Scene = next }, inspect: true);
            }
            dialog.Close();
        }

        apply.IsEnabled = reset.IsEnabled = ratio.IsEnabled = false;
        var stop = new CancellationTokenSource();
        dialog.Closed += (_, _) => { stop.Cancel(); stop.Dispose(); };
        dialog.Loaded += async (_, _) =>
        {
            var token = stop.Token;
            try
            {
                int pixels = (int)Math.Ceiling(crop.View.Width * VisualTreeHelper.GetDpi(crop).DpiScaleX);
                var frame = await Task.Run(() => CropFrame(project, at, pixels, token), token);
                if (token.IsCancellationRequested) return;
                crop.SetFrame(frame);
                status.Visibility = Visibility.Collapsed;
                apply.IsEnabled = reset.IsEnabled = ratio.IsEnabled = true;
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                App.Log(ex);
                status.Text = L("无法读取画面，请检查源视频。", "Cannot read the frame. Check the source video.");
            }
        };
        return dialog;
    }

    // Decode one uncomposited frame with the same clip/time mapping as playback.
    static BitmapSource CropFrame(Project project, double at, int width, CancellationToken token)
    {
        using var decoder = new VideoDecoder(project, Math.Max(1, width));
        using var frame = decoder.Frame(at, token);
        var image = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32,
            null, frame.GetPixels(), frame.ByteCount, frame.RowBytes);
        image.Freeze();
        return image;
    }
}
