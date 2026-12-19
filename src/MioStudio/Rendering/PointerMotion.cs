using System.Runtime.CompilerServices;
using MioStudio.Core;
using SkiaSharp;

namespace MioStudio.Rendering;

// No state from the previously drawn frame. The source index is shared across
// preview, seeks and export, including reverse scrubbing and dropped frames.
internal static class PointerMotion
{
    static readonly ConditionalWeakTable<PointerTrack, PathIndex> Paths = new();
    static PathIndex Index(PointerTrack track) => Paths.GetValue(track, static t => new PathIndex(t));

    public static int LastAt<T>(T[] items, double time, Func<T, double> timestamp)
    {
        int start = 0, stop = items.Length;
        while (start < stop)
        {
            var middle = start + ((stop - start) >> 1);
            if (timestamp(items[middle]) > time) stop = middle;
            else start = middle + 1;
        }
        return start - 1;
    }

    internal static int ClickIndex(PointerTrack track, double t) => LastAt(track.Clicks, t, static c => c.Time);
    public static float Ease(double value)
    {
        var u = (float)Math.Clamp(value, 0, 1);
        return u * u * (3 - 2 * u);
    }

    readonly record struct Knot(double Time, SKPoint Point, bool Hidden);
    readonly record struct Gesture(double Start, double End);
    const double PressLeadSeconds = .100;

    sealed class PathIndex
    {
        readonly Knot[] path;
        readonly Gesture[] gestures;
        readonly double[] boundaries;

        public PathIndex(PointerTrack track)
        {
            var samples = track.Samples;
            var points = new Knot[samples.Length];
            var events = new List<Gesture>();
            var edges = new List<double>();
            double? down = null;
            SKPoint stable = default;
            double movingUntil = double.NegativeInfinity;
            for (int i = 0; i < samples.Length; i++)
            {
                var s = samples[i];
                // Physical clicks drive pressure and audio only. Spatial
                // reconstruction uses the uninterrupted position samples.
                var p = new SKPoint(s.X, s.Y);
                bool hidden = s.Shape == "hidden";
                bool edge = i == 0 || (samples[i - 1].Shape == "hidden") != hidden;
                if (edge) edges.Add(s.Time);
                // Suppress sub-two-pixel idle jitter at a 1080p reference.
                // Accumulate deliberate tiny moves against the last fixed point.
                float dx = (p.X - stable.X) * 1920, dy = (p.Y - stable.Y) * 1080;
                // Leave the dead band open during a sweep, otherwise a slow
                // straight move would alternate between stalls and two-pixel steps.
                if (edge)
                {
                    stable = p;
                    movingUntil = double.NegativeInfinity;
                }
                else if (s.Time < movingUntil || dx * dx + dy * dy >= 4)
                {
                    if (dx * dx + dy * dy >= .01f) movingUntil = s.Time + .08;
                    stable = p;
                }
                points[i] = new(s.Time, stable, hidden);
                if (s.Down) down ??= s.Time;
                else if (down is double start) { events.Add(new(start, s.Time)); down = null; }
            }
            if (down.HasValue) events.Add(new(down.Value, double.PositiveInfinity));
            path = points;
            boundaries = [.. edges];

            int index = 0, realEvents = events.Count;
            foreach (var hit in track.Clicks)
            {
                while (index < realEvents && events[index].End < hit.Time - .006) index++;
                if (index == realEvents || events[index].Start > hit.Time + .015)
                    // Legacy click-only tracks release at the click itself.
                    events.Add(new(hit.Time, hit.Time));
                else if (events[index].Start > hit.Time)
                    events[index] = events[index] with { Start = hit.Time };
            }
            if (realEvents < events.Count) events.Sort(static (a, b) => a.Start.CompareTo(b.Start));
            gestures = [.. events];
        }

        public float Pressure(double t, VideoClip clip, int duration)
        {
            if (gestures.Length == 0 || t < clip.In) return 0;
            int i = LastAt(gestures, Math.Min(t, Math.BitDecrement(clip.Out)), static g => g.Start);
            float released = 1;
            if (i >= 0)
            {
                var last = gestures[i];
                // Keep a drag held across the in point, but discard completed taps.
                if (last.Start >= clip.In || last.End > clip.In)
                {
                    if (t <= last.End) return 1;
                    double recovery = duration * .00065 * Math.Min(1, clip.Speed);
                    released = Ease((t - last.End) / recovery);
                }
            }

            // Only the visible next down can anticipate. Scale the lead into
            // source time so it always occupies 100 ms on the edited timeline.
            if (i + 1 < gestures.Length && gestures[i + 1].Start < clip.Out)
            {
                double untilDown = gestures[i + 1].Start - t;
                // Blend a second press into any unfinished release without a snap.
                released *= Ease(untilDown / (PressLeadSeconds * clip.Speed));
            }
            return 1 - released;
        }

