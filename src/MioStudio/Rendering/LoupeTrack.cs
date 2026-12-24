using MioStudio.Core;
using SkiaSharp;

namespace MioStudio.Rendering;

internal readonly record struct LoupePose(SKPoint Center, float Radius, float Zoom, float Bend, float Shadow, float Amount)
{
    // During a long traverse, briefly widen the field so the destination
    // becomes visible before the lens settles. Nearby adjustments keep
    // their requested power. The envelope peaks after the fastest motion.
    internal static LoupePose Glide(LoupePose from, LoupePose to, float u)
    {
        float travel = (to.Center - from.Center).Length / Math.Max(1, from.Radius + to.Radius);
        float distance = PointerMotion.Ease((travel - .35f) / .52f);
        float zoom = float.Lerp(from.Zoom, to.Zoom, u);
        float pull = distance * u * (1 - u) * (1.16f + 1.91f * u * u);
        // Large lenses open a little ahead of the translation on a long glide.
        float size = u + distance * u * (1 - u) * (.07f + .14f * u);
        return new(new(float.Lerp(from.Center.X, to.Center.X, u), float.Lerp(from.Center.Y, to.Center.Y, u)),
            float.Lerp(from.Radius, to.Radius, size), zoom - (zoom - 1) * pull,
            float.Lerp(from.Bend, to.Bend, u), float.Lerp(from.Shadow, to.Shadow, u), 1);
    }
}

// Touching glass marks behave like successive stops of one lens. The index
// belongs to a renderer, and is only needed when a lens is actually visible.
internal sealed class LoupeTrack
{
    private sealed class Interval(double start)
    {
        internal readonly double Start = start;
        internal double End;
    }

    private sealed class Stop(Annotation mark, Stop? previous)
    {
        internal readonly Annotation Mark = mark;
        internal readonly Stop? Previous = previous;
        internal Stop? Next;
        internal readonly Interval Group = previous?.Group ?? new(mark.Start);
    }

    // Model a short acceleration followed by exponential braking. Joining
    // in the exponent keeps velocity continuous, even at fractional times.
    // A full glide covers half the distance in ~110 ms and 90% in ~245 ms.
    private const double Settle = .65;
    private static float Response(double age, double ramp, double exponent, double decay)
    {
        if (age <= 0) return 0;
        if (age >= Settle) return 1;
        double offset = ramp * (1 - 1 / exponent);
        double clock = age < ramp ? ramp / exponent * Math.Pow(age / ramp, exponent) : age - offset;
        return (float)((1 - Math.Exp(-decay * clock)) / (1 - Math.Exp(-decay * (Settle - offset))));
    }

    private static float Power(double age, float zoom)
    {
        // Higher optical powers start gently but brake more quickly.
        float depth = PointerMotion.Ease(zoom - 2);
        return Response(age, .104 + .024 * depth, 2 - .17 * depth, 11.8 + 1.3 * depth);
    }

    private static float Position(double age, Annotation a, Annotation b, double aspect)
    {
        double dx = a.X - b.X, dy = (a.Y - b.Y) / aspect;
        double span = Math.Sqrt(dx * dx + dy * dy) / Math.Max(.001, (a.Width + b.Width) * .5);
        float far = PointerMotion.Ease((span - .3) / .55);
        return Response(age, .104 + .0153 * far, 2.01 - .195 * far, 11.8 + .92 * far);
    }

    private static float BreathingScale(Stop stop, double time, float amount)
    {
        // Let the optical entrance and the fast part of each glide lead.
        // Return to the authored diameter with zero velocity at a real join.
        double delay = stop.Previous == null ? .10 : .28;
        float weight = amount * PointerMotion.Ease((time - stop.Mark.Start - delay) / .45);
        if (stop.Next != null) weight *= PointerMotion.Ease((stop.Next.Mark.Start - time) / .50);
        if (weight <= 0) return 1;

        // Half breaths average 1.2 s. Jitter both their timing and depth,
        // indexing by group time so a split, seek or dropped frame can't
        // restart the motion. The center and text magnification stay fixed.
        double phase = (time - stop.Group.Start) / 1.2;
        uint seed = (uint)Math.Round(stop.Group.Start * 1000);
        (double Time, float Depth) Extremum(int index)
        {
            uint bits = unchecked((seed + (uint)index + 1) * 0x9E3779B9u);
            bits = unchecked((bits ^ (bits >> 16)) * 0x85EBCA6Bu);
            bits ^= bits >> 13;
            double offset = .32 * (bits & 65535) / 65535d;
            float depth = .004f + .003f * (bits >> 16) / 65535f;
            return (index + offset, (index & 1) == 0 ? depth : -depth);
        }
        int i = (int)Math.Floor(phase);
        var pivot = Extremum(i);
        var (a, b) = phase < pivot.Time ? (Extremum(i - 1), pivot) : (pivot, Extremum(i + 1));
        float u = PointerMotion.Ease((phase - a.Time) / (b.Time - a.Time));
        return 1 + weight * float.Lerp(a.Depth, b.Depth, u);
    }

