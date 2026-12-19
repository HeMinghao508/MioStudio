using System.Runtime.InteropServices;
using MioStudio.Core;
using static MioStudio.Media.MediaProcess;

namespace MioStudio.Media;

// The narration is a single pre-fader source. Never mix in music, UI sounds,
// or the system channel when an independent microphone track is present.
internal static class SpeechAudio
{
    internal const int Rate = 16_000;

    internal static bool Available(Project p) => p.Microphone != null || p.HasAudio;

    // Each block is borrowed until consume returns. The caller must not commit
    // any edits until every decoder has reported a successful exit.
    internal static void Read(Project p, Action<ReadOnlyMemory<float>> consume, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Available(p) || p.Clips.Length == 0) throw new InvalidOperationException("No narration source.");
        var path = p.Microphone is { } mic ? mic.Path : p.Source;
        if (!File.Exists(path)) throw new FileNotFoundException("Narration source not found.", path);
        var buffer = new float[8192];
        foreach (var (start, end, clip) in AudioMix.SourceSegments(p))
        {
            token.ThrowIfCancellationRequested();
            long frames = Frame(end) - Frame(start);
            if (frames <= 0) continue;
            var filters = AudioMix.TimingFilters(clip.Speed);
            using var decoder = new MediaProcess([
                "-xerror", "-ss", Number(clip.In), "-t", Number(clip.Out - clip.In),
                "-threads", "1", "-protocol_whitelist", "file", "-i", Path.GetFullPath(path),
                "-vn", "-map", "0:a:0", "-filter_threads", "1", "-af", string.Join(',', filters),
                "-t", Number((double)frames / Rate), "-ac", "1", "-ar", Number(Rate), "-f", "f32le", "pipe:1"
            ], token);
            long remaining = frames;
            var bytes = MemoryMarshal.AsBytes(buffer.AsSpan());
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int n;
                try { n = decoder.Output.ReadAtLeast(bytes, bytes.Length, false); }
                catch (IOException) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
                token.ThrowIfCancellationRequested();
                if (n == 0) break;
                if (n % sizeof(float) != 0) throw new InvalidDataException("Incomplete narration sample.");
                int count = (int)Math.Min(n / sizeof(float), remaining);
                foreach (ref var sample in buffer.AsSpan(0, count))
                {
                    if (!float.IsFinite(sample)) throw new InvalidDataException("Invalid narration sample.");
                    sample = Math.Clamp(sample, -1, 1);
                }
                if (count > 0) consume(buffer.AsMemory(0, count));
                remaining -= count;
            }
            decoder.Finish(token);

            // The capture devices can stop a few frames apart. atempo can also
            // return a short final window. Match playback's padding for small
            // differences, but never interpret a truncated track as a long pause.
            double tolerance = clip.Speed == 1 ? .002 : .125;
            if (clip.Out >= p.SourceDuration - .35) tolerance += .35 / clip.Speed;
            if (remaining > Frame(tolerance) || (remaining == frames && frames > Frame(.125)))
                throw new InvalidDataException("Narration ended before the edited video.");
            if (remaining == 0) continue;
            Array.Clear(buffer);
            while (remaining > 0)
            {
                token.ThrowIfCancellationRequested();
                int count = (int)Math.Min(remaining, buffer.Length);
                consume(buffer.AsMemory(0, count));
                remaining -= count;
            }
        }
        token.ThrowIfCancellationRequested();
    }

    private static long Frame(double time) => checked((long)Math.Round(time * Rate));
}
