using System.Numerics;
using System.Runtime.InteropServices;
using MioStudio.Core;
using SkiaSharp;

namespace MioStudio.Rendering;

/// <summary>A lens has its own sequence of destinations in cropped source space.</summary>
internal sealed class FocusPath
{
    private readonly record struct Move(double Start, Vector2 Center);
    private readonly Move[] moves;
    private readonly float scale;
    private readonly float rate;

    // Both pans in the reference reach half travel at 150 ms and 90% at
    // 320 ms. Keep this response independent of the zoom spring and duration.
    private static readonly ZoomResponse Pan = ZoomResponse.For(new(Motion: MotionMode.Fast));

    internal FocusPath(Project project, ZoomClip lens, SKRect crop)
    {
        scale = Math.Clamp(lens.Scale, 1, 10);
        rate = project.Camera.TrackingRate;
        float half = .5f / scale;
        Vector2 low = new(half), high = new(1 - half);
        Vector2 Normalize(float x, float y) => new((x - crop.Left) / crop.Width, (y - crop.Top) / crop.Height);
        var pivot = Vector2.Clamp(Normalize(lens.X, lens.Y), low, high);
        var home = new Move(lens.Start, pivot);
        if (!lens.Follow || scale <= 1 || project.Clips.Length == 0 || lens.Start >= project.Duration)
        {
            moves = [home];
            return;
        }

        var plan = new List<Move> { home };
        float radius = half * project.Camera.EffectiveSafeArea;
        // An exit opens a short interval in which to choose the landing point.
        // A turn during that interval is a single diagonal move. For sustained
        // drags, retain further destinations on a sparse edit-clock grid.
        const double interval = 1d / 30;
        double landing = Math.Min(.25, .36 / rate);
        // The mean delay of the pan kernel is ~180 ms. Compensate for the
        // distance travelled during that delay on a long, even drag.
        double cruise = Math.Min(.4, .18 / rate - interval * .5);
        double floor = lens.Start, departure = double.NegativeInfinity, changed = departure;
        bool opening = true;

        void Break(double time)
        {
            opening = false;
            departure = changed = double.NegativeInfinity;
            floor = time;
        }

        // Keep the response window bounded even for dense or coincident events
        // in imported tracks. The home pose is never replaced.
        void Commit(double at, Vector2 aim)
        {
            if (plan.Count > 1 && at - plan[^1].Start < 1d / 240) plan[^1] = new(at, aim);
            else plan.Add(new(at, aim));
        }

        void Observe(double time, float x, float y, bool click)
        {
            if (double.IsPositiveInfinity(floor)) Break(time);
            if (!crop.Contains(x, y))
            {
                Break(double.PositiveInfinity);
                return;
            }

            var point = Normalize(x, y);
            var aim = Vector2.Clamp(point, low, high);
            // Older auto shots can store the location of a later action.
            // Use the opening press as a single pivot, not a second pan
            // superimposed on the zoom. A cut or hidden interval ends the lead.
            if (click && opening && time <= lens.Start + ZoomSuggestions.LeadIn + 1e-8)
            {
                plan.Clear();
                plan.Add(new(lens.Start, aim));
                Break(time);
                return;
            }
            var origin = plan[^1].Center;
            var delta = Vector2.Abs(point - origin);
            // At a constrained edge, outward motion cannot move that axis.
            // It must not turn a tiny adjustment on the other axis into a pan.
            bool outside = aim.X != origin.X && delta.X > radius || aim.Y != origin.Y && delta.Y > radius;
            bool moving = time <= departure + landing || time - changed <= (outside ? .32 : .12);
            var distance = Vector2.Abs(aim - origin);
            bool displaced = Math.Max(distance.X, distance.Y) > .005f * half;

            // A remote click can arrive in a single input sample. Reserve enough
            // approach time for it, without borrowing from a cut or earlier click.
            if (click)
            {
                var predicted = CenterAt(CollectionsMarshal.AsSpan(plan), time);
                var jump = Vector2.Abs(point - predicted);
                if (Math.Max(jump.X, jump.Y) > half)
                {
                    double start = Math.Max(floor, time - Math.Min(.65, .45 / rate));
                    while (plan.Count > 1 && plan[^1].Start >= start) plan.RemoveAt(plan.Count - 1);
                    Commit(start, aim);
                    Break(time);
                    return;
                }
            }

            if (moving && displaced)
            {
                var last = plan[^1];
                float blend = PointerMotion.Ease((time - departure - landing) / .4);
                double at = time - (landing + (cruise - landing) * blend);
                if (at < last.Start + interval)
                    plan[^1] = last with { Center = aim };
                else
                    plan.Add(new(at, aim));
                changed = time;
            }
            else if (outside)
            {
                departure = changed = time;
                Commit(time, aim);
            }
            if (click) Break(time);
        }

        // Read retained samples and presses in one pass. A simple split holds
        // the same gesture, while a jump in source time begins a new one.
        var samples = project.Pointer.Samples;
        var clicks = project.Pointer.Clicks;
        int first = project.Locate(lens.Start).Index;
        for (int i = first; i < project.Clips.Length; i++)
        {
            var clip = project.Clips[i];
            double offset = project.StartOf(i);
            if (offset >= lens.End) break;
            double start = Math.Max(offset, lens.Start);
            double lo = clip.In + (start - offset) * clip.Speed;
            double hi = Math.Min(clip.Out, clip.In + (lens.End - offset) * clip.Speed);
            int s = PointerMotion.LastAt(samples, Math.BitDecrement(lo), static p => p.Time) + 1;
            int c = PointerMotion.LastAt(clicks, Math.BitDecrement(lo), static p => p.Time) + 1;
            if (i == first || Math.Abs(project.Clips[i - 1].Out - clip.In) > .000001)
            {
                if (i != first) Break(start);
                // Compressed holds have no sample at the in point.
                if (s > 0 && (s == samples.Length || samples[s].Time > lo) && samples[s - 1].Shape != "hidden")
                    Observe(start, samples[s - 1].X, samples[s - 1].Y, false);
            }
            while (true)
            {
                double motion = s < samples.Length ? samples[s].Time : double.PositiveInfinity;
                double press = c < clicks.Length ? clicks[c].Time : double.PositiveInfinity;
                double next = Math.Min(motion, press);
                if (next >= hi) break;
                double time = offset + (next - clip.In) / clip.Speed;
                if (press <= motion)
                {
                    var hit = clicks[c++];
                    Observe(time, hit.X, hit.Y, true);
                    if (motion == press) s++;
                }
                else
                {
                    var p = samples[s++];
                    if (p.Shape == "hidden") Break(double.PositiveInfinity);
                    else Observe(time, p.X, p.Y, false);
                }
            }
        }
        moves = [.. plan];
    }

    private Vector2 CenterAt(ReadOnlySpan<Move> steps, double time)
    {
        // Only unfinished moves contribute. Blend their successive responses,
        // preserving both position and velocity when another target arrives.
        int i = steps.Length - 1;
        var center = steps[i].Center;
        for (; i > 0; i--)
        {
            double phase = (time - steps[i].Start) * rate;
            if (phase >= 1) break;
            center += (steps[i - 1].Center - steps[i].Center) * (1 - Pan.At(phase));
        }
        return center;
    }

    internal Vector3 At(double time)
    {
        int count = Math.Max(1, PointerMotion.LastAt(moves, time, static m => m.Start) + 1);
        var center = CenterAt(moves.AsSpan(0, count), time);
        return new(scale - 1, (.5f - center.X) * scale, (.5f - center.Y) * scale);
    }
}
