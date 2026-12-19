namespace MioStudio.Core;

// Local decisions only. The project, its undo history and the original clips
// stay untouched until the user asks to apply the selected ranges.
internal sealed class SpeechReview
{
    readonly VideoClip[] clips;
    readonly PointerTrack pointer;
    readonly string source;
    readonly string? mic;
    readonly bool[] actions, trim;
    internal (double Start, double End)[] Cuts { get; }
    internal int Selected { get; set; }
    internal int Count { get; private set; }
    internal int Protected { get; private set; }
    internal double Removed { get; private set; }
    internal bool Trims(int index) => trim[index];
    internal bool HasAction(int index) => actions[index];
    internal bool Matches(Project p) => clips == p.Clips && pointer == p.Pointer &&
        source == p.Source && mic == p.Microphone?.Path;

    internal SpeechReview(Project p, (double Start, double End)[] cuts, CancellationToken token = default)
    {
        clips = p.Clips;
        pointer = p.Pointer;
        source = p.Source;
        mic = p.Microphone?.Path;
        Cuts = cuts;
        actions = new bool[cuts.Length];
        trim = new bool[cuts.Length];
        if (cuts.Length == 0) return;
        Protect(pointer.Clicks, static c => c.Time);
        Protect(pointer.Taps, static t => t);
        Protect(pointer.Keys, static k => k.Time);
        for (int i = 0; i < cuts.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var (a, b) = cuts[i];
            if (!actions[i]) actions[i] = HeldButton(p, a, b);
            if (actions[i]) Protected++;
            else Select(i, true);
        }

        void Protect<T>(T[] events, Func<T, double> stamp)
        {
            if (events.Length == 0) return;
            int i = 0;
            foreach (var (time, _, _) in p.Events(events, stamp))
            {
                token.ThrowIfCancellationRequested();
                while (i < cuts.Length && time >= cuts[i].End) i++;
                if (i == cuts.Length) break;
                if (time >= cuts[i].Start) actions[i] = true;
            }
        }
    }

    // A drag can begin before a pause, even in a clip that was split or sped up.
    static bool HeldButton(Project p, double start, double end)
    {
        var samples = p.Pointer.Samples;
        if (samples.Length == 0) return false;
        for (int c = p.Locate(start).Index; c < p.Clips.Length && p.StartOf(c) < end; c++)
        {
            var clip = p.Clips[c];
            double a = clip.In + Math.Max(0, start - p.StartOf(c)) * clip.Speed;
            double b = Math.Min(clip.Out, clip.In + (end - p.StartOf(c)) * clip.Speed);
            int lo = 0, hi = samples.Length;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (samples[mid].Time <= a) lo = mid + 1;
                else hi = mid;
            }
            if (lo > 0 && samples[lo - 1].Down) return true;
            for (int j = lo; j < samples.Length && samples[j].Time < b; j++)
                if (samples[j].Down) return true;
        }
        return false;
    }

    internal void Select(int index, bool remove)
    {
        if (trim[index] == remove) return;
        trim[index] = remove;
        int sign = remove ? 1 : -1;
        Count += sign;
        if (actions[index]) Protected -= sign;
        Removed += sign * (Cuts[index].End - Cuts[index].Start);
    }

    internal (double Start, double End)[] Chosen() => Cuts.Where((_, i) => trim[i]).ToArray();

    internal SpeechAudition Listen(Project p, int? index, bool after)
    {
        if (!Matches(p)) throw new InvalidOperationException("The speech review is out of date.");
        const double context = 1.25;
        double start = index is int i ? Cuts[i].Start : 0;
        double end = index is int j ? Cuts[j].End : p.Duration;
        if (!after) return new(p, Math.Max(0, start - context), Math.Min(p.Duration, end + context), []);

        // Audition the proposed join even for an unchecked row, without
        // changing the user's choice. Include all the other selected cuts.
        var cuts = Cuts.Where((_, i) => trim[i] || i == index).ToArray();
        var result = Editing.RemoveRanges(p, cuts, start, out double join);
        return new(result, Math.Max(0, join - context),
            index == null ? result.Duration : Math.Min(result.Duration, join + context), cuts);
    }
}

// The temporary player runs on edited time. The visible playhead stays on
// the original timeline, jumping over each removed half-open interval.
internal sealed class SpeechAudition
{
    readonly (double At, double Removed)[] joins;
    internal Project Model { get; }
    internal double Start { get; }
    internal double End { get; }

    internal SpeechAudition(Project model, double start, double end, (double Start, double End)[] cuts)
    {
        Model = model;
        Start = start;
        End = end;
        joins = new (double, double)[cuts.Length];
        double removed = 0;
        for (int i = 0; i < cuts.Length; i++)
        {
            double at = cuts[i].Start - removed;
            removed += cuts[i].End - cuts[i].Start;
            joins[i] = (at, removed);
        }
    }

    internal double OriginalTime(double position)
    {
        int lo = 0, hi = joins.Length;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (position < joins[mid].At - 1e-9) hi = mid;
            else lo = mid + 1;
        }
        return position + (lo == 0 ? 0 : joins[lo - 1].Removed);
    }
}