        public SKPoint At(double t, PointerSample[]? raw = null)
        {
            SKPoint Point(int index) => raw == null ? path[index].Point : new(raw[index].X, raw[index].Y);
            int i = Math.Max(0, LastAt(path, t, static knot => knot.Time));
            var a = path[i];
            if (i == path.Length - 1 || t <= a.Time || a.Hidden || path[i + 1].Hidden) return Point(i);
            var b = path[i + 1];
            float f = (float)((t - a.Time) / (b.Time - a.Time));
            var left = Point(i);
            var right = Point(i + 1);
            return new(left.X + (right.X - left.X) * f, left.Y + (right.Y - left.Y) * f);
        }

        // Integrate a symmetric quadratic / biweight blend exactly. A short
        // window concentrates weight near the pointer; longer windows give
        // turns more room. Constant velocity has no phase lag in either case.
        public SKPoint Filter(double t, double radius, double concentration)
        {
            double end = t + radius;
            int i = Math.Max(0, LastAt(path, t - radius, static k => k.Time));
            double x = 0, y = 0;
            double mass = 0, moment = 0;
            for (; i + 1 < path.Length && path[i].Time < end; i++)
            {
                var a = path[i];
                var b = path[i + 1];
                if (b.Time <= a.Time) continue;
                double u = Math.Min(1, (b.Time - t) / radius);
                double v = 1 - u * u;
                double area = .5 + u * (.75 - .25 * u * u + concentration * .1875 * v * v);
                double m = v * v * (-.1875 + concentration * (.1875 - .15625 * v));
                double w = area - mass;
                double right = a.Hidden || b.Hidden ? 0 : ((t - a.Time) * w + radius * (m - moment)) / (b.Time - a.Time);
                x += a.Point.X * w + (b.Point.X - a.Point.X) * right;
                y += a.Point.Y * w + (b.Point.Y - a.Point.Y) * right;
                mass = area;
                moment = m;
            }
            return new((float)(x + path[i].Point.X * (1 - mass)), (float)(y + path[i].Point.Y * (1 - mass)));
        }

        public (double Before, double After) Limits(double t, VideoClip? clip)
        {
            int i = LastAt(boundaries, t, static x => x);
            double start = i < 0 ? path[0].Time : boundaries[i];
            double end = i + 1 == boundaries.Length ? path[^1].Time : Math.BitDecrement(boundaries[i + 1]);
            return (t - Math.Max(start, clip?.In ?? 0), Math.Min(end, clip?.Out ?? double.MaxValue) - t);
        }
    }

    // Tracking and camera logic use physical visibility, independent of icon styling.
    public static PointerSample SampleAt(PointerTrack track, double t)
    {
        if (track.Samples.Length == 0) return new(t, 0, 0, "hidden");
        return track.Samples[Math.Max(0, LastAt(track.Samples, t, static s => s.Time))];
    }
    public static bool VisibleAt(PointerTrack track, double t) => SampleAt(track, t).Shape != "hidden";

    public static SKPoint Position(PointerTrack track, double t, float smoothing, VideoClip? clip = null)
    {
        if (track.Samples.Length == 0) return new(.5f, .5f);
        var path = Index(track);
        if (smoothing <= 0) return path.At(t, track.Samples);
        var (before, after) = path.Limits(t, clip);
        double room = Math.Min(before, after);
        if (room < 1e-6) return path.At(t);
        double extent = .19 * Math.Clamp(smoothing, 0, 1) * (clip?.Speed ?? 1);
        double f = Math.Min(1, room / (2 * extent));
        double concentration = Math.Clamp(1 - 1.6 * smoothing, -.6, 1);
        return path.Filter(t, extent * f * (2 - f), concentration);
    }

    internal static float Tilt(SKPoint velocity, float sway, float dx, float dy)
    {
        float x = dx * velocity.X, y = dy * velocity.Y;
        float angle = (x + .48f * y) / MathF.Sqrt(1250 * 1250 + x * x + y * y);
        return angle * 23 * Math.Clamp(sway, 0, 1);
    }

    internal static float ScaleAt(PointerTrack track, double t, float pressure, VideoClip clip, int durationMs = 290)
    {
        if (pressure <= 0) return 1;
        float depth = Index(track).Pressure(t, clip, Math.Clamp(durationMs, 60, 500));
        return 1 - .28f * Math.Clamp(pressure, 0, 1) * depth;
    }
}
