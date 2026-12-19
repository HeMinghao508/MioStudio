using MioStudio.Core;
using MioStudio.Media;
using MioStudio.Transcription;

internal static class SpeechAudioTests
{
    private const int Rate = SpeechAudio.Rate;

    private sealed class Log(CancellationTokenSource? cancel = null) : IProgress<double>
    {
        public List<double> Values { get; } = [];
        public void Report(double value)
        {
            Values.Add(value);
            if (value is > .1 and < 1) cancel?.Cancel();
        }
        public bool Complete => Values is [.., 1] && Values.All(x => x is >= 0 and <= 1) &&
            Values.Zip(Values.Skip(1)).All(x => x.Second > x.First);
    }

    internal static async Task CheckProgress(Project project, string wav)
    {
        var mix = new Log();
        await Exporter.MixWaveAsync(project with { Clips = [new(0, 1.000019)] }, wav, default, mix.Report);
        if (!mix.Complete || mix.Values.Count < 3) throw new Exception("Invalid speech mix progress.");
        var original = File.ReadAllBytes(wav);
        using var cancel = new CancellationTokenSource();
        var log = new Log();
        var timeline = new SpeechProgress(1000, log, cancel.Token);
        timeline.Begin(50, 400);
        timeline.DecoderPercent(25);
        timeline.Decoded(200);
        timeline.DecoderPercent(10);
        timeline.DecoderPercent(100);
        timeline.Decoded(410);
        if (log.Values is not [.05, .15, .25]) throw new Exception("Early span completion or backward progress.");
        timeline.Advance(450);
        timeline.Begin(700, 300);
        timeline.Decoded(90);
        timeline.DecoderPercent(50);
        timeline.Advance(1000);
        try
        {
            await Exporter.MixWaveAsync(project, wav, cancel.Token, _ => cancel.Cancel());
            throw new Exception("Cancelled speech mix completed.");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        timeline.DecoderPercent(95);
        if (log.Values is not [.05, .15, .25, .45, .7, .79, .85] || !File.ReadAllBytes(wav).AsSpan().SequenceEqual(original))
            throw new Exception("Incorrect sample offsets, progress after cancellation or WAV replacement.");
        Console.WriteLine("PASS speech mix and recognition progress, spans, late percentages and cancellation");
    }

    // Optional local model and spoken video fixture. Repeat it across a silent gap
    // to exercise multiple decoder calls without changing the source or the model.
    internal static async Task CheckWhisper(Project source, string wav, string model)
    {
        double duration = source.Duration;
        var repeat = source with
        {
            HasAudio = false, Clips = [new(0, duration), new(0, 3), new(0, duration)],
            Audio = [new(source.Source, 0, 0, duration), new(source.Source, duration + 3, 0, duration)]
        };
        var log = new Log();
        await Exporter.MixWaveAsync(repeat, wav, default);
        var cues = await Speech.TranscribeAsync(wav, model, "zh", log, default);
        if (!log.Complete || log.Values[0] != 0 || !log.Values.Any(x => x is > 0 and < .5) ||
            !log.Values.Any(x => x is > .5 and < 1) || !cues.Any(c => c.End < duration + 1) ||
            !cues.Any(c => c.Start > duration + 2)) throw new Exception("Missing recognition progress across a silent gap.");
        Console.WriteLine($"PASS Whisper {cues.Length} cues and {log.Values.Count} updates: {string.Join(", ", log.Values.Select(v => v.ToString("P2")))}");
        using var cancel = new CancellationTokenSource();
        var interrupted = new Log(cancel);
        try
        {
            await Speech.TranscribeAsync(wav, model, "zh", interrupted, cancel.Token);
            throw new Exception("Recognition ignored cancellation.");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        if (interrupted.Values.Count(v => v > .1) != 1 || interrupted.Values[^1] >= 1)
            throw new Exception("Progress advanced after cancelling Whisper.");
        var silence = new Log();
        using (var writer = new NAudio.Wave.WaveFileWriter(wav, new NAudio.Wave.WaveFormat(Rate, 16, 1)))
            writer.Write(new byte[Rate * 2], 0, Rate * 2);
        var empty = await Speech.TranscribeAsync(wav, model, "auto", silence, default);
        if (empty.Length != 0 || silence.Values is not [0, 1]) throw new Exception("Incorrect silent input progress.");
        Console.WriteLine("PASS Whisper cancellation preserves partial progress and silent input reaches completion once");
    }

    internal static void Run(Project video, MicrophoneTrack mic)
    {
        var mix = video with
        {
            Microphone = mic with { Muted = true, Volume = 0, Voice = new(true) },
            SystemAudio = true, Audio = [new(video.Source, 0, 0, 4)],
            Pointer = new([], [new(2.5, .5f, .5f)], []), Sounds = new(true, true)
        };
        var raw = Read(mix);
        if (!SpeechAudio.Available(mix with { HasAudio = false }) ||
            SpeechAudio.Available(mix with { Microphone = null, HasAudio = false }) ||
            Tone(raw, .2, 960) < .1 || Tone(raw, 3.1, 1640) < .1 ||
            raw.AsSpan(2 * Rate + 100, Rate - 200).ContainsAnyExcept(0f))
            throw new Exception("VAD must isolate the pre-fader microphone and preserve its silence.");
        var embedded = Read(mix with { Microphone = null, SourceMuted = true, Volume = 0, Audio = [] });
        if (Tone(embedded, 1, 440) < .08) throw new Exception("VAD lost the embedded source.");
        var split = Read(mix with { Clips = [new(0, .71832), new(.71832, 3), new(3, 4)] });
        if (!raw.AsSpan().SequenceEqual(split)) throw new Exception("Split interrupted narration.");
        // Three separate 1600.48-sample segments must total 4801 samples.
        Read(mix with { Clips = [new(.12, .22003), new(.32, .42003), new(.52, .62003)] });
        var edit = Read(mix with { Clips = [new(3, 4, 2), new(2.1, 2.66), new(.403, .93214, .5), new(3, 4)] });
        if (Tone(edit, .2, 1640) < .07 || Tone(edit, 1.5, 960) < .07 ||
            Tone(edit, 2.22, 1640) < .1 || edit.AsSpan(Rate / 2, Rate / 2).ContainsAnyExcept(0f))
            throw new Exception("Pitch, order or silence changed after trimming and retiming.");
        var lateStop = Read(mix with { SourceDuration = 4.2, Clips = [new(0, 4.2)] });
        if (!raw.AsSpan().SequenceEqual(lateStop.AsSpan(0, raw.Length)) ||
            lateStop.AsSpan(raw.Length).ContainsAnyExcept(0f)) throw new Exception("Unexpected trailing audio.");
        Console.WriteLine("PASS VAD mono stream, pre-fader mic isolation, embedded audio, exact splits, retiming and short tails");

        Reject<FileNotFoundException>(mix with { Microphone = new(mic.Path + ".missing") });
        string broken = mic.Path + ".invalid";
        File.WriteAllText(broken, "Invalid synthetic microphone data");
        Reject<InvalidDataException>(mix with { Microphone = new(broken) });
        Reject<InvalidDataException>(mix with { SourceDuration = 7, Clips = [new(0, 7)] });
        using var cancel = new CancellationTokenSource();
        int blocks = 0;
        try
        {
            SpeechAudio.Read(mix, _ => { blocks++; cancel.Cancel(); }, cancel.Token);
            throw new Exception("VAD cancellation ignored.");
        }
        catch (OperationCanceledException) when (blocks == 1 && cancel.IsCancellationRequested) { }
        Console.WriteLine("PASS VAD missing, invalid and truncated sources abort, cancellation interrupts the first block");
    }

    private static void Reject<T>(Project p) where T : Exception
    {
        try { SpeechAudio.Read(p, _ => { }, default); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}.");
    }

    private static float[] Read(Project p)
    {
        var pcm = new float[(int)Math.Round(p.Duration * Rate)];
        int total = 0;
        SpeechAudio.Read(p, block =>
        {
            if (block.Length is 0 or > Rate) throw new Exception("Invalid or excessive VAD block.");
            block.Span.CopyTo(pcm.AsSpan(total));
            total += block.Length;
        }, default);
        if (total != pcm.Length || pcm.Any(f => !float.IsFinite(f) || Math.Abs(f) > 1))
            throw new Exception("Invalid VAD samples or duration.");
        return pcm;
    }

    private static double Tone(float[] data, double start, int frequency)
    {
        double x = 0, y = 0;
        int offset = (int)Math.Round(start * Rate);
        const int count = Rate / 10;
        for (int i = 0; i < count; i++)
        {
            var (sin, cos) = Math.SinCos(2 * Math.PI * frequency * i / Rate);
            x += data[offset + i] * cos;
            y += data[offset + i] * sin;
        }
        return Math.Sqrt(x * x + y * y) * 2 / count;
    }
}
