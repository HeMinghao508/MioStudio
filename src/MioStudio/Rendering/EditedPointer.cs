using System.Runtime.CompilerServices;
using MioStudio.Core;
using SkiaSharp;

namespace MioStudio.Rendering;

// Continuous motion in output seconds. Independent of preview frame rate,
// clip order and previous seeks. Never samples a removed interval.
internal sealed class EditedPointer
{
    private readonly record struct Run(double Start, VideoClip Clip);
    private PointerTrack track = PointerTrack.Empty;
    private VideoClip[] clips = [];
    private float smooth;
    private double aspect, duration;
    private Run[] runs = [];
    private double[] radius = [];

    // Reuse the very same continuous ranges for clicks, keycaps, webcam and
    // pointer travel. A cut-list snapshot is immutable and owns the index.
    private static readonly ConditionalWeakTable<VideoClip[], Continuity> Cache = new();
    private sealed class Continuity
    {
        public readonly VideoClip[] ByIndex;
        public readonly Run[] Runs;
        public readonly double Duration;

        public Continuity(VideoClip[] clips)
        {
            ByIndex = new VideoClip[clips.Length];
            List<Run> runs = [];
            for (int first = 0; first < clips.Length;)
            {
                var clip = clips[first];
                int end = first + 1;
                while (end < clips.Length && clip.Speed == clips[end].Speed &&
                    Math.Abs(clips[end - 1].Out - clips[end].In) < .000001) end++;
                if (end > first + 1) clip = clip with { Out = clips[end - 1].Out };
                Array.Fill(ByIndex, clip, first, end - first);
                runs.Add(new(Duration, clip));
                Duration += clip.Duration;
                first = end;
            }
            Runs = [.. runs];
        }
    }

    private static Continuity For(VideoClip[] clips) => Cache.GetValue(clips, static c => new(c));
    internal static VideoClip ContinuousClip(Project project, int index) =>
        project.Clips.Length == 1 ? project.Clips[0] : For(project.Clips).ByIndex[index];

    private void Prepare(Project p)
    {
        double ratio = (double)p.Height / Math.Max(1, p.Width);
        if (p.Clips == clips && track == p.Pointer && smooth == p.Cursor.Smooth && aspect == ratio) return;
        clips = p.Clips;
        track = p.Pointer;
        smooth = p.Cursor.Smooth;
        aspect = ratio;
        var continuity = For(clips);
        duration = continuity.Duration;
        runs = continuity.Runs;
        radius = new double[runs.Length + 1];
        for (int i = 1; i < runs.Length; i++)
        {
            var a = runs[i - 1].Clip;
            var b = runs[i].Clip;
            if (!PointerMotion.VisibleAt(track, Math.BitDecrement(a.Out)) ||
                !PointerMotion.VisibleAt(track, b.In)) continue;
            var d = PointerMotion.Position(track, a.Out, smooth, a) - PointerMotion.Position(track, b.In, smooth, b);
            double distance = Math.Sqrt(d.X * d.X + d.Y * d.Y * aspect * aspect);
            radius[i] = .085 + .065 * smooth + Math.Min(1.35, distance) * (.23 + .12 * smooth);
        }
        // Limit the slope of successive widths so adjacent blend functions
        // stay ordered. Even a sub-frame middle clip has a nonnegative weight.
        for (int i = 2; i < runs.Length; i++)
            if (radius[i] > 0) radius[i] = Math.Max(radius[i], radius[i - 1] - .8 * runs[i - 1].Clip.Duration);
        for (int i = runs.Length - 2; i > 0; i--)
            if (radius[i] > 0) radius[i] = Math.Max(radius[i], radius[i + 1] - .8 * runs[i].Clip.Duration);
    }

