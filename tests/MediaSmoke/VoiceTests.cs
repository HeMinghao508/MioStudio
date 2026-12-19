using System.Diagnostics;
using MioStudio.Core;
using MioStudio.Media;
using static AudioPlayback;

internal static class VoiceTests
{
    private const int Rate = AudioMix.Rate;

    // The screen fixture has a constant 440 Hz tone. A different tone on
    // either side of one second of silence makes time mapping measurable.
    public static MicrophoneTrack GenerateMicrophone(string path)
    {
        using var fixture = new MediaProcess([
            "-f", "lavfi", "-i", "sine=frequency=960:duration=2:sample_rate=48000",
            "-f", "lavfi", "-i", "anullsrc=r=48000:cl=mono:d=1",
            "-f", "lavfi", "-i", "sine=frequency=1640:duration=1:sample_rate=48000",
            "-filter_complex", "[0:a][1:a][2:a]concat=n=3:v=0:a=1", "-c:a", "flac", path
        ], default);
        fixture.Finish(default);
        return new(path);
    }

    // Amplitude of the target tone in a 100 ms window of interleaved PCM.
    public static double Tone(float[] data, double start, int frequency)
    {
        const int count = Rate / 10;
        int offset = (int)AudioMix.Frame(start);
        double x = 0, y = 0;
        for (int i = 0; i < count; i++)
        {
            var (sin, cos) = Math.SinCos(2 * Math.PI * frequency * i / Rate);
            var sample = data[(offset + i) * 2];
            x += sample * cos;
            y += sample * sin;
        }
        return Math.Sqrt(x * x + y * y) * 2 / count;
    }

    public static void Run(Project source, MicrophoneTrack microphone)
    {
        Dynamics();
        var mic = microphone with { Volume = .5 };
        var raw = source with { Clips = [new(0, 1.25)], HasAudio = false, Microphone = mic };
        var enhanced = mic with { Voice = new(true) };
        var voice = raw with { Microphone = enhanced };
        var dry = MixSamples(raw);
        var wet = MixSamples(voice);
        if (!PreviewPlayer.OnlyAudioChanged(raw, voice) || dry.SequenceEqual(wet) ||
            !dry.SequenceEqual(MixSamples(raw with { Microphone = mic with { Voice = new(true, 0) } })))
            throw new Exception("Voice enable or zero-strength bypass");
        if (!wet.SequenceEqual(MixSamples(voice with { Clips = [new(0, .55), new(.55, 1.25)] })))
            throw new Exception("Split reset voice processing");

        foreach (var (track, reference) in new[] { (mic, dry), (enhanced, wet) })
        {
            var loud = MixSamples(raw with { Microphone = track with { Volume = MicrophoneTrack.MaxVolume } });
            double factor = MicrophoneTrack.MaxVolume / track.Volume;
            if (loud.Length != reference.Length || loud.Where((x, i) =>
                Math.Abs(x - Math.Clamp(reference[i] * factor, -1, 1)) > 1e-5).Any())
                throw new Exception("Microphone gain limited or applied before enhancement");
        }
        Console.WriteLine("PASS full microphone gain with and without voice processing");

        // Import the very same file as music. Routing must depend on the
        // selected track, never a path match or the format of the sidecar.
        var music = new AudioClip(mic.Path, .1, .5, 1, .4);
        var backing = raw with
        {
            HasAudio = true, SystemAudio = true, Volume = .6, Microphone = null,
            Audio = [music], Sounds = new(true, false),
            Pointer = new([], [new(.36, .5f, .4f)], [])
        };
        var other = MixSamples(backing);
        var sum = MixSamples(backing with { Microphone = enhanced });
        var quiet = MixSamples(voice with { Microphone = enhanced with { Volume = mic.Volume / 2 } });
        for (int i = 0; i < wet.Length; i++)
            if (Math.Abs(sum[i] - Math.Clamp(wet[i] + other[i], -1, 1)) > 1e-6 || quiet[i] != wet[i] / 2)
                throw new Exception("System gain, music or click sound affected by voice processing");
        var seek = MixSamples(voice, .5);
        if (seek.Length != wet.Length - Rate ||
            seek.Where((x, i) => Math.Abs(x - wet[i + Rate]) > .002).Any())
            throw new Exception("Voice processing shifted samples after seek");
        Console.WriteLine("PASS mic-only enhancement, split continuity, warm seek, system/music/click isolation");
        var edited = source with
        {
            SystemAudio = true, Microphone = mic,
            Clips = [new(3, 4, 2), new(2, 3), new(.25, .75)]
        };
        var both = MixSamples(edited);
        var system = MixSamples(edited with { Microphone = mic with { Volume = 0 } });
        var narration = MixSamples(edited with { Volume = 0 });
        var muteSystem = edited with { SourceMuted = true };
        if (!PreviewPlayer.OnlyAudioChanged(edited, muteSystem) ||
            !system.SequenceEqual(MixSamples(edited with { Microphone = mic with { Muted = true } })) ||
            !narration.SequenceEqual(MixSamples(muteSystem)))
            throw new Exception("Track mute and zero gain produce different mixes");
        Console.WriteLine("PASS independent mute leaves both source faders intact");
        if (Tone(both, .15, 1640) < .03 || Tone(both, .15, 440) < .06 || Tone(both, .8, 1640) > .001 ||
            Tone(both, .8, 440) < .06 || Tone(both, 1.7, 960) < .03 || Tone(system, .15, 1640) > .001 ||
            Tone(narration, .15, 440) > .001 || Tone(narration, .8, 440) > .001)
            throw new Exception("Recorded tracks did not follow edit order or mute independently");
        if (!system.SequenceEqual(MixSamples(edited with { Microphone = null, SystemAudio = false })) ||
            !narration.SequenceEqual(MixSamples(edited with { HasAudio = false, SystemAudio = false })))
            throw new Exception("Old mixed-source or microphone-only project changed");
        using var silent = new AudioMix(edited with { Microphone = mic with { Volume = 0 }, Volume = 0 }, 0, default);
        if (silent.HasAudio) throw new Exception("Both muted sources created a new audio stream");
        Console.WriteLine("PASS dual recorded tracks follow trims, reordering and speed changes with independent mutes");
    }

