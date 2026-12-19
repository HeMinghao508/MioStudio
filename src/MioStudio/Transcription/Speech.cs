using MioStudio.Core;
using NAudio.Wave;
using Whisper.net;

namespace MioStudio.Transcription;

public static class Speech
{
    private const int Rate = 16_000;

    public static Task<Caption[]> TranscribeAsync(string wavePath, string modelPath, string language,
        IProgress<double> progress, CancellationToken token) => Task.Run(async () =>
    {
        using var wave = new WaveFileReader(wavePath);
        if (wave.WaveFormat.Channels != 1 || wave.WaveFormat.SampleRate != Rate)
            throw new InvalidDataException("Expected 16 kHz mono audio.");
        if (language is not ("auto" or "en" or "zh")) throw new ArgumentOutOfRangeException(nameof(language));
        long total = wave.SampleCount;
        progress.Report(0);
        token.ThrowIfCancellationRequested();
        if (total == 0)
        {
            progress.Report(1);
            return Array.Empty<Caption>();
        }

        using var factory = WhisperFactory.FromPath(modelPath);
        var builder = factory.CreateBuilder().WithThreads(Math.Clamp(Environment.ProcessorCount / 2, 1, 6))
            .WithTokenTimestamps().WithMaxSegmentLength(48).SplitOnWord();
        builder.WithBeamSearchSamplingStrategy(b => b.WithBeamSize(4));
        if (language == "auto") builder.WithLanguageDetection();
        else builder.WithLanguage(language);
        var captions = new List<Caption>();
        var position = new SpeechProgress(total, progress, token);
        await using var processor = builder.WithProgressHandler(position.DecoderPercent).Build();
        var source = wave.ToSampleProvider();
        // Bound memory even for long recordings. Split near a quiet stretch and
        // use sample indices for absolute time to avoid accumulating rounding drift.
        var buffer = new float[Math.Min(total, Rate * 240)];
        long offset = 0;
        while (offset < total)
        {
            token.ThrowIfCancellationRequested();
            int count = source.Read(buffer, 0, buffer.Length);
            if (count == 0) throw new EndOfStreamException("The speech audio ended before its declared sample count.");
            if (offset + count < total)
            {
                count = QuietBoundary(buffer, count);
                wave.Position = (offset + count) * wave.WaveFormat.BlockAlign;
            }
            foreach (var (from, length) in AudibleSpans(buffer, count))
            {
                token.ThrowIfCancellationRequested();
                position.Begin(offset + from, length);
                double origin = (offset + from) / (double)Rate;
                await foreach (var segment in processor.ProcessAsync(buffer.AsMemory(from, length), token))
                {
                    token.ThrowIfCancellationRequested();
                    double start = origin + segment.Start.TotalSeconds;
                    double end = origin + Math.Min(length / (double)Rate, segment.End.TotalSeconds);
                    // Whisper reports token times in 10 ms units relative to the
                    // whole input span, not to the individual sentence.
                    var words = segment.Tokens?.Select(t => (t.Text, t.Start < 0 || t.End < t.Start
                        ? double.NaN : origin + t.Start / 100d));
                    captions.AddRange(Subtitles.Segment(segment.Text, start, end, words));
                    // A short input can produce only 0 and 100 from the decoder.
                    // Use confirmed timestamps as they arrive in the same span.
                    double recognized = segment.End.TotalSeconds * Rate;
                    if (segment.Tokens != null)
                        foreach (var t in segment.Tokens)
                        {
                            if (t.Start < 0 || t.End < t.Start) continue;
                            double sample = t.End * (Rate / 100d);
                            if (sample < length && (recognized >= length || sample > recognized)) recognized = sample;
                        }
                    position.Decoded(recognized);
                }
                position.Advance(offset + from + length);
            }
            offset += count;
            position.Advance(offset);
        }
        var result = captions.ToArray();
        token.ThrowIfCancellationRequested();
        progress.Report(1);
        return result;
    }, token);

    // Avoid feeding long stretches of silence to the decoder: they cost CPU and
    // can produce fictitious subtitles. Keep 300 ms of context on each side.
    private static IEnumerable<(int Start, int Length)> AudibleSpans(float[] samples, int count)
    {
        const int step = Rate / 10;
        int start = -1, end = 0;
        for (int i = 0; i < count; i += step)
        {
            var block = samples.AsSpan(i, Math.Min(count - i, step));
            if (block.ContainsAnyExceptInRange(-.001f, .001f))
            {
                if (start < 0) start = Math.Max(0, i - 3 * step);
                end = Math.Min(count, i + 4 * step);
            }
            else if (start >= 0 && i - end >= 2 * Rate)
            {
                yield return (start, end - start);
                start = -1;
            }
        }
        if (start >= 0) yield return (start, end - start);
    }

    private static int QuietBoundary(float[] samples, int count)
    {
        const int width = Rate / 10;
        int best = count;
        double lowest = double.MaxValue;
        for (int i = count - width; i >= Math.Max(0, count - Rate * 5); i -= width)
        {
            double energy = 0;
            for (int j = i; j < i + width; j++) energy += samples[j] * samples[j];
            if (energy >= lowest) continue;
            lowest = energy;
            best = i + width / 2;
        }
        return best;
    }
}

// Native callbacks and the consumer of ProcessAsync may run on different
// threads. Publish only forward movement on the original 16 kHz timeline.
internal sealed class SpeechProgress(long total, IProgress<double> progress, CancellationToken token)
{
    private readonly Lock _gate = new();
    private long _start;
    private int _length;
    private double _last;

    internal void Begin(long start, int length)
    {
        _start = start;
        _length = length;
        Advance(start);
    }

    internal void DecoderPercent(int percent) => Decoded(_length * (percent / 100d));

    internal void Decoded(double samples)
    {
        // The decoder may signal 100 before the async segment queue drains.
        if (samples > 0 && samples < _length) Advance(_start + samples);
    }

    internal void Advance(double samples)
    {
        lock (_gate)
        {
            if (token.IsCancellationRequested || !(samples > _last && samples < total)) return;
            _last = samples;
            progress.Report(samples / total);
        }
    }
}
