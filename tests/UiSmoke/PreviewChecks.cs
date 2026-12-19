using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using MioStudio.Core;
using MioStudio.Media;
using MioStudio.UI;
using SkiaSharp;

// Measure the actual WPF presenter without recording a screen or using audio.
// A write means WPF accepted a frame, not that a monitor scanned it out.
internal static class PreviewChecks
{
    public static async Task Run(bool benchmark)
    {
        int width = benchmark ? 3840 : 640, height = benchmark ? 2160 : 360;
        var path = Path.Combine(ProjectStore.Home, $"preview-{Guid.NewGuid():N}.mp4");
        Directory.CreateDirectory(ProjectStore.Home);
        await Task.Run(() =>
        {
            using var generate = new MediaProcess(["-f", "lavfi", "-i",
                $"testsrc2=duration=4:size={width}x{height}:rate=60", "-c:v", "libx264",
                "-preset", "ultrafast", "-g", "60", "-threads", "4", "-an", path], default);
            generate.Finish(default);
        });
        var p = new Project
        {
            Source = path, Width = width, Height = height, SourceDuration = 4, Fps = 60,
            Clips = [new(0, 4)], Zooms = [new(.1, 1.36, 1.75f, .35f, .4f, false), new(1.45, 2.84, 2.1f, .69f, .64f, false)],
            Captions = [new(.15, 2.75, "MioStudio · 录制演示")],
            Annotations = [new(.2, 2.1, "arrow"), new(1.6, 2.8, "rect")],
            Pointer = new(Enumerable.Range(0, 241).Select(i =>
                new PointerSample(i / 60d, .5f + .3f * MathF.Sin(i / 20f), .5f + .2f * MathF.Cos(i / 13f))).ToArray(),
                [new(.4, .7f, .5f)], [])
        };
        var image = new Image();
        var host = new Window { Content = image, Width = 900, Height = 540, Opacity = 0,
            ShowActivated = false, ShowInTaskbar = false };
        host.Show();
        try
        {
            if (benchmark)
            {
                var plain = p with { Zooms = [], Pointer = PointerTrack.Empty, Annotations = [], Captions = [] };
                await Measure("motion", p);
                await Measure("default", plain);
                await Measure("full", plain with { Scene = new() { Padding = 0, Radius = 0, Shadow = 0 } });
                // Retain the original scenes above for comparisons across releases.
                var fresh = Preferences.ForNewUser();
                await Measure("new-user", fresh.ApplyToNewProject(plain));
                await Measure("new-user-motion", fresh.ApplyToNewProject(p));
            }
            else
            {
                using var preview = new Preview(image, width);
                await CheckFrames(preview, image, p);
            }
            async Task Measure(string name, Project project)
            {
                image.Source = null;
                using var preview = new Preview(image, width);
                Console.WriteLine("Scene: " + name);
                await Benchmark(preview, image, project);
            }
        }
        finally
        {
            for (int attempt = 0; ; attempt++)
            {
                try { File.Delete(path); break; }
                catch (IOException) when (attempt < 100) { await Task.Delay(20); }
            }
            host.Close();
        }
    }

