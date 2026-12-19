using System.Diagnostics;
using MioStudio.Core;
using MioStudio.Media;

// Synthetic source, no system playback device or microphone.
internal static class AudioPlayback
{
    public static async Task Run(Project source, MicrophoneTrack mic, bool realtime = false)
    {
        Clock();
        var edit = source with
        {
            Clips = [new(.04, .71), new(1.8, 3.045, 1.5)],
            Volume = .6,
            Audio = [new(source.Source, .18, .42, 1.18, .8), new(source.Source, .31, 2, 2.63, .4)],
            Sounds = new(true, false),
            Pointer = new([], [new(.52, .4f, .7f)], [])
        };
        await ReuseVideo(edit);
        await CloseWhileSeeking(edit);
        if (realtime) await CompareEdits(edit);
        await CheckMix(edit, 0, AudioReadAhead.BlockBytes, realtime);
        await CheckMix(edit, .513, 389 * 8, false);
        VoiceTests.Run(source, mic);
        var enhanced = edit with { SystemAudio = true, Microphone = mic with { Voice = new(true, .85f) } };
        if (realtime) await CheckMix(enhanced, 0, AudioReadAhead.BlockBytes, true);
        await CheckMix(enhanced, 0, 8192 * 8, false);
        await CheckMix(enhanced, .513, 389 * 8, false);
        await CheckMix(enhanced with { HasAudio = false, SystemAudio = false, Audio = [], Sounds = new() },
            0, AudioReadAhead.BlockBytes, false);
        // Eighteen decoder segments in a single read, only two concurrent.
        var dense = enhanced with
        {
            Clips = Enumerable.Repeat(new VideoClip(.1, .18), 9).ToArray(),
            Audio = [], Sounds = new()
        };
        await CheckMix(dense, 0, 8 * AudioMix.Rate, false);
        using var stop = new CancellationTokenSource();
        await using (var queue = new AudioReadAhead(edit, .233, stop.Token))
        {
            await queue.Ready.WaitAsync(TimeSpan.FromSeconds(5));
            await stop.CancelAsync();
            try { queue.Read(new byte[8], 0, 8); throw new Exception("Cancelled queue returned stale PCM"); }
            catch (OperationCanceledException) { }
        }
        await using (var shortClip = new AudioReadAhead(edit, edit.Duration - .012, default))
        {
            await shortClip.Ready.WaitAsync(TimeSpan.FromSeconds(5));
            var buffer = new byte[AudioReadAhead.BlockBytes];
            if (shortClip.Read(buffer, 0, buffer.Length) != 576 * 8 || shortClip.Read(buffer, 0, buffer.Length) != 0)
                throw new Exception("Short final block");
        }
        Console.WriteLine("PASS cancel during read-ahead and 12 ms final clip");
    }

    // Compare the same sequence of paused volume edits with and without
    // invalidating the source decoder. Excludes WPF and any display copying.
    private static async Task CompareEdits(Project edit)
    {
        using var player = new PreviewPlayer(edit, 480);
        using var warm = await player.FrameAsync(.35);
        var changes = Enumerable.Range(1, 10).Select(i => edit with { Volume = i / 20d }).ToArray();
        var timer = Stopwatch.StartNew();
        foreach (var change in changes)
        {
            using var cold = new PreviewPlayer(change, 480);
            using var frame = await cold.FrameAsync(.35);
        }
        double coldMs = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        foreach (var change in changes)
        {
            if (!player.CanDecode(change) || !PreviewPlayer.OnlyAudioChanged(edit, change))
                throw new Exception("Source volume change required new frame");
            edit = change;
        }
        Console.WriteLine($"10 paused volume changes, decoder restarts {coldMs:F2} ms vs cached {timer.Elapsed.TotalMilliseconds:F3} ms");
    }

    private static async Task CloseWhileSeeking(Project edit)
    {
        for (int pass = 0; pass < 4; pass++)
        {
            var player = new PreviewPlayer(edit, 480);
            var pending = Enumerable.Range(0, 16).Select(i => player.FrameAsync(.4 + i * .01, playing: true)).ToArray();
            await Task.Delay(8);
            player.Dispose();
            player.Dispose();
            foreach (var queued in pending)
            {
                try { (await queued.WaitAsync(TimeSpan.FromSeconds(4))).Dispose(); }
                catch (OperationCanceledException) { }
            }
        }
        Console.WriteLine("PASS repeated preview shutdown with active and queued seeks");
    }

