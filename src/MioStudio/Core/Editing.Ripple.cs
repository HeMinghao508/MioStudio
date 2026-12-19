namespace MioStudio.Core;

public static partial class Editing
{
    public static Project RemoveRange(Project p, double start, double end) =>
        RemoveRanges(p, [(start, end)]);

    public static Project RemoveRanges(Project p, IReadOnlyList<(double Start, double End)> ranges) =>
        RemoveRanges(p, ranges, 0, out _);

    // All intervals use the original edit clock. Build their complement once
    // so overlap, unsorted input and existing speed changes cannot shift cuts.
    public static Project RemoveRanges(Project p, IReadOnlyList<(double Start, double End)> ranges,
        double playhead, out double mappedPlayhead)
    {
        double duration = p.Duration;
        mappedPlayhead = double.IsFinite(playhead) ? Math.Clamp(playhead, 0, duration) : 0;
        if (ranges.Count == 0 || duration <= Epsilon) return p;

        List<VideoClip> clips = [];
        List<(double Start, double End, double At)> kept = [];
        double cursor = 0, length = 0, clipStart = 0;
        int index = 0;
        // Intersect each retained span with the existing clips in a single
        // forward pass. Use the emitted durations, including source rounding,
        // so joins agree exactly with Project.StartOf after fractional retimes.
        void KeepUntil(double end)
        {
            if (end - cursor <= Epsilon) return;
            while (index < p.Clips.Length && clipStart < end)
            {
                var clip = p.Clips[index];
                double clipEnd = clipStart + clip.Duration;
                double a = Math.Max(cursor, clipStart), b = Math.Min(end, clipEnd);
                if (b - a > Epsilon)
                {
                    // Preserve original edges so a tap at a split belongs to its right-hand clip.
                    double from = a <= clipStart + Epsilon ? clip.In : clip.In + (a - clipStart) * clip.Speed;
                    double to = b >= clipEnd - Epsilon ? clip.Out : clip.In + (b - clipStart) * clip.Speed;
                    if (to > from)
                    {
                        var part = from == clip.In && to == clip.Out ? clip : clip with { In = from, Out = to };
                        clips.Add(part);
                        kept.Add((a, b, length));
                        length += part.Duration;
                    }
                }
                if (clipEnd > end) break;
                index++;
                clipStart = clipEnd;
            }
        }
        foreach (var (a, b) in ranges.OrderBy(r => r.Start))
        {
            if (!double.IsFinite(a) || !double.IsFinite(b)) continue;
            double left = Math.Max(0, a), right = Math.Min(duration, b);
            if (right - left <= Epsilon || right <= cursor) continue;
            KeepUntil(left);
            cursor = right;
        }
        if (cursor == 0) return p;
        KeepUntil(duration);
        if (clips.Count == 0) return p;

        // A time in a removed pause collapses onto the join. A word whose
        // onset is gone no longer provides a reliable timing anchor.
        (double Time, bool Retained) Map(double time)
        {
            int lo = 0, hi = kept.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (kept[mid].End <= time) lo = mid + 1;
                else hi = mid;
            }
            if (lo == kept.Count) return (length, false);
            var (start, _, at) = kept[lo];
            return time < start ? (at, false) : (at + (time - start), true);
        }
        var edit = Retime(p, [.. clips], t => Map(t).Time,
            mapBeat: t => Map(t) is (var at, true) ? at : null);
        mappedPlayhead = Math.Clamp(Map(mappedPlayhead).Time, 0, edit.Duration);
        return edit;
    }

    static CaptionBeat[]? RebaseBeats(Caption cue, double start, double end, Func<double, double?> mapBeat)
    {
        double duration = cue.End - cue.Start;
        if (cue.Beats is not { Length: > 0 } beats || end <= start || Math.Abs(end - start - duration) <= Epsilon)
            return cue.Beats;
        List<CaptionBeat> result = [];
        foreach (var beat in beats)
        {
            if (beat.Fraction is not (>= 0 and < 1) ||
                mapBeat(cue.Start + beat.Fraction * duration) is not double time || time < start || time >= end) continue;
            result.Add(beat with { Fraction = (time - start) / (end - start) });
        }
        return result.Count > 0 ? [.. result] : null;
    }
}
