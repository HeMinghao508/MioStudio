using MioStudio.Core;

namespace MioStudio.Rendering;

/// <summary>Choose one anchor per cluster of explicit, retained actions.</summary>
internal static class ZoomSuggestions
{
    internal const double LeadIn = .5, MinimumTimeline = 2.2;
    private const double Rest = 2.1, MinimumShot = 3.2;
    private const float Magnification = 1.5f;

    // Share eligibility with the editor hint. Stop at the first retained
    // click without computing drag spans or allocating a list of shots.
    internal static bool CanSuggest(Project project) => RetainedClicks(project).Any();

    private static IEnumerable<(double Time, ClickEvent Click, int Clip)> RetainedClicks(Project project)
    {
        var clicks = project.Pointer.Clicks;
        if (clicks.Length == 0 || project.Duration < MinimumTimeline) yield break;
        var crop = Camera.Crop(project.Scene);
        foreach (var (time, index, clip) in project.Events(clicks, static c => c.Time))
        {
            var click = clicks[index];
            if (crop.Contains(click.X, click.Y)) yield return (time, click, clip);
        }
    }

    internal static ZoomClip[] Create(Project project)
    {
        var samples = project.Pointer.Samples;
        var result = new List<ZoomClip>();
        int previousClip = -1, up = 0;
        foreach (var (time, click, i) in RetainedClicks(project))
        {
            var clip = project.Clips[i];
            if (previousClip != i)
            {
                up = 0;
                previousClip = i;
            }
            // A drag can continue through a plain split, but not a cut.
            double release = click.Time;
            int down = PointerMotion.LastAt(samples, click.Time + .012, static p => p.Time);
            if (down >= 0 && samples[down].Down)
            {
                up = Math.Max(up, down);
                while (up < samples.Length && samples[up].Down) up++;
                var last = samples[Math.Min(up, samples.Length - 1)];
                if (last.Time - click.Time >= .16 &&
                    Math.Abs(last.X - click.X) + Math.Abs(last.Y - click.Y) > .015)
                    release = last.Time;
            }

            double end = time + (Math.Min(clip.Out, release) - click.Time) / clip.Speed;
            double through = clip.Out;
            for (int j = i + 1; j < project.Clips.Length && through < release; j++)
            {
                var next = project.Clips[j];
                if (Math.Abs(through - next.In) > .000001) break;
                through = next.Out;
                end += Math.Max(0, Math.Min(through, release) - next.In) / next.Speed;
            }

            // Keep the first press as the zoom pivot. Later actions extend
            // the shot and drive the follow path only when they happen.
            double start = Math.Max(0, time - LeadIn);
            end = Math.Min(project.Duration, end + LeadIn);
            if (result.Count == 0 || start - result[^1].End > Rest)
                result.Add(new(start, end, Magnification, click.X, click.Y));
            else if (end > result[^1].End)
                result[^1] = result[^1] with { End = end };
        }
        return ExpandShots(result, project.Duration);
    }

    private static ZoomClip[] ExpandShots(List<ZoomClip> result, double duration)
    {
        // Expand an isolated click around its center, borrowing idle time
        // from the other side at a timeline edge. Reconcile AFTER padding:
        // two nearby edge clicks must not get squeezed back into tiny shots.
        double minimum = Math.Min(duration, MinimumShot);
        int count = 0;
        for (int i = 0; i < result.Count; i++)
        {
            var shot = result[i];
            if (shot.End - shot.Start < minimum)
            {
                double start = Math.Clamp((shot.Start + shot.End - minimum) / 2, 0, duration - minimum);
                shot = shot with { Start = start, End = Math.Min(duration, start + minimum) };
            }
            // Generation always uses the default gap. Changing the handoff
            // setting only affects the curve evaluated for existing shots.
            double gap = count == 0 ? double.PositiveInfinity : shot.Start - result[count - 1].End;
            if (gap < CameraTuning.DefaultConnectionGap)
            {
                var previousShot = result[count - 1];
                result[count - 1] = previousShot with { End = Math.Max(previousShot.End, shot.End) };
            }
            else result[count++] = shot;
        }
        result.RemoveRange(count, result.Count - count);
        return [.. result];
    }
}
