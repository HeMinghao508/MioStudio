using System.Diagnostics;
using System.Security.Cryptography;
using MioStudio.Core;
using MioStudio.Media;
using MioStudio.Rendering;
using SkiaSharp;

static class CutPlayback
{
    public static async Task Run(Project source)
    {
        var cut = source with
        {
            Clips = [new(0, 1), new(3.85, 5)],
            Pointer = new([new(0, .2f, .3f), new(1, .2f, .3f), new(3.85, .8f, .7f), new(5, .8f, .7f)], [], [])
        };
        await CheckAudio(cut);
        await CheckFrames(source, cut);
        await CheckEdits(source);
        await CheckFastCut(source);
        await CheckInterruptedPlayback(cut);
    }

    static async Task CheckAudio(Project cut)
    {
        using var mix = new AudioMix(cut, 0, default, playback: true);
        byte[] sound = new byte[AudioMix.Frame(.04) * 8];
        using var offline = new AudioMix(cut, 0, default);
        byte[] reference = new byte[sound.Length];
        double audio = 0;
        for (int i = 0; i < 26; i++)
        {
            var watch = Stopwatch.StartNew();
            mix.Read(sound, 0, sound.Length);
            if (i == 25) audio = watch.Elapsed.TotalMilliseconds;
            offline.Read(reference, 0, reference.Length);
            if (!sound.AsSpan().SequenceEqual(reference)) throw new Exception($"Audio samples differ at block {i}");
            if (i > 14) await Task.Delay(35);
        }
        Console.WriteLine($"Audio first B block: {audio:F2} ms");
    }

    static async Task CheckFrames(Project source, Project cut)
    {
        using var player = new PreviewPlayer(cut, 1280);
        using var renderer = new SceneRenderer();
        using var dst = new SKBitmap(1280, 720, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(dst);
        using var warm = await player.FrameAsync(0);
        renderer.Draw(canvas, warm, dst, cut, 0, true);
        var hashes = new Dictionary<int, byte[]>();
        var playback = Stopwatch.StartNew();
        var times = new List<double>();
        for (int f = 0; f <= 66; f++)
        {
            double t = f / 60d;
            double wait = t - playback.Elapsed.TotalSeconds;
            if (wait > 0) await Task.Delay(TimeSpan.FromSeconds(wait));
            var watch = Stopwatch.StartNew();
            using var frame = await player.FrameAsync(t, playing: true);
            double decode = watch.Elapsed.TotalMilliseconds;
            renderer.Draw(canvas, frame, dst, cut, t, true);
            double cost = watch.Elapsed.TotalMilliseconds;
            times.Add(cost);
            if (f is >= 58 and <= 62)
            {
                Console.WriteLine($"Frame {f}: decode {decode:F2} ms, total {cost:F2} ms");
                hashes[f] = SHA256.HashData(frame.GetPixelSpan());
            }
        }
        Console.WriteLine($"Median {times.Order().ElementAt(times.Count/2):F2} ms, cut {times[60]:F2} ms");
        using var baseline = new VideoDecoder(source, 1280);
        foreach (var (f, hash) in hashes)
        {
            using var expected = baseline.Frame(f < 60 ? f / 60d : 3.85 + (f - 60) / 60d, default);
            if (!hash.SequenceEqual(SHA256.HashData(expected.GetPixelSpan()))) throw new Exception($"Wrong frame at cut {f}");
        }
        Console.WriteLine("PASS exact screen pixels on both sides and identical mixed audio across cut");
    }

    static async Task CheckEdits(Project source)
    {
        // Reorder, a continuous split, a small deletion, changes of speed,
        // then a seek during warmup. Use a synthetic file for the inset too.
        var p = source with
        {
            Clips = [new(2.25, 2.75), new(2.75, 3), new(.375, 1.375, 2), new(1.55, 2.55, .5)],
            Webcam = new(source.Source, source.Duration, [new(0, WebcamPlacement.Default)])
        };
        using var prepared = new VideoDecoder(p, 480);
        using var plain = new VideoDecoder(p, 480);
        using var camera = VideoDecoder.Webcam(p, 360)!;
        using var reference = VideoDecoder.Webcam(p, 360)!;
        foreach (var (time, playing) in new[] { (.35, true), (.58, true), (.75, true), (.775, true), (1.2, true),
            (1.25, true), (1.31, true), (.63, true), (.06, false), (.61, true), (.755, true), (.61, false) })
        {
            using var screen = prepared.Frame(time, default, playing);
            using var inset = camera.Frame(time, default, playing);
            using var expected = plain.Frame(time, default);
            using var expectedInset = reference.Frame(time, default);
            if (!screen.GetPixelSpan().SequenceEqual(expected.GetPixelSpan()) ||
                !inset.GetPixelSpan().SequenceEqual(expectedInset.GetPixelSpan()))
                throw new Exception($"Stale screen or webcam frame at {time}");
            if (playing && time == .58) await Task.Delay(140);
        }
        Console.WriteLine("PASS screen and inset at reordered, split, retimed and interrupted cuts");
    }

    static async Task CheckFastCut(Project source)
    {
        var p = source with
        {
            Clips = [new(0, .513), new(.513, 3.713, 20), new(3.713, 4.7)],
            Webcam = new(source.Source, source.Duration, [new(0, WebcamPlacement.Default)])
        };
        using var screen = new VideoDecoder(p, 480);
        using var camera = VideoDecoder.Webcam(p, 360)!;
        using var full = new VideoDecoder(p, 480);
        using var fullCamera = VideoDecoder.Webcam(p, 360)!;
        foreach (var t in new[] { .12, .50, .513, .5299, .556, .598, .671, .674, .85 })
        {
            var time = VideoDecoder.PreviewTime(p, t);
            if (p.Locate(t).Index != p.Locate(time).Index || time > t || t - time >= 1d / 60)
                throw new Exception($"Fast preview crossed a cut at {t}");
            using var frame = screen.Frame(time, default, true);
            using var inset = camera.Frame(time, default, true);
            using var expected = full.Frame(time, default);
            using var expectedInset = fullCamera.Frame(time, default);
            if (!frame.GetPixelSpan().SequenceEqual(expected.GetPixelSpan()) ||
                !inset.GetPixelSpan().SequenceEqual(expectedInset.GetPixelSpan()))
                throw new Exception($"Wrong fast preview at {t}");
            if (t == .12) await Task.Delay(130);
        }
        Console.WriteLine("PASS 1x to 20x to 1x cuts at fractional boundaries, screen and webcam");
    }

    static async Task CheckInterruptedPlayback(Project cut)
    {
        // Prime A once, start B in the background, then pause or close immediately.
        using (var player = new PreviewPlayer(cut, 480))
        {
            using var initial = await player.FrameAsync(.75);
            for (int i = 0; i < 4; i++)
            {
                using var live = await player.FrameAsync(.75, playing: true);
                await Task.Delay(5);
                using var paused = await player.FrameAsync(.75);
                if (!initial.GetPixelSpan().SequenceEqual(paused.GetPixelSpan()))
                    throw new Exception("Paused frame changed during prefetch");
            }
            using var final = await player.FrameAsync(.75, playing: true);
        }
        // Codec process teardown is asynchronous. An exclusive open also checks
        // that a cancelled reader was not left blocked on its output pipe.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var released = File.Open(cut.Source, FileMode.Open, FileAccess.Read, FileShare.None);
                break;
            }
            catch (IOException) when (attempt < 80) { await Task.Delay(25); }
        }
        Console.WriteLine("PASS pause/resume and close during prefetch release the source");
    }
}
