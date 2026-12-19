using System.Numerics;
using MioStudio.Core;
using SkiaSharp;

namespace MioStudio.Rendering;

/// <summary>
/// Turns raw source gestures into sparse camera destinations on the edit clock.
/// All three components are affine coefficients, so the same filter moves the
/// frame and magnifies it without causing the zoom pivot to drift.
/// </summary>
internal static class FocusPath
{
    internal readonly record struct Target(double Time, Vector3 Value);

    internal static void Trace(List<Target> path, Project project,
        ZoomClip lens, SKRect crop)
    {
        double begin = lens.Start, stop = lens.End;
        float scale = Math.Clamp(lens.Scale, 1, 10);
        float half = .5f / scale;
        float radius = half * Math.Clamp(project.Camera.SafeArea, .1f, .92f);
        float Limit(float x) => Math.Clamp(x, half, 1 - half);
        Vector3 Goal(float x, float y) => new(scale - 1, (.5f - x) * scale, (.5f - y) * scale);

        var focus = new SKPoint(Limit((lens.X - crop.Left) / crop.Width), Limit((lens.Y - crop.Top) / crop.Height));
        int initial = path.Count;
        path.Add(new(begin, Goal(focus.X, focus.Y)));
        if (!lens.Follow || scale <= 1 || stop <= 0) return;

        var track = project.Pointer;
        double lastClick = double.NegativeInfinity;
        void Observe(double time, float x, float y, bool pressed)
        {
            if (!crop.Contains(x, y)) return;
            x = (x - crop.Left) / crop.Width;
            y = (y - crop.Top) / crop.Height;
            double at = time;
            if (pressed)
            {
                // If a single jump would put a click entirely out of shot, give
                // the lens time to cover that distance. Don't lead ordinary
                // hovering, or start the move before the preceding interaction.
                int k = path.Count - 1;
                while (k > initial && path[k].Time > time - .22) k--;
                var prior = path[k].Value;
                float dx = Math.Abs(x - (.5f - prior.Y / scale));
                float dy = Math.Abs(y - (.5f - prior.Z / scale));
                float travel = Math.Max(dx, dy) / half;
                if (travel > 1)
                {
                    double lead = Math.Min(.65, .22 + .18 * Math.Log(travel));
                    at = Math.Min(time, Math.Max(Math.Max(begin, lastClick + .04), time - lead));
                    while (path.Count > initial + 1 && path[^1].Time > at) path.RemoveAt(path.Count - 1);
                    var previous = path[^1].Value;
                    focus = new(.5f - previous.Y / scale, .5f - previous.Z / scale);
                }
                lastClick = time;
            }
            // The reference point is the last destination, not the animated
            // center. Small hand movements cannot feed back into camera motion.
            var next = new SKPoint(Math.Abs(x - focus.X) > radius ? Limit(x) : focus.X,
                                   Math.Abs(y - focus.Y) > radius ? Limit(y) : focus.Y);
            if (next == focus) return;
            focus = next;
            path.Add(new(at, Goal(next.X, next.Y)));
        }

        // Merge button and position streams after projecting retained source
        // ranges onto the edit clock. A split inside a hold creates no event.
        if (project.Clips.Length == 0 || begin >= project.Duration) return;
        int first = project.Locate(begin).Index;
        for (int i = first; i < project.Clips.Length; i++)
        {
            var clip = project.Clips[i];
            double offset = project.StartOf(i);
            if (offset >= stop) break;
            double lo = clip.In + Math.Max(0, begin - offset) * clip.Speed;
            double hi = Math.Min(clip.Out, clip.In + (stop - offset) * clip.Speed);
            int s = PointerMotion.LastAt(track.Samples, Math.BitDecrement(lo), static p => p.Time) + 1;
            int c = PointerMotion.LastAt(track.Clicks, Math.BitDecrement(lo), static p => p.Time) + 1;

            // Compression stores stationary spans at their endpoints only.
            if (s > 0 && (s == track.Samples.Length || track.Samples[s].Time > lo) &&
                (i == first || Math.Abs(project.Clips[i - 1].Out - clip.In) > .000001))
            {
                var held = track.Samples[s - 1];
                if (held.Shape != "hidden") Observe(Math.Max(offset, begin), held.X, held.Y, false);
            }
            while (true)
            {
                double motion = s < track.Samples.Length ? track.Samples[s].Time : double.PositiveInfinity;
                double press = c < track.Clicks.Length ? track.Clicks[c].Time : double.PositiveInfinity;
                double next = Math.Min(motion, press);
                if (next >= hi) break;
                double time = offset + (next - clip.In) / clip.Speed;
                if (press <= motion)
                {
                    var p = track.Clicks[c++];
                    Observe(time, p.X, p.Y, true);
                    if (press == motion) s++;
                }
                else
                {
                    var p = track.Samples[s++];
                    if (p.Shape != "hidden") Observe(time, p.X, p.Y, false);
                }
            }
        }
    }
}