    private static async Task<double> Next(Preview preview, Image image, Action request)
    {
        var complete = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var descriptor = DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image))!;
        void Changed(object? sender, EventArgs e) => complete.TrySetResult(Stopwatch.GetTimestamp());
        void Error(string message) => complete.TrySetException(new IOException(message));
        var previous = image.Source;
        if (previous != null) previous.Changed += Changed;
        descriptor.AddValueChanged(image, Changed);
        preview.Failed += Error;
        try
        {
            long start = Stopwatch.GetTimestamp();
            request();
            return Stopwatch.GetElapsedTime(start, await complete.Task.WaitAsync(TimeSpan.FromSeconds(15))).TotalMilliseconds;
        }
        finally
        {
            preview.Failed -= Error;
            descriptor.RemoveValueChanged(image, Changed);
            if (previous != null) previous.Changed -= Changed;
        }
    }

    private static byte[] Read(Image image, int width, int height)
    {
        if (image.Source is not WriteableBitmap bitmap || bitmap.PixelWidth != width || bitmap.PixelHeight != height)
            throw new Exception("Unexpected preview size");
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        return pixels;
    }

    private static async Task CheckFrames(Preview preview, Image image, Project p)
    {
        using var decoder = new PreviewPlayer(p, p.Width);
        using var composer = new FrameComposer(p.Width);
        async Task At(Project project, double time, Action? request = null)
        {
            await Next(preview, image, request ?? (() => preview.Request(project, time)));
            var (w, h) = project.OutputSize((int)Math.Round(p.Width * Math.Min(project.Aspect, 1 / project.Aspect)));
            var actual = Read(image, w, h);
            using var frame = await decoder.FrameAsync(time);
            using var target = new FrameSurface(w, h, SKAlphaType.Premul);
            composer.Draw(target, frame, project, time, default);
            if (!target.Pixels.GetPixelSpan().SequenceEqual(actual))
                throw new Exception($"WPF pixels differ from reference at {time} s");
        }
        await At(p, 0);
        await At(p, .62);
        await At(p.WithAspect(1), 1.72);
        await At(p, .23);
        await At(p, .43, () =>
        {
            preview.Play(1.2);
            preview.Request(p, 1.2);
            preview.Pause();
            preview.Request(p, .43);
        });
        await At(p, .6, () =>
        {
            preview.Request(p with { Source = p.Source + ".missing" }, .8);
            preview.Request(p, .6);
        });
        // A missing inset fails after the presenter has locked its raster.
        // Verify no damaged frame reaches WPF and the same buffer can recover.
        var previous = image.Source;
        var before = Read(image, p.Width, p.Height);
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Error(string message) => failed.TrySetResult();
        preview.Failed += Error;
        try
        {
            preview.Request(p.WithWebcamReplacement(new(p.Source + ".missing")), .75);
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { preview.Failed -= Error; }
        if (!before.AsSpan().SequenceEqual(Read(image, p.Width, p.Height)))
            throw new Exception("Failed inset changed WPF pixels");
        await At(p, .75);
        if (previous != image.Source) throw new Exception("Recovery replaced the display");
        var fast = p with { Clips = [new(.2, 1.4, 8), new(2.1, 3.9, 12)] };
        preview.Play(0);
        for (int n = 0; n < 18; n++)
        {
            preview.Request(fast, n / 60d);
            await Task.Delay(2);
        }
        preview.Pause();
        await At(p, 1.72);
        var saved = image.Source;
        bool changed = false;
        saved.Changed += (_, _) => changed = true;
        preview.Request(p, 1);
        preview.Dispose();
        preview.Dispose();
        await Task.Delay(100);
        if (changed || saved != image.Source) throw new Exception("Stale preview write after shutdown");
        Console.WriteLine("PASS WPF pixel parity, resize, interrupted playback, failed inset, source change and shutdown");
    }

    private static async Task Benchmark(Preview preview, Image image, Project p)
    {
        using var process = Process.GetCurrentProcess();
        var first = await Next(preview, image, () => preview.Request(p, 0));
        preview.Play(0);
        var times = new List<double>();
        for (int i = 1; i <= 100; i++)
        {
            var ms = await Next(preview, image, () => preview.Request(p, i / 60d));
            if (i > 10) times.Add(ms);
        }
        times.Sort();
        process.Refresh();
        Console.WriteLine($"UI 3840x2160 60fps first={first:F2}ms serial={times.Count} " +
            $"mean={times.Average():F2}ms median={times[times.Count/2]:F2}ms p95={times[85]:F2}ms " +
            $"peak={process.PeakWorkingSet64 / 1048576d:F1}MiB");

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int i = 20; i <= 100; i += 20)
        {
            await Next(preview, image, () => preview.Request(p, i / 60d));
            var bitmap = (WriteableBitmap)image.Source;
            if (bitmap.PixelWidth != p.Width || bitmap.PixelHeight != p.Height)
                throw new Exception("Unexpected preview resolution");
            int stride = p.Width * 4;
            var block = new byte[stride * 16];
            for (int y = 0; y < p.Height; y += 16)
            {
                int rows = Math.Min(p.Height - y, 16);
                bitmap.CopyPixels(new Int32Rect(0, y, p.Width, rows), block, stride, 0);
                hash.AppendData(block.AsSpan(0, stride * rows));
            }
        }
        Console.WriteLine($"UI 5 samples {Convert.ToHexString(hash.GetHashAndReset())}");

        await Next(preview, image, () => preview.Request(p, 0));
        var writes = new List<double>();
        var timer = new Stopwatch();
        void Changed(object? sender, EventArgs e) => writes.Add(timer.Elapsed.TotalMilliseconds);
        var view = image.Source;
        view.Changed += Changed;
        timer.Start();
        using var ticks = new PeriodicTimer(TimeSpan.FromSeconds(1d / 60));
        for (int i = 1; i <= 180; i++)
        {
            await ticks.WaitForNextTickAsync();
            preview.Request(p, i / 60d);
        }
        timer.Stop();
        view.Changed -= Changed;
        if (writes.Count < 2 || image.Source != view) throw new Exception("WPF playback stopped");
        var intervals = writes.Zip(writes.Skip(1), (a, b) => b - a).Order().ToArray();
        Console.WriteLine($"UI paced requests=180 duration={timer.Elapsed.TotalSeconds:F3}s writes={writes.Count} " +
            $"rate={writes.Count/timer.Elapsed.TotalSeconds:F2}/s gap95={intervals[(int)Math.Ceiling(intervals.Length * .95) - 1]:F2}ms");
    }
}