    private static void Dynamics()
    {
        static double Gain(int frequency, float amplitude = .05f)
        {
            var data = new float[Rate * 2];
            for (int i = 0; i < Rate; i++)
            {
                data[i * 2] = amplitude * (float)Math.Sin(2 * Math.PI * frequency * i / Rate);
                data[i * 2 + 1] = data[i * 2] / 2;
            }
            new VoiceProcessor(1).Process(data);
            double energy = 0;
            for (int i = Rate; i < data.Length; i += 2)
            {
                if (!float.IsFinite(data[i]) || Math.Abs(data[i]) > 1 || data[i + 1] != data[i] / 2)
                    throw new Exception("Voice processor stereo image or headroom");
                energy += data[i] * data[i];
            }
            return Math.Sqrt(energy * 4 / Rate) / amplitude;
        }
        double low = Gain(30), mid = Gain(1000), presence = Gain(3200), ess = Gain(6700);
        Console.WriteLine($"Voice gain at 30/1000/3200/6700 Hz: {low:F2}/{mid:F2}/{presence:F2}/{ess:F2}");
        if (low > .4 || mid <= 1 || presence <= mid || ess >= mid || Gain(1000, .001f) > .4 ||
            Gain(1000, .9f) >= 1 || Gain(1000, 0.04f) <= 1)
            throw new Exception("Voice tone balance, leveler or noise reduction");

        var signal = new float[Rate * 2 * 10];
        var random = new Random(42);
        for (int i = 0; i < signal.Length; i++) signal[i] = random.NextSingle() - .5f;
        var chunked = (float[])signal.Clone();
        new VoiceProcessor(.7f).Process(signal);
        var processor = new VoiceProcessor(.7f);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        const int block = 2 * 389;
        for (int i = 0; i < chunked.Length; i += block)
            processor.Process(chunked.AsSpan(i, Math.Min(block, chunked.Length - i)));
        double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long delta = GC.GetAllocatedBytesForCurrentThread() - allocated;
        if (!signal.SequenceEqual(chunked)) throw new Exception("Voice output depends on block size");
        Console.WriteLine($"PASS 10 s stereo voice processing {elapsed:F1} ms, allocated {delta} B");

        Array.Clear(chunked);
        start = Stopwatch.GetTimestamp();
        processor.Process(chunked);
        elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (chunked.AsSpan(Rate * 2).ContainsAnyExcept(0f))
            throw new Exception("Residual signal in digital silence");
        float[] onset = [.22f, 0, -.14f, 0];
        var fresh = (float[])onset.Clone();
        processor.Process(onset);
        new VoiceProcessor(.7f).Process(fresh);
        if (!fresh.SequenceEqual(onset) || onset[0] == 0 || onset[1] != 0)
            throw new Exception("Voice filter did not resume cleanly after silence");
        Console.WriteLine($"PASS 10 s silence after sound {elapsed:F1} ms, isolated channel resumes on first sample");
    }
}
