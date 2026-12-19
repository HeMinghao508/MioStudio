using MioStudio.Core;

namespace MioStudio.Rendering;

/// <summary>Choose one anchor per cluster of explicit, retained actions.</summary>
internal static class ZoomSuggestions
{
    private const double Padding = .5, Rest = 2.1, MinimumShot = 3.2;
    internal const double MinimumTimeline = 2.2;
    private const float Magnification = 1.5f;

    private enum Intent { Point, Focus, Menu, Select, DoubleClick }

    internal static ZoomClip[] Create(Project project)
    {
        var track = project.Pointer;
        if (track.Clicks.Length == 0 || project.Duration < MinimumTimeline) return [];
        var crop = Camera.Crop(project.Scene);
        var result = new List<ZoomClip>();
        double offset = 0, duration = project.Duration, previous = double.NegativeInfinity;
        ClickEvent prior = default;
        Intent strongest = default;
        for (int i = 0; i < project.Clips.Length; i++)
        {
            var clip = project.Clips[i];
            int first = PointerMotion.LastAt(track.Clicks, Math.BitDecrement(clip.In), static p => p.Time) + 1;
            int up = 0;
            for (int index = first; index < track.Clicks.Length && track.Clicks[index].Time < clip.Out; index++)
            {
                var click = track.Clicks[index];
                if (!crop.Contains(click.X, click.Y)) continue;

                double time = offset + (click.Time - clip.In) / clip.Speed;
                double gap = time - previous;
                var intent = Intent.Point;
                if (gap <= .36 && prior.Button == click.Button &&
                    Math.Abs(prior.X - click.X) + Math.Abs(prior.Y - click.Y) < .015)
                    intent = Intent.DoubleClick;

                // A click can also start a drag that extends through plain
                // splits. A discontinuous jump in source time ends the gesture.
                double release = click.Time;
                int down = PointerMotion.LastAt(track.Samples, click.Time + .012, static p => p.Time);
                if (down >= 0 && track.Samples[down].Down)
                {
                    up = Math.Max(up, down);
                    while (up < track.Samples.Length && track.Samples[up].Down) up++;
                    var last = track.Samples[Math.Min(up, track.Samples.Length - 1)];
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
                if (intent == Intent.Point && down >= 0)
                {
                    double sampleAt = Math.Min(Math.BitDecrement(through), Math.Max(click.Time + .6, release));
                    int after = PointerMotion.LastAt(track.Samples, sampleAt, static p => p.Time);
                    if (after >= 0)
                    {
                        var point = track.Samples[after];
                        var dx = Math.Abs(point.X - click.X);
                        var dy = point.Y - click.Y;
                        if (release > click.Time && dx > .03f && dx > 1.8f * Math.Abs(dy)) intent = Intent.Select;
                        else if (dy > .03f && dy > dx * 1.5f) intent = Intent.Menu;
                        else if (point.Shape == "text" || dx + Math.Abs(dy) < .02f) intent = Intent.Focus;
                    }
                }

                double start = Math.Max(0, time - Padding);
                end = Math.Min(duration, end + Padding);
                // Measure rest from the end of the actual gesture, including
                // a drag. Never bounce out and back in for a brief idle gap.
                if (result.Count == 0 || start - result[^1].End > Rest)
                {
                    result.Add(new(start, end, Magnification, click.X, click.Y));
                    strongest = intent;
                }
                else
                {
                    var current = result[^1];
                    if (intent > strongest)
                    {
                        current = current with { X = click.X, Y = click.Y };
                        strongest = intent;
                    }
                    result[^1] = current with { End = Math.Max(current.End, end) };
                }
                previous = time;
                prior = click;
            }
            offset += clip.Duration;
        }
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
            if (count > 0 && shot.Start - result[count - 1].End < ZoomCurve.ConnectionGap)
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
