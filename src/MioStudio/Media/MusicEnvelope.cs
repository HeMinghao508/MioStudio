using MioStudio.Core;

namespace MioStudio.Media;

// Immutable across reads. Compute ramps from absolute output frames so a seek
// into the middle of a word or fade gives the same gain as a full export.
internal sealed class MusicEnvelope
{
    const int Attack = AudioMix.Rate * 120 / 1000;
    const int Hold = AudioMix.Rate * 150 / 1000;
    const int Release = AudioMix.Rate * 350 / 1000;
    readonly (long Start, long End)[] spans;
    readonly float low;

    MusicEnvelope((long, long)[] spans, int db)
    {
        this.spans = spans;
        low = MathF.Pow(10, -db / 20f);
    }

    internal static MusicEnvelope? Create(Project p)
    {
        if (p.Ducking is not { } setting || !setting.Audible(p) || p.Audio.Length == 0) return null;
        var source = setting.Regions;
        var mapped = new List<(long Start, long End)>();
        foreach (var (at, _, clip) in AudioMix.SourceSegments(p))
        {
            int lo = 0, hi = source.Length;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (source[mid].End <= clip.In) lo = mid + 1;
                else hi = mid;
            }
            for (int i = lo; i < source.Length && source[i].Start < clip.Out; i++)
            {
                var region = source[i];
                long a = AudioMix.Frame(at + (Math.Max(clip.In, region.Start) - clip.In) / clip.Speed);
                long b = AudioMix.Frame(at + (Math.Min(clip.Out, region.End) - clip.In) / clip.Speed);
                if (b <= a) continue;
                // Do not bring the music up for a breath between syllables.
                if (mapped.Count > 0 && a - mapped[^1].End <= Attack + Hold + Release)
                    mapped[^1] = (mapped[^1].Start, b);
                else mapped.Add((a, b));
            }
        }
        return mapped.Count == 0 ? null : new(mapped.ToArray(), setting.ReductionDb);
    }

    int First(long frame)
    {
        int lo = 0, hi = spans.Length;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (spans[mid].End + Hold + Release <= frame) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    float Gain(int index, long frame)
    {
        var (a, b) = spans[index];
        if (frame < a - Attack) return 1;
        if (frame >= a && frame <= b + Hold) return low;
        float t = frame < a ? (a - frame) / (float)Attack : (frame - b - Hold) / (float)Release;
        return float.Lerp(low, 1, t * t * (3 - 2 * t));
    }

    internal float GainAt(long frame)
    {
        int i = First(frame);
        return i == spans.Length ? 1 : Gain(i, frame);
    }

    internal void Apply(Span<float> stereo, long start)
    {
        long end = start + stereo.Length / AudioMix.Channels;
        for (int i = First(start); i < spans.Length && spans[i].Start - Attack < end; i++)
        {
            long stop = Math.Min(end, spans[i].End + Hold + Release);
            for (long f = Math.Max(start, spans[i].Start - Attack); f < stop; f++)
            {
                int sample = (int)(f - start) * AudioMix.Channels;
                float gain = Gain(i, f);
                stereo[sample] *= gain;
                stereo[sample + 1] *= gain;
            }
        }
    }
}
