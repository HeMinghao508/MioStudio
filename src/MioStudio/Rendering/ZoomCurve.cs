using MioStudio.Core;

namespace MioStudio.Rendering;

// Each target has a step response on the edit clock. During a handoff the
// earlier response keeps running. Taking differences of successive responses
// also works for three or more moves in flight, without restarting at rest.
internal sealed class ZoomCurve
{
    private readonly record struct Move(double Start, double End, int Target);
    private readonly Move[] moves;
    internal readonly ZoomClip[] Lenses;
    private readonly float[] shape;
    private static readonly float[][] Shapes = Enum.GetValues<MotionMode>().Select(BuildShape).ToArray();
    internal const double ConnectionGap = 1.35;
    private const int Home = -1;

    internal ZoomCurve(Project project)
    {
        Lenses = Resolve(project.Zooms, project.Camera.Connect);
        var mode = project.Camera.Motion;
        shape = Shapes[(int)mode];
        if (Lenses.Length == 0) { moves = []; return; }
        var plan = new List<Move>(Lenses.Length * 2);

        void Add(double start, double seconds, int target)
        {
            // Ordered start AND end times make every weight nonnegative.
            // Only overlapping moves with conflicting manual timings need
            // extra settling room. Never shorten a response to fit.
            double end = start + seconds;
            if (plan.Count > 0)
            {
                var previous = plan[^1];
                start = Math.Max(start, previous.Start);
                end = Math.Max(start + seconds, previous.End);
            }
            plan.Add(new(start, end, target));
        }

        // Position the middle of a pan at the cut, accounting for how early
        // in the move the selected response reaches half its travel.
        int half = Array.BinarySearch(shape, .5f);
        if (half < 0) half = ~half;
        double midpoint = (half - 1 + (.5 - shape[half - 1]) / (shape[half] - shape[half - 1])) / (shape.Length - 1);
        double left = 0;
        for (int first = 0; first < Lenses.Length;)
        {
            int last = first;
            while (project.Camera.Connect && last + 1 < Lenses.Length &&
                   Lenses[last + 1].Start - Lenses[last].End <= ConnectionGap)
                last++;

            var head = Lenses[first];
            var tail = Lenses[last];
            double right = last + 1 == Lenses.Length ? double.PositiveInfinity : (tail.End + Lenses[last + 1].Start) * .5;
            double enter = head.TimingFor(mode).In;
            double leave = tail.TimingFor(mode).Out;
            // Preserve existing holds on long shots. Borrow a modest lead and
            // put the remaining settle after a short shot. At the very end
            // of the video let playback cut the motion at its natural pose.
            double missing = Math.Max(0, enter + (first == last ? leave : 0) - (head.End - head.Start));
            double lead = Math.Min(enter * .25, missing * .5);
            Add(Math.Max(left, head.Start - lead), enter, first);

            for (int i = first + 1; i <= last; i++)
            {
                var a = Lenses[i - 1];
                var b = Lenses[i];
                double travel = Math.Max(a.TimingFor(mode).Out, b.TimingFor(mode).In);
                double seam = (a.End + b.Start) * .5;
                Add(Math.Max((a.Start + a.End) * .5, seam - midpoint * travel), travel, i);
            }

            double release = Math.Max(tail.End - leave, plan[^1].End);
            // If disconnected shots leave no room, let the next move take
            // over the running response instead of fitting a fast pulse.
            Add(Math.Min(release, right), leave, Home);
            left = right;
            first = last + 1;
        }
        moves = [.. plan];
    }

    // Walk just the responses still contributing at this time. Neither the
    // preview's last frame nor its seek order can affect a shutter sample.
    internal struct Weights
    {
        private readonly ZoomCurve curve;
        private readonly double time;
        private int index;
        private float covered;

        internal Weights(ZoomCurve curve, double time)
        {
            this.curve = curve;
            this.time = time;
            index = PointerMotion.LastAt(curve.moves, time, static m => m.Start);
        }

        internal bool Next(out int lens, out float weight)
        {
            while (index >= 0 && covered < 1)
            {
                var m = curve.moves[index--];
                float progress = time >= m.End ? 1 : curve.Sample((time - m.Start) / (m.End - m.Start));
                lens = m.Target;
                weight = progress - covered;
                covered = progress;
                if (lens != Home && weight > 0) return true;
            }
            lens = Home;
            weight = 0;
            return false;
        }
    }