    private Annotation[]? snapshot;
    private readonly Dictionary<Annotation, Stop> stops = new(ReferenceEqualityComparer.Instance);

    // A snapped drag can leave a sub-microsecond difference after subtracting
    // and adding the delta. Only normalize the join key, never mark visibility.
    private static double Key(double t) => Math.Round(t, 6);

    private void Index(Annotation[] marks)
    {
        if (snapshot == marks) return;
        snapshot = marks;
        stops.Clear();
        var ends = new Dictionary<double, Stop>();
        foreach (var m in marks.Where(m => m.Kind == "loupe" && m.Animate).OrderBy(m => m.Start))
        {
            ends.Remove(Key(m.Start), out var prev);
            // Splitting a stop must not add another easing pass.
            var stop = prev != null && prev.Mark.X == m.X && prev.Mark.Y == m.Y &&
                prev.Mark.Width == m.Width && prev.Mark.Glass == m.Glass ? prev : new Stop(m, prev);
            if (prev != null && prev != stop) prev.Next = stop;
            stop.Group.End = m.End;
            stops[m] = ends[Key(m.End)] = stop;
        }
    }

    internal static Annotation Resolve(Annotation a, Project project, double time, EditedPointer motion, CameraPose camera)
    {
        if (a.Glass.Follow && motion.Follow(project, time, 1.65f) is { } point)
        {
            var center = camera.Frame.Map(camera.Crop, point);
            a = a with { X = Math.Clamp(center.X, camera.Frame.Left, camera.Frame.Right),
                         Y = Math.Clamp(center.Y, camera.Frame.Top, camera.Frame.Bottom) };
        }
        return a with { Height = a.Width * (float)project.Aspect };
    }

    internal LoupePose At(Annotation a, Project project, double time, EditedPointer motion,
        CameraPose camera, int width, int height)
    {
        LoupePose StopAt(Annotation mark)
        {
            var resolved = Resolve(mark, project, time, motion, camera);
            var center = camera.ToScreen(new(resolved.X, resolved.Y));
            var glass = mark.Glass;
            return new(new(center.X * width, center.Y * height), .5f * mark.Width * width * camera.Scale,
                glass.Zoom, glass.Refraction, glass.Shadow, 1);
        }
        if (!a.Animate) return StopAt(a);
        Index(project.Annotations);
        var current = stops[a];
        // The shutter can sample across a cut. Only the ends of the whole
        // connected group limit the motion of the lens.
        time = Math.Clamp(time, current.Group.Start, current.Group.End);
        while (time < current.Mark.Start && current.Previous != null) current = current.Previous;
        while (current.Next != null && time >= current.Next.Mark.Start) current = current.Next;
        // Evaluate each outstanding glide at its own age. A later move
        // consumes part of the weight, leaving the rest for earlier motion.
        LoupePose target = default;
        float covered = 0;
        for (var step = current; step != null && covered < 1; step = step.Previous)
        {
            float progress = step.Previous == null ? 1 :
                Position(time - step.Mark.Start, step.Previous.Mark, step.Mark, project.Aspect);
            float weight = (1 - covered) * progress;
            if (weight <= 0) continue;
            var point = StopAt(step.Mark);
            target = covered == 0 ? point : LoupePose.Glide(point, target, covered / (covered + weight));
            covered += weight;
        }
        // Fade optical power without collapsing the lens. On short groups the two
        // envelopes overlap smoothly instead of reversing at a sharp cusp.
        double release = Math.Min(Settle, (current.Group.End - current.Group.Start) * .5);
        double remaining = current.Group.End - time;
        float amount = Power(time - current.Group.Start, target.Zoom);
        if (release > 0 && remaining < release)
            amount *= 1 - Power(Settle * (1 - remaining / release), target.Zoom);
        return target with
        {
            Radius = target.Radius * BreathingScale(current, time, amount),
            Zoom = float.Lerp(1, target.Zoom, amount),
            Bend = target.Bend * amount, Shadow = target.Shadow * amount, Amount = amount
        };
    }
}
