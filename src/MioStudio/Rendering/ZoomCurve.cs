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
    private readonly ZoomResponse response;
    internal static float Progress(CameraStyle style, double phase) => ZoomResponse.For(style).At(phase);
    private const int Home = -1;

    internal ZoomCurve(Project project)
    {
        Lenses = Resolve(project.Zooms, project.Camera.Connect);
        var camera = project.Camera;
        response = ZoomResponse.For(camera);
        if (Lenses.Length == 0) { moves = []; return; }
        var plan = new List<Move>(Lenses.Length * 2);

        void Add(double start, double seconds, int target)
        {
            // Order the start and finish times even during a spring rebound.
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
        double midpoint = response.HalfTime;
        double left = 0;
        for (int first = 0; first < Lenses.Length;)
        {
            int last = first;
            while (project.Camera.Connect && last + 1 < Lenses.Length &&
                   Lenses[last + 1].Start - Lenses[last].End <= camera.ConnectionGap)
                last++;

            var head = Lenses[first];
            var tail = Lenses[last];
            double right = last + 1 == Lenses.Length ? double.PositiveInfinity : (tail.End + Lenses[last + 1].Start) * .5;
            double enter = head.TimingFor(camera).In;
            double leave = tail.TimingFor(camera).Out;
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
                double travel = Math.Max(a.TimingFor(camera).Out, b.TimingFor(camera).In);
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
            while (index >= 0)
            {
                var m = curve.moves[index--];
                // A partially completed move can overshoot. Its predecessor
                // still carries the difference until the response has settled.
                bool settled = time >= m.End;
                float progress = settled ? 1 : curve.response.At((time - m.Start) / (m.End - m.Start));
                if (settled) index = -1;
                lens = m.Target;
                weight = progress - covered;
                covered = progress;
                if (lens != Home && weight != 0) return true;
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
        return Math.Clamp(result, 0, inset ? 1 : 9);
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