    private static async Task ReuseVideo(Project edit)
    {
        using var player = new PreviewPlayer(edit, 480);
        using var first = await player.FrameAsync(.35);
        var previous = edit;
        for (int i = 0; i < 100; i++)
        {
            var changed = edit with { Audio = [edit.Audio[0] with { Volume = i / 99d, Start = i / 200d }] };
            if (!player.CanDecode(changed) || !PreviewPlayer.OnlyAudioChanged(previous, changed))
                throw new Exception("Audio-only edit invalidated the video");
            previous = changed;
        }
        using var last = await player.FrameAsync(.35);
        if (first.GetPixels() != last.GetPixels() || player.CanDecode(edit with { Clips = [new(.1, 2)] }) ||
            PreviewPlayer.OnlyAudioChanged(edit, previous with { Captions = [new(.5, 1, "字幕")] }))
            throw new Exception("Unrelated preview changes incorrectly skipped");
        Console.WriteLine("PASS 100 paused gain and audio placement changes reuse video, caption edits still redraw");
    }

    internal static float[] DecodeAudio(string path)
    {
        using var decode = new MediaProcess(["-i",path,"-vn","-ar","48000","-ac","2","-f","f32le","-"],default);
        using var raw = new MemoryStream();
        decode.Output.CopyTo(raw);
        decode.Finish(default);
        return System.Runtime.InteropServices.MemoryMarshal.Cast<byte,float>(raw.GetBuffer().AsSpan(0, (int)raw.Length)).ToArray();
    }

    internal static float[] MixSamples(Project p, double start = 0, int frames = 8192)
    {
        using var mix = new AudioMix(p, start, default);
        var bytes = new byte[frames * 8];
        using var output = new MemoryStream();
        int count;
        while ((count = mix.Read(bytes, 0, bytes.Length)) != 0) output.Write(bytes, 0, count);
        return System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(output.ToArray()).ToArray();
    }

    internal static async Task CheckMix(Project edit, double start, int blockSize, bool realtime)
    {
        var a = new byte[blockSize + 16];
        var b = new byte[blockSize + 16];
        using var offline = new AudioMix(edit, start, default);
        await using var queue = new AudioReadAhead(edit, start, default);
        await queue.Ready.WaitAsync(TimeSpan.FromSeconds(5));
        double maxCallback = 0;
        int samples = 0;
        while (true)
        {
            long t = Stopwatch.GetTimestamp();
            int n = queue.Read(a, 8, blockSize);
            maxCallback = Math.Max(maxCallback, Stopwatch.GetElapsedTime(t).TotalMilliseconds);
            if (n != offline.Read(b, 8, blockSize) || !a.AsSpan(8, n).SequenceEqual(b.AsSpan(8, n)))
                throw new Exception("Audio preview differs from export");
            if (n == 0) break;
            samples += n / 8;
            if (realtime) await Task.Delay(AudioReadAhead.BlockMs);
        }
        if (samples != AudioMix.Frame(edit.Duration) - AudioMix.Frame(start)) throw new Exception("Audio preview length");
        Console.WriteLine($"PASS {samples} stereo frames match export from {start}s across trims, effects and overlapping tracks");
        if (realtime) Console.WriteLine($"Simulated {AudioReadAhead.BlockMs} ms device callback, max {maxCallback:F3} ms");
    }

    private static void Clock()
    {
        static long Stamp(double t) => (long)Math.Round(t * Stopwatch.Frequency);
        var cold = new PlaybackClock(2, 10, 0);
        if (cold.Time(Stamp(.89)) != 2) throw new Exception("Picture ran ahead of audio preroll");
        cold.Observe(0, Stamp(.9));
        if (cold.Time(Stamp(.94)) is not (> 2.039 and < 2.041)) throw new Exception("Delayed audio start");
        if (new PlaybackClock(2, 10, 0).Time(Stamp(3)) != null) throw new Exception("Startup wait unbounded");
        var clock = new PlaybackClock(2, 15_000, 0);
        if (clock.Time(Stamp(.09)) != 2) throw new Exception("Decoder startup advanced clock");
        double worstError = 0;
        // Run past the 32-bit byte wrap. Include ±8 ms callback jitter, a
        // slightly fast output clock and occasional repeated position reports.
        for (int i = 0; i <= 300_000; i++)
        {
            double wall = .1 + i * .04;
            var at = Stamp(wall + (i == 0 ? 0 : i % 2 == 0 ? .008 : -.008));
            var bytes = (long)Math.Round((i % 23 == 13 ? i - 1 : i) * 1920 * 1.0001) * 8;
            double before = clock.Time(at)!.Value;
            clock.Observe(unchecked((uint)bytes), at);
            double after = clock.Time(at)!.Value;
            if (Math.Abs(after - before) > 1e-8) throw new Exception("Visible playback clock jump");
            double step = clock.Time(at + Stamp(.016))!.Value - after;
            if (step is < .015 or > .017) throw new Exception("Uneven playback clock");
            worstError = Math.Max(worstError, Math.Abs(clock.Time(Stamp(wall + .01))!.Value - (2 + (i * .04 + .01) * 1.0001)));
        }
        if (worstError > .01 || clock.Time(Stamp(12_000.6)) != null) throw new Exception("Playback clock drift or stale callback");
        Console.WriteLine($"PASS jitter, duplicate positions and 32-bit device counter wrap, max drift {1000 * worstError:F2} ms");
    }
}
