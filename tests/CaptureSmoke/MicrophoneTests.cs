using System.Runtime.InteropServices;
using MioStudio.Capture;
using MioStudio.Media;
using ScreenRecorderLib;

internal static class MicrophoneTests
{
    internal static void CheckRouting()
    {
        var silent = RecorderService.ConfigureAudio(null);
        var system = RecorderService.ConfigureAudio("speaker");
        if (silent.IsAudioEnabled != false || silent.AudioSources.Count != 0 ||
            system.IsAudioEnabled != true || system.AudioSources is not [LoopbackAudioSource { DeviceName: "speaker" }])
            throw new Exception("Native screen recorder must not receive the microphone");
    }

    internal static void Run()
    {
        CheckRouting();
        CheckCleanupAsync().GetAwaiter().GetResult();
        string file = Path.GetFullPath(Path.Combine(".tools", $"synthetic-{Guid.NewGuid():N}.mic.flac"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        try
        {
            var timeline = new MicrophoneTimeline();
            const int start = 117, pause = 13977, resume = 31820, stop = resume + AudioMix.Rate - (pause - start);
            timeline.Transition(start, true);
            timeline.Transition(pause, false);
            timeline.Transition(resume, true);
            timeline.Transition(stop, false);
            var source = new short[stop + 350];
            for (int n = 0; n < source.Length; n++)
                source[n] = n < start || (n >= pause && n < resume) || n >= stop ? (short)31000 : (short)(n % 851 - 420);
            using (var ffmpeg = MicrophoneRecording.Encoder(file, timeout.Token))
            {
                for (int n = 0; n < source.Length; n += 480)
                    timeline.Write(ffmpeg.Input, n, source.AsSpan(n, Math.Min(480, source.Length - n)));
                ffmpeg.Finish(timeout.Token);
            }
            var info = MediaProbe.ReadAsync(file, timeout.Token).GetAwaiter().GetResult();
            if (info.Width != 0 || !info.HasAudio || Math.Abs(info.Duration - 1) > .00001)
                throw new Exception("Incorrect microphone format or duration");
            using var decode = new MediaProcess(["-i", file, "-f", "s16le", "pipe:1"], timeout.Token);
            using var wave = new MemoryStream();
            decode.Output.CopyTo(wave);
            decode.Finish(timeout.Token);
            var pcm = MemoryMarshal.Cast<byte, short>(wave.ToArray());
            if (!pcm.SequenceEqual(source[start..pause].Concat(source[resume..stop]).ToArray()))
                throw new Exception("Samples leaked across transport boundaries");
            Console.WriteLine("PASS independent sources, 48000 active samples and sample-exact pause clipping");
        }
        finally { File.Delete(file); }
        using var silence = new MemoryStream();
        var shortTake = new MicrophoneTimeline();
        shortTake.Transition(500, true);
        shortTake.Transition(732, false);
        shortTake.Write(silence, 732, []);
        if (silence.Length != 464 || silence.ToArray().Any(b => b != 0))
            throw new Exception("Silent track or pause before stop");
        Console.WriteLine("PASS short silent microphone take");
        using var drift = new MemoryStream();
        var longTake = new MicrophoneTimeline();
        longTake.Transition(0, true);
        longTake.Transition(480000, false);
        var packet = Enumerable.Repeat((short)500, 480).ToArray();
        for (int i = 0; i < 1000; i++)
            longTake.Write(drift, i * 480 + i / 4, packet);
        longTake.Write(drift, 480000, []);
        if (Math.Abs(drift.Length / 2 - 480000) > 48)
            throw new Exception("Microphone clock drift");
        Console.WriteLine("PASS device clock correction, no hardware used");
    }

    private static async Task CheckCleanupAsync()
    {
        string video = Path.GetFullPath(Path.Combine(".tools", $"synthetic-{Guid.NewGuid():N}.mp4"));
        string sidecar = Path.ChangeExtension(video, ".mic.flac");
        string stage = MicrophoneRecording.Staging(video, Guid.NewGuid());
        using var service = new RecorderService();
        try
        {
            File.WriteAllText(sidecar, "existing take");
            try
            {
                // No target or endpoint can be opened. Check the guard before startup.
                await service.StartAsync(null!, video, 30, "test", null);
                throw new Exception("Accepted an occupied microphone path");
            }
            catch (IOException) { }
            if (service.MicrophonePath != null || File.ReadAllText(sidecar) != "existing take")
                throw new Exception("Overwrote a previous take on startup failure");
            Task cleanup;
            using (File.Open(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                cleanup = RecorderService.DiscardMicrophoneAsync(stage);
                if (cleanup.IsCompleted) throw new Exception("Did not wait for a locked staging file");
            }
            await cleanup.WaitAsync(TimeSpan.FromSeconds(4));
            if (File.Exists(stage) || !File.Exists(sidecar)) throw new Exception("Failed staging cleanup");
            Console.WriteLine("PASS failed startup preserves existing files, delayed encoder release leaves no staging file");
        }
        finally { File.Delete(sidecar); File.Delete(stage); }
    }
}
