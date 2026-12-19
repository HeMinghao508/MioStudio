using System.Diagnostics;
using System.Security.Cryptography;
using MioStudio.Core;
using MioStudio.Rendering;
using SkiaSharp;

// Deliberately uses only the draw API so the same source runs against a baseline.
internal static class LayerBenchmark
{
    public static void Run()
    {
        const int count = 24000, width = 320, height = 180;
        var marks = new Annotation[count];
        var captions = new Caption[count];
        for (int i = 0; i < count; i++)
        {
            marks[i] = new(i, i + 1.25, "line", X: .3f + (i % 7) * .06f, Size: 4, Animate: false)
                { Glow = 0, Shadow = 0 };
            captions[i] = new(i, i + .91, "MioStudio " + (i % 7));
        }
        // A long-lived early item defeats a backwards scan with a prefix maximum.
        marks[0] = marks[0] with { Kind = "rect", Width = .9f, Height = .85f, End = count };
        var model = new Project
        {
            Source = "synthetic", Width = width, Height = height, Fps = 60,
            SourceDuration = count, Clips = [new(0, count)], Cursor = new() { Visible = false },
            Scene = new() { Padding = 0, Radius = 0, Shadow = 0, Background = "solid" },
            Annotations = marks, Captions = captions
        };
        using var source = new SKBitmap(width, height);
        source.Erase(new SKColor(44, 50, 65));
        using var pixels = new SKBitmap(width, height);
        using var canvas = new SKCanvas(pixels);
        void Measure(string name, Project project, Func<int, double> time)
        {
            using var renderer = new SceneRenderer();
            void Draw(int i) => renderer.Draw(canvas, source, pixels, project, time(i));
            long cold = Stopwatch.GetTimestamp();
            Draw(0);
            Draw(1);
            double setup = Stopwatch.GetElapsedTime(cold).TotalMilliseconds;
            using var proof = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (int i = 0; i < 32; i++)
            {
                Draw(i * 13);
                proof.AppendData(pixels.GetPixelSpan());
            }
            var times = new double[360];
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < times.Length; i++)
            {
                long start = Stopwatch.GetTimestamp();
                Draw(i);
                times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            allocated = (GC.GetAllocatedBytesForCurrentThread() - allocated) / times.Length;
            Array.Sort(times);
            Console.WriteLine($"{name}, {count} annotations + {count} captions, first 2 draws {setup:F2} ms, " +
                $"mean {times.Average():F4} ms, p50 {times[180]:F4} ms, p95 {times[342]:F4} ms, {allocated} B/frame, " +
                $"SHA256 {Convert.ToHexString(proof.GetHashAndReset())}");
        }
        Measure("Playback", model, i => 12000 + i / 60d);
        var random = new Random(535);
        var shuffled = model with { Annotations = marks.ToArray(), Captions = captions.ToArray() };
        random.Shuffle(shuffled.Annotations);
        random.Shuffle(shuffled.Captions);
        Measure("Random seeks, unsorted layers", shuffled, i => i * 7919 % count + .125);
    }
}
