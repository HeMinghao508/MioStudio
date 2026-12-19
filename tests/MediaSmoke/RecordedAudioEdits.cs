using MioStudio.Core;
using MioStudio.Media;
using static AudioPlayback;

// Mark every half second with a different picture and two distinct tones.
// The expected sequence below is independent of Project.Locate and the mixer.
internal static class RecordedAudioEdits
{
    private const int HalfSecond = AudioMix.Rate; // stereo interleaved
    private static readonly Item First = new(Lane.Video, 0), Second = new(Lane.Video, 1);

    internal static async Task Run(string directory)
    {
        await DelayedAudio(directory);
        var path = Path.Combine(directory, "timecodes.mp4");
        var mic = Path.Combine(directory, "timecodes.mic.flac");
        using (var render = new MediaProcess([
            "-f", "lavfi", "-i", "nullsrc=s=160x90:r=30:d=68,geq=lum='32+16*mod(floor(N/15),12)':cb=128:cr=128",
            "-f", "lavfi", "-i", "aevalsrc='0.12*sin(2*PI*(400+60*floor(2*t))*t)':s=48000:d=68",
            "-c:v", "libx264", "-g", "30", "-bf", "0", "-qp", "0", "-pix_fmt", "yuv420p",
            "-c:a", "aac", "-movflags", "+frag_keyframe+delay_moov", path
        ], default)) render.Finish(default);
        using (var render = new MediaProcess([
            "-f", "lavfi", "-i", "aevalsrc='0.12*sin(2*PI*(1700+80*floor(2*t))*t)':s=48000:d=68",
            "-ar", "48000", "-ac", "1", "-c:a", "flac", "-compression_level", "3", mic
        ], default)) render.Finish(default);
        var source = new Project
        {
            Source = path, Width = 160, Height = 90, SourceDuration = 68, Fps = 30,
            Clips = [new(0, 6)], HasAudio = true, SystemAudio = true, Microphone = new(mic),
            PointerPath = Path.ChangeExtension(path, ".miopointer"),
            Scene = new() { Padding = 0, Radius = 0, Shadow = 0 }
        };
        var reference = DecodeAudio(mic);
        var system = DecodeAudio(path);
        var full = source with { Clips = [new(0, source.SourceDuration)] };
        var skip = Editing.RemoveRange(Editing.Drag(full, [First], Grip.Left, 1d / 30), 59d / 30, 62 + 14d / 30);
        var late = MixSamples(skip with { SourceMuted = true }, 59d / 30);
        if (!late.AsSpan().SequenceEqual(reference.AsSpan(125 * HalfSecond)))
            throw new Exception("One-minute jump did not seek to exact mic sample");
        var lateMix = MixSamples(skip);
        if (VoiceTests.Tone(lateMix, 2.1, 400 + 60 * 125) < .04 || VoiceTests.Tone(lateMix, 2.1, 1700 + 80 * 125) < .04)
            throw new Exception("System or microphone source lost sync after minute jump");
        Console.WriteLine("PASS jump past 60s keeps sound aligned down to the FLAC sample after a left-edge trim");
        // Trimming one frame from a 200 ms clip can leave its duration a
        // fraction of a floating point unit longer than the five output frames.
        var fractional = Editing.Drag(Editing.RemoveRange(source, .2, 2.5), [First], Grip.Left, 1d / 30);
        var exact = MixSamples(fractional with { SourceMuted = true }, 5d / 30);
        if (!exact.AsSpan().SequenceEqual(reference.AsSpan(5 * HalfSecond, 7 * HalfSecond)))
            throw new Exception("Fractional trim seek returned stale mic audio");
        using (var direct = new VideoDecoder(fractional, 160))
        using (var join = direct.Frame(5d / 30, default))
            if (join.GetPixel(80, 45).Red < 100)
                throw new Exception("Video remained on the earlier clip at a frame-aligned mic transition");
        var split = Editing.Split(Editing.Split(source, First, 1), Second, 2.5);
        var ripple = Editing.Delete(split, [Second]);
        var cut = Editing.RemoveRange(source, 1, 2.5);
        var trim = Editing.Drag(Editing.Drag(ripple, [First], Grip.Left, .5), [Second], Grip.Right, -.5);
        int[] afterCut = [0, 1, 5, 6, 7, 8, 9, 10, 11];
        Verify("range cut", cut, afterCut);
        Verify("ripple delete", ripple, afterCut);
        Verify("edge trims", trim, [1, 5, 6, 7, 8, 9, 10]);
        var edit = Editing.Drag(trim, [Second], Grip.Left, .5);
        int[] expected = [1, 6, 7, 8, 9, 10];
        Verify("inner edge trim", edit, expected);
        await CheckMix(edit, .37, 8192 * 8, false);
        var pathOut = Path.Combine(directory, "edited-timecodes.mp4");
        await Exporter.ExportAsync(edit, pathOut, 160, 90, 30, 1, new ProgressLog(), default, false);
        var exported = source with
        {
            Source = pathOut, SourceDuration = edit.Duration, Clips = [new(0, edit.Duration)],
            Microphone = null, PointerPath = null, SystemAudio = false
        };
        CheckMarkers("export", exported, DecodeAudio(pathOut), expected);
        Console.WriteLine("PASS decoded AAC, FLAC and screen timecodes after range cuts, ripple delete, edge trims and MP4 export");

        void Verify(string label, Project project, int[] codes)
        {
            var microphone = MixSamples(project with { SourceMuted = true });
            var speaker = MixSamples(project with { Microphone = null });
            for (int i = 0; i < codes.Length; i++)
            {
                if (!microphone.AsSpan(i * HalfSecond, HalfSecond).SequenceEqual(reference.AsSpan(codes[i] * HalfSecond, HalfSecond)))
                    throw new Exception($"{label} mic at {i * .5}s did not match source {codes[i] * .5}s");
                // The AAC transform overlaps one 1024-sample frame across
                // a random-access point. Compare the remaining PCM directly.
                double error = 0;
                for (int j = 2048; j < HalfSecond; j += 2)
                    error += Math.Abs(speaker[i * HalfSecond + j] - system[codes[i] * HalfSecond + j]);
                if (error / (HalfSecond / 2 - 1024) > .001)
                    throw new Exception($"{label} system audio at {i * .5}s did not match source {codes[i] * .5}s");
            }
            if (microphone.Length != codes.Length * HalfSecond)
                throw new Exception($"{label} unexpected microphone duration");
            CheckMarkers(label, project, MixSamples(project), codes);
        }
    }