    // Integrate a smooth acceleration ramp, constant cruise, then symmetric
    // braking. The edit falls inside the cruise, never at a stop or a spike.
    private static double Blend(double u)
    {
        const double ramp = .34;
        if (u <= 0) return 0;
        if (u >= 1) return 1;
        if (u > .5) return 1 - Blend(1 - u);
        if (u >= ramp) return (u - ramp / 2) / (1 - ramp);
        double f = u / ramp;
        return ramp * f * f * f * (1 - .5 * f) / (1 - ramp);
    }

    private static double SoftStart(double t, double width)
    {
        if (t >= width) return t;
        if (t <= -width) return 0;
        double f = .5 * (t / width + 1);
        return width * f * f * f * (2 - f);
    }

    private SKPoint PositionAt(double time)
    {
        int i = Math.Max(0, PointerMotion.LastAt(runs, time, static r => r.Start));
        while (i > 0 && time < runs[i].Start + radius[i]) i--;
        double remaining = 1, x = 0, y = 0;
        for (; i < runs.Length; i++)
        {
            var (start, clip) = runs[i];
            double length = clip.Duration;
            double next = i + 1 < runs.Length && radius[i + 1] > 0
                ? Blend(.5 + (time - runs[i + 1].Start) / (2 * radius[i + 1])) : 0;
            double weight = remaining - next;
            double t = time - start;
            // Ease each local clock at its boundary, preserving motion on
            // both sides without reading the discarded source frames.
            if (t < length * .5) t = SoftStart(t, Math.Min(length * .5, radius[i] * .52));
            else t = length - SoftStart(length - t, Math.Min(length * .5, radius[i + 1] * .52));
            var p = PointerMotion.Position(track, clip.In + t * clip.Speed, smooth, clip);
            x += weight * p.X;
            y += weight * p.Y;
            if (next <= 0) break;
            remaining = next;
        }
        return new((float)x, (float)y);
    }

    internal SKPoint Position(Project p, double time)
    {
        Prepare(p);
        return PositionAt(Math.Clamp(time, 0, duration));
    }

    internal SKPoint Velocity(Project p, double time, double window, bool trailing = false)
    {
        Prepare(p);
        double a = Math.Max(0, time - window * (trailing ? 1 : .5));
        double b = Math.Min(duration, trailing ? time : time + window * .5);
        if (b - a < 1e-6 || !Visible(a) || !Visible(b)) return default;
        var d = PositionAt(b) - PositionAt(a);
        return new((float)(d.X / (b - a)), (float)(d.Y / (b - a)));
    }

    private double SourceTime(double at)
    {
        var run = runs[Math.Max(0, PointerMotion.LastAt(runs, at, static piece => piece.Start))];
        return Math.Min(Math.BitDecrement(run.Clip.Out), run.Clip.In + (at - run.Start) * run.Clip.Speed);
    }

    private bool Visible(double at) => PointerMotion.VisibleAt(track, SourceTime(at));

    internal SKPoint? VisiblePosition(Project project, double at, out double sourceTime)
    {
        Prepare(project);
        sourceTime = 0;
        if (runs.Length == 0 || at < 0 || at >= duration) return null;
        sourceTime = SourceTime(at);
        return PointerMotion.VisibleAt(track, sourceTime) ? PositionAt(at) : null;
    }

    // Integrate a causal one-pole response over the retained trace. Fixed
    // quadrature makes scrubbing and out-of-order export independent of fps.
    internal SKPoint? Follow(Project p, double time, float speed)
    {
        Prepare(p);
        if (runs.Length == 0 || track.Samples.Length == 0) return null;
        double tau = .085 / Math.Clamp(speed, .35f, 3);
        double x = 0, y = 0, total = 0;
        for (int i = 0; i < 32; i++)
        {
            double age = (i + .5) * .1875;
            double at = Math.Max(0, time - tau * age);
            if (!Visible(at)) continue;
            var pos = PositionAt(at);
            double weight = Math.Exp(-age);
            x += pos.X * weight;
            y += pos.Y * weight;
            total += weight;
        }
        return total == 0 ? null : new((float)(x / total), (float)(y / total));
    }
}
