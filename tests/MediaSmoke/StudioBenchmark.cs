using System.Diagnostics;
using System.Security.Cryptography;
using MioStudio.Core;
using MioStudio.Media;
using MioStudio.Rendering;
using SkiaSharp;

// Fixed synthetic input. Hashing, warmup and media inspection are outside the
// timed export. Report the parent process separately from codec processes.
internal static class StudioBenchmark
{
    public static async Task Run(Project source, string movie, bool hardware)
    {
        var project = source with
        {
            Clips = [new(0, 1.5), new(2, 3.5)],
            Zooms = [new(.1, 1.36, 1.75f, .35f, .4f, false), new(1.45, 2.84, 2.1f, .69f, .64f, false)],
            Captions = [new(.15, 2.75, "MioStudio · 录制演示")],
            Annotations = [new(.2, 2.1, "arrow"), new(1.6, 2.8, "rect")],
            Pointer = new(Enumerable.Range(0, 241).Select(i =>
                new PointerSample(i / 60d, .5f + .3f * MathF.Sin(i / 20f), .5f + .2f * MathF.Cos(i / 13f))).ToArray(),
                [new(.4, .7f, .5f)], [])
        };
        using var process = Process.GetCurrentProcess();
        var watch = new Stopwatch();
        var dense = source with { Clips = Enumerable.Range(0, 10000).Select(i => new VideoClip(0, .25)).ToArray() };
        long sum = 0;
        watch.Start();
        for (int i = 0; i < 20000; i++) sum += dense.Locate((i * 487 % 10000) * .25 + .03).Item1;
        watch.Stop();
        if (sum != 99990000) throw new Exception("Clip lookup changed");
        Console.WriteLine($"LOOKUP 10k clips 20k seeks {watch.Elapsed.TotalMilliseconds:F2} ms");
        using (var renderer = new SceneRenderer())
        using (var decoder = new VideoDecoder(project, 1280))
        using (var dest = new SKBitmap(1280, 720, SKColorType.Bgra8888, SKAlphaType.Premul))
        using (var canvas = new SKCanvas(dest))
        using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            for (int i = 0; i < 180; i++)
            {
                double time = i / 60d;
                using var frame = decoder.Frame(time, default);
                renderer.Draw(canvas, frame, dest, project, time, preview: true);
                canvas.Flush();
                hash.AppendData(dest.GetPixelSpan());
            }
            Console.WriteLine($"PIXELS 180 BGRA frames {Convert.ToHexString(hash.GetHashAndReset())}");
        }
        for (int run = 0; run < 3; run++)
        {
            var cpu = process.TotalProcessorTime;
            long allocated = GC.GetTotalAllocatedBytes(true);
            watch.Restart();
            await Exporter.ExportAsync(project, movie, source.Width, source.Height, 60, 1, new Progress<double>(), default, hardware);
            watch.Stop();
            var delta = process.TotalProcessorTime - cpu;
            long bytes = GC.GetTotalAllocatedBytes(true) - allocated;
            process.Refresh();
            Console.WriteLine($"EXPORT {run + 1} hw={hardware} {watch.Elapsed.TotalSeconds:F3}s cpu={delta.TotalSeconds:F3}s " +
                $"alloc={bytes}B peak={process.PeakWorkingSet64 / 1048576d:F1}MiB current={process.WorkingSet64 / 1048576d:F1}MiB");
            var media = await MediaProbe.ReadAsync(movie);
            if (media is not { Fps: 60, HasAudio: true } || media.Width != source.Width ||
                media.Height != source.Height || Math.Abs(media.Duration - 3) > .04)
                throw new Exception("Unexpected output");
        }
        using var decode = new MediaProcess(["-i", movie, "-map", "0:v", "-map", "0:a",
            "-f", "streamhash", "-hash", "sha256", "pipe:1"], default);
        using var reader = new StreamReader(decode.Output);
        Console.WriteLine(await reader.ReadToEndAsync());
        decode.Finish(default);
    }
}