    private static async Task DelayedAudio(string directory)
    {
        string path = Path.Combine(directory, "delayed.mp4");
        using (var render = new MediaProcess([
            "-f", "lavfi", "-i", "color=s=160x90:r=30:d=3",
            "-itsoffset", "1", "-f", "lavfi", "-i", "sine=sample_rate=48000:duration=2",
            "-c:v", "libx264", "-c:a", "aac", path
        ], default)) render.Finish(default);
        var source = new Project
        {
            Source = path, Width = 160, Height = 90, SourceDuration = 3, Fps = 30,
            Clips = [new(0, 3)], HasAudio = true
        };
        var wave = await MediaProbe.WaveformAsync(path, 30);
        var pcm = MixSamples(source);
        var cut = MixSamples(source with { Clips = [new(.5, 2)] });
        if (wave[..8].Max() > .001 || wave[12] < .05 || pcm[..HalfSecond].Max() > .001 ||
            pcm[(HalfSecond * 5)..].Max() < .05 || cut[..(HalfSecond / 2)].Max() > .001 ||
            cut[(HalfSecond * 2)..].Max() < .05)
            throw new Exception("Embedded audio start offset lost on decode, trim or waveform.");
        Console.WriteLine("PASS delayed embedded audio and trimmed waveform preserve leading silence");
    }

    private static void CheckMarkers(string label, Project project, float[] samples, int[] codes)
    {
        using var decoder = new VideoDecoder(project, 160);
        for (int i = 0; i < codes.Length; i++)
        {
            double time = i * .5;
            int code = codes[i];
            using var frame = decoder.Frame(time, default, true);
            int value = frame.GetPixel(80, 45).Red;
            double speaker = VoiceTests.Tone(samples, time + .1, 400 + 60 * code);
            double mic = VoiceTests.Tone(samples, time + .1, 1700 + 80 * code);
            if (Math.Abs(value - (16 + 16 * code) * 255d / 219) > 5 || speaker < .04 || mic < .04)
                throw new Exception($"{label} at {time}s expected {code} got RGB {value}, speaker {speaker:F5}, mic {mic:F5}");
        }
    }
}