    internal Weights AtTime(double time) => new(this, time);
    internal float At(double time) => 1 + Magnification(time, false);
    internal float WebcamProgress(double time) => Magnification(time, true);

    private float Magnification(double time, bool inset)
    {
        var weights = AtTime(time);
        float result = 0;
        while (weights.Next(out int index, out float weight))
        {
            float gain = Math.Clamp(Lenses[index].Scale - 1, 0, 9);
            result += (inset ? Math.Min(1, gain * 4) : gain) * weight;
        }
        return result;
    }

    private float Sample(double phase)
    {
        double u = Math.Clamp(phase, 0, 1) * (shape.Length - 1);
        int j = Math.Min((int)u, shape.Length - 2);
        return float.Lerp(shape[j], shape[j + 1], (float)(u - j));
    }

    // Fit to three measured transitions. A short power ramp reaches unit
    // clock speed with continuous velocity, then distance decays exponentially.
    // Table construction is the only place we evaluate powers and exponentials.
    private static float[] BuildFastShape(int n)
    {
        const double knee = .1444, power = 2.13, decay = 9.65;
        const double lag = knee * (1 - 1 / power);
        double extent = 1 - Math.Exp(-decay * (1 - lag));
        var values = new float[n + 1];
        for (int i = 0; i <= n; i++)
        {
            double t = (double)i / n;
            double clock = t < knee ? knee / power * Math.Pow(t / knee, power) : t - lag;
            values[i] = (float)((1 - Math.Exp(-decay * clock)) / extent);
        }
        return values;
    }

    // Integrate the damped lens once and normalize the settling tail.
    private static float[] BuildShape(MotionMode mode)
    {
        const int n = 2048;
        if (mode == MotionMode.Fast) return BuildFastShape(n);
        const double dt = 1.522575 / n;
        double position = 0, velocity = 0;
        float[] curve = new float[n + 1];
        for (int i = 1; i <= n; i++)
        {
            double lo = 0, hi = 1;
            for (int k = 0; k < 20; k++)
            {
                double t = (lo + hi) * .5;
                if (t * (.48 + t * (-.06 + t * .58)) < (i - .5) / n) lo = t;
                else hi = t;
            }
            double delta = 1 - (lo + hi) / 2;
            double goal = 1 - delta * delta * delta;
            double a = 100 * (goal - position) - 21 * velocity;
            double midVelocity = velocity + .5 * dt * a;
            double midPosition = position + .5 * dt * velocity;
            position += dt * midVelocity;
            velocity += dt * (100 * (goal - midPosition) - 21 * midVelocity);
            curve[i] = (float)position;
        }
        for (int i = 0; i <= n; i++)
        {
            float u = (float)i / n;
            float baseValue = curve[i] / curve[n];
            // Legacy Smooth distributes travel over the hold approach. Responsive
            // front-loads travel while retaining zero initial velocity.
            curve[i] = mode switch
            {
                MotionMode.LegacySmooth => float.Lerp(baseValue, u * u * (3 - 2 * u), .68f),
                MotionMode.Responsive => baseValue * (1 + .52f * (1 - baseValue)),
                _ => baseValue
            };
        }
        return curve;
    }

    // A later edit temporarily takes precedence if a user drags it into another
    // lens. Restore the underlying one on exit.
    private static ZoomClip[] Resolve(ZoomClip[] lenses, bool connect)
    {
        var events = new List<(double Time, bool Enter, int Id)>();
        var ordered = lenses.Where(lens => lens.End > lens.Start).OrderBy(lens => lens.Start).ToArray();
        for (int i = 0; i < ordered.Length; i++)
        {
            events.Add((ordered[i].Start, true, i));
            events.Add((ordered[i].End, false, i));
        }
        events.Sort();
        var active = new SortedSet<int>();
        var result = new List<ZoomClip>();
        double previous = 0;
        int lastId = -1;
        foreach (var (time, enter, id) in events)
        {
            if (time > previous && active.Count > 0)
            {
                var lens = ordered[active.Max] with { Start = previous, End = time };
                // A plain split has no new target and should not restart
                // the follow tracker or move either end of the shot.
                if (result.Count > 0 && result[^1].End == previous &&
                    (lastId == active.Max || connect && result[^1] == (lens with { Start = result[^1].Start, End = previous })))
                    result[^1] = result[^1] with { End = time };
                else result.Add(lens);
                lastId = active.Max;
            }
            if (enter) active.Add(id);
            else active.Remove(id);
            previous = time;
        }
        return [.. result];
    }
}
