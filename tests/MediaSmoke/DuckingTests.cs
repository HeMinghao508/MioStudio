using MioStudio.Core;
using MioStudio.Media;
using static AudioPlayback;
using static VoiceTests;

internal static class DuckingTests
{
    internal static async Task Run(Project video, MicrophoneTrack mic, string folder)
    {
        static void Require(bool condition, string name)
        {
            if (!condition) throw new InvalidDataException(name);
            Console.WriteLine("PASS " + name);
        }
        var music = Path.Combine(folder, "music.flac");
        using (var generate = new MediaProcess(["-f", "lavfi", "-i", "sine=frequency=620:duration=6:sample_rate=48000",
            "-c:a", "flac", music], default)) generate.Finish(default);

        var raw = video with { Microphone = mic, SystemAudio = true, Audio = [new(music, 0, 0, 4, .7)] };
        var preset = new MusicDucking(true, true, [new(.7, 1.2), new(1.42, 1.82), new(3, 3.5)]);
        var edit = raw with { Ducking = preset };
        var envelope = MusicEnvelope.Create(edit)!;
        float Gain(double t) => envelope.GainAt(AudioMix.Frame(t));
        float low = MathF.Pow(10, -12f / 20);
        Require(Gain(.57) == 1 && Gain(.62) > Gain(.65) && Gain(.65) > low && Gain(.7) == low &&
            Gain(1.34) == low && Gain(1.96) == low && Gain(2.08) < Gain(2.19) && Gain(2.33) == 1,
            "Music pre-roll, breath protection, hold and smooth recovery");
        var dry = MixSamples(raw);
        var wet = MixSamples(edit);
        double Level(float[] data, double t) => 20 * Math.Log10(Tone(data, t, 620) / Tone(dry, t, 620));
        Require(Math.Abs(Level(wet, .3)) < .01 && Math.Abs(Level(wet, 1) + 12) < .02 &&
            Math.Abs(Level(wet, 1.25) + 12) < .02 && Math.Abs(Level(wet, 2.6)) < .01 &&
            Math.Abs(Tone(wet, 1, 440) - Tone(dry, 1, 440)) < .00001 &&
            Math.Abs(Tone(wet, 1, 960) - Tone(dry, 1, 960)) < .00001,
            $"Music during voice {Level(wet, 1):F3} dB, pause {Level(wet, 2.6):F3} dB, mic and system unchanged");
        Require(wet.SequenceEqual(MixSamples(edit, 0, 389)) && PreviewPlayer.OnlyAudioChanged(raw, edit) &&
            dry.SequenceEqual(MixSamples(edit with { Ducking = preset with { Enabled = false } })),
            "Disabling restores exact mix and changing block size cannot change ducking");
        var muted = edit with { Microphone = mic with { Muted = true } };
        Require(MixSamples(muted).SequenceEqual(MixSamples(muted with { Ducking = null })) &&
            MusicEnvelope.Create(edit with { Microphone = mic with { Volume = 0 } }) == null &&
            MusicEnvelope.Create(edit with { Microphone = null }) == null,
            "Muted or missing narration bypasses music automation");
        var fallback = edit with { Microphone = null, Ducking = preset with { Microphone = false, ReductionDb = 6 } };
        Require(Math.Abs(Level(MixSamples(fallback), 1) + 6) < .02 &&
            MusicEnvelope.Create(fallback with { SourceMuted = true }) == null, "Embedded narration and custom depth");

        // All positions are on the original source. Repeated clips should replay
        // the envelope, with attack and release defined in output seconds.
        var remapped = edit with { Clips = [new(2.4, 4, 2), new(0, .9, .5), new(2.4, 4, 2)] };
        var mapped = MusicEnvelope.Create(remapped)!;
        float At(double t) => mapped.GainAt(AudioMix.Frame(t));
        Require(At(0) == 1 && At(.32) == low && At(1.36) == 1 && At(2.21) == low && At(3) == low,
            "Ducking follows retimes, reorders and duplicate clips");
        var overlap = edit with { Audio = [.. edit.Audio, new(music, .123, 0, 3, .5)],
            Pointer = new([], [new(.95, .4f, .5f)], []), Sounds = new(true, false) };
        await CheckMix(overlap, .635, 389 * 8, false);
        await CheckMix(remapped, 0, 8192 * 8, false);
        var samples = Enumerable.Repeat(1f, AudioMix.Rate * 8).ToArray();
        envelope.Apply(samples, 0);
        foreach (double time in new[] { 2.1, .605, 3.41, .01, 1.34 })
        {
            var part = Enumerable.Repeat(1f, 7998).ToArray();
            envelope.Apply(part, AudioMix.Frame(time));
            Require(samples.AsSpan((int)AudioMix.Frame(time) * 2, part.Length).SequenceEqual(part),
                $"Sample-exact music gain after a seek to {time}s");
        }
        var path = Path.Combine(folder, "ducking.mp4");
        await Exporter.ExportAsync(edit, path, 320, 180, 30, 1, new Progress<double>(), default, hardware: false);
        var decoded = DecodeAudio(path);
        Require(Math.Abs(Level(decoded, 1) + 12) < .7 && Math.Abs(Level(decoded, 2.6)) < .7,
            $"Exported AAC music during voice {Level(decoded, 1):F2} dB, recovered {Level(decoded, 2.6):F2} dB");
    }
}
