using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MioStudio.Core;
using MioStudio.Media;
using MioStudio.UI;

internal static class TimelineWaveforms
{
    public static void Run()
    {
        var file = Path.Combine(AppContext.BaseDirectory, $"wave-{Guid.NewGuid():N}.m4a");
        try
        {
            using var generator = new MediaProcess(["-f", "lavfi", "-i", "sine=frequency=441:duration=600",
                "-af", "volume='if(between(t,100,110),0,4)':eval=frame",
                "-c:a", "aac", "-b:a", "48k", "-threads", "1", file], CancellationToken.None);
            generator.Finish(CancellationToken.None);
            Measure(file);
        }
        finally { File.Delete(file); }
    }

    internal static IEnumerable<ImageDrawing> WaveDrawings(Drawing drawing)
    {
        if (drawing is ImageDrawing { ImageSource: BitmapSource } image) yield return image;
        if (drawing is DrawingGroup group)
            foreach (var child in group.Children)
                foreach (var imageDrawing in WaveDrawings(child)) yield return imageDrawing;
    }

    internal static IEnumerable<BitmapSource> Images(Drawing drawing) =>
        WaveDrawings(drawing).Select(item => (BitmapSource)item.ImageSource);

    // Read the composited pixels. Comparing with a quiet patch of the same
    // band cancels gradients and mute overlays, not the waveform itself.
    internal static int PeakHeight(RenderTargetBitmap frame, Rect band, double pulseX, double quietX)
    {
        const int width = 12;
        int top = (int)Math.Ceiling(band.Top) + 1;
        int height = (int)Math.Floor(band.Bottom) - top - 1;
        byte[] Patch(double x)
        {
            var bytes = new byte[width * height * 4];
            frame.CopyPixels(new Int32Rect((int)x - width / 2, top, width, height), bytes, width * 4, 0);
            return bytes;
        }
        var pulse = Patch(pulseX);
        var quiet = Patch(quietX);
        int first = height, last = -1;
        for (int y = 0; y < height; y++)
        {
            int contrast = 0;
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                contrast += pulse[i] + pulse[i + 1] + pulse[i + 2] - quiet[i] - quiet[i + 1] - quiet[i + 2];
            }
            if (contrast < 24 * width) continue;
            first = Math.Min(first, y);
            last = y;
        }
        if (last < 0) return 0;
        if (Math.Abs(top + (first + last + 1) / 2d - (band.Top + band.Height / 2)) > 1.5)
            throw new InvalidOperationException("Gain shifted the waveform away from its centerline");
        return last - first + 1;
    }

    static void Measure(string file)
    {
        var timer = Stopwatch.StartNew();
        var peaks = MediaProbe.WaveformAsync(file, 2600, 100, 120, CancellationToken.None).GetAwaiter().GetResult();
        if (peaks.Length != 2600 || peaks[600] > .02f || peaks[1950] < .35f)
            throw new InvalidOperationException("Waveform sample at a trimmed source offset");
        Console.WriteLine($"Peak generation for 20s used from 600s of AAC: {timer.Elapsed.TotalMilliseconds:F1}ms");
        foreach (var (count, recording) in new[] { (0, false), (1, false), (5, false), (1, true) })
        {
            var project = new Project
            {
                Source = "synthetic.mp4", Width = 2560, Height = 1600, Fps = 60, SourceDuration = 20,
                HasAudio = recording, SystemAudio = recording, Microphone = recording ? new("synthetic.flac") : null,
                Clips = [new(0, 20)], Zooms = [new(1, 8), new(10, 19)],
                Audio = Enumerable.Repeat(new AudioClip(file, 0, 100, 120, SourceDuration: 600), count).ToArray()
            };
            var view = new Timeline(project, []);
            if (recording) view.Peaks = view.MicrophonePeaks = peaks;
            var pending = view.Dispatcher.InvokeAsync(view.LoadAudioPeaks).Task.Unwrap();
            var wait = new DispatcherFrame();
            _ = pending.ContinueWith(_ => wait.Continue = false, TaskScheduler.Default);
            Dispatcher.PushFrame(wait);
            pending.GetAwaiter().GetResult();
            const int width = 1960, height = 345;
            var host = new Border { Width = width, Height = height, Background = Kit.B("Panel"), Child = view };
            host.Measure(new(width, height));
            host.Arrange(new(0, 0, width, height));
            var pixels = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            host.UpdateLayout();
            if (recording)
            {
                var folded = WaveDrawings(VisualTreeHelper.GetDrawing(view)).ToArray();
                if (folded.Length != count + 2 || folded[0].Rect != folded[1].Rect || folded.Any(w => !w.ImageSource.IsFrozen))
                    throw new InvalidOperationException("Both frozen source images must occupy one band when folded");
                view.AudioExpanded = true;
                host.UpdateLayout();
            }
            var images = Images(VisualTreeHelper.GetDrawing(view)).ToArray();
            var maxWidth = Math.Ceiling(width * VisualTreeHelper.GetDpi(view).DpiScaleX);
            if (images.Length != count + (recording ? 2 : 0) || images.Any(i => !i.IsFrozen || i.PixelWidth > maxWidth))
                throw new InvalidOperationException("Expected frozen waveforms for both expanded video channels and imported music");
            if (recording && count == 1)
            {
                var bands = WaveDrawings(VisualTreeHelper.GetDrawing(view)).OrderBy(w => w.Rect.Top).ToArray();
                (int Music, int Mic) Levels(double gain)
                {
                    view.SetProject(project with { Audio = [project.Audio[0] with { Volume = gain }] });
                    host.UpdateLayout();
                    var frame = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                    frame.Render(host);
                    if (!images.SequenceEqual(Images(VisualTreeHelper.GetDrawing(view))))
                        throw new InvalidOperationException("Music gain recreated source waveforms");
                    int Height(int i) => PeakHeight(frame, bands[i].Rect, view.X(16), view.X(6));
                    return (Height(2), Height(1));
                }
                var quiet = Levels(.25);
                var normal = Levels(1);
                var loud = Levels(2);
                var muted = Levels(0);
                if (!(0 < quiet.Music && quiet.Music < normal.Music && normal.Music < loud.Music && muted.Music == 0 &&
                    normal.Mic > 0 && normal.Mic == quiet.Mic && normal.Mic == loud.Mic && normal.Mic == muted.Mic))
                    throw new InvalidOperationException($"Independent music gain: {quiet}, {normal}, {loud}, {muted}");
                Console.WriteLine("PASS imported volume changes waveform height without moving or rerasterizing other channels");
            }
            view.SetProject(project with
            {
                Volume = 0,
                Microphone = project.Microphone is { } mic ? mic with { Volume = .8 } : null,
                Audio = project.Audio.Select(a => a with { Volume = .4 }).ToArray()
            });
            view.MoveHead(.4, true);
            host.UpdateLayout();
            if (!images.SequenceEqual(Images(VisualTreeHelper.GetDrawing(view))))
                throw new InvalidOperationException("Volume or playhead changes rebuilt the waveform");
            foreach (bool rebuild in new[] { false, true })
            {
                var times = new List<double>();
                for (int frame = 0; frame < 74; frame++)
                {
                    timer.Restart();
                    if (rebuild) view.Refresh();
                    view.MoveHead(frame / 60d, true);
                    host.UpdateLayout();
                    pixels.Render(host);
                    if (frame > 9) times.Add(timer.Elapsed.TotalMilliseconds);
                }
                times.Sort();
                Console.WriteLine($"{images.Length} audio layers, recording={recording}, rebuild={rebuild}, median={times[32]:F2}ms p95={times[60]:F2}ms");
            }
            view.ZoomTo(75);
            host.UpdateLayout();
            if (Images(VisualTreeHelper.GetDrawing(view)).Any(i => i.PixelWidth > maxWidth))
                throw new InvalidOperationException("Zoom rasterized a waveform outside the viewport");
        }
    }
}
