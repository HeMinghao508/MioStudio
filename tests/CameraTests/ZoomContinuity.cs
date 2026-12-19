using MioStudio.Core;
using MioStudio.Rendering;

internal static class ZoomContinuity
{
    // Measure the actual 10%, 50% and 90% crossings, independently of how
    // the planner chooses to place a move around a short layer.
    private static double Crossing(ZoomCurve signal, double lo, double hi, double level, bool entering)
    {
        for (int n = 0; n < 32; n++)
        {
            double t = (lo + hi) * .5;
            if ((signal.At(t) < 1 + level) == entering) lo = t;
            else hi = t;
        }
        return hi;
    }

    internal static void Run(Project stage, Action<bool, string> check)
    {
        foreach (var mode in Enum.GetValues<MotionMode>())
        {
            var basis = stage.WithMotion(mode);
            ZoomCurve Plan(ZoomClip z) => new(basis with { Zooms = [z] });
            var normal = new ZoomClip(3, 9, 2, Follow: false);
            foreach (var full in new[] { normal, normal.WithTiming(true, 1.75, mode).WithTiming(false, 1.25, mode) })
            {
                var reference = Plan(full);
                var timing = full.TimingFor(mode);
                foreach (double length in new[] { .05, .3, .5, 1.2, 2, 3.4 })
                {
                    var shortLens = full with { End = full.Start + length };
                    var shot = Plan(shortLens);
                    check(shortLens.TimingFor(mode) == timing, "Trimming changed the preset or a saved duration");
                    // Locate the maximum even when there is no plateau.
                    double a = 2, b = 8;
                    for (int i = 0; i < 40; i++)
                    {
                        double step = (b - a) / 3;
                        if (shot.At(a + step) < shot.At(b - step)) a += step;
                        else b -= step;
                    }
                    check(shot.At(b) > 1.9999, "An isolated short shot failed to reach its requested scale");
                    foreach (bool up in new[] { true, false })
                    {
                        double Delta(double level) =>
                            Crossing(shot, up ? 0 : b, up ? b : 12, level, up) -
                            Crossing(reference, up ? 0 : 6, up ? 6 : 12, level, up);
                        double shift = Delta(.5);
                        check(Math.Abs(Delta(.1) - shift) < .00001 && Math.Abs(Delta(.9) - shift) < .00001,
                            $"{mode} {(up ? "entrance" : "exit")} accelerated at {length}s");
                    }
                }
            }

            var head = normal with { Start = 0, End = .1 };
            var tail = normal with { Start = 9.9, End = 10 };
            check(Plan(head).At(0) == 1 && Plan(head).At(.1) < 1.5, "First-frame rush");
            check(Plan(tail).At(9.99) > 1.1 && Plan(tail).At(10) >= Plan(tail).At(9.99),
                "Last-frame rush or premature release");

            // A constant 2x lens makes horizontal displacement exactly the
            // movement fraction. The same tests cover the inset's compact state.
            var left = new ZoomClip(0, 3, 2, .25f, .5f, false);
            var right = new ZoomClip(3, 7, 2, .75f, .5f, false);
            const double dt = 1d / 240;
            var camera = new Camera();
            float X(double t) => -camera.Evaluate(t).Offset.X;
            double? speed = null;
            foreach (double gap in new[] { 0, .01, .08, .4, 1.35 })
            foreach (double length in new[] { .07, .5, 3 })
            {
                double cut = left.End + gap * .5;
                var next = right with { Start = 3 + gap, End = 3 + gap + length };
                var p = basis with { Zooms = [left, next] };
                camera.At(p, cut, 1920, 1080);
                check(Math.Abs(X(cut) - .5) < .0001, "Pan missed the middle of a connected gap");
                double incoming = (X(cut) - X(cut - dt)) / dt;
                double outgoing = (X(cut + dt) - X(cut)) / dt;
                speed ??= incoming;
                check(incoming > .3 && Math.Abs(incoming - speed.Value) < .001 &&
                    Math.Abs(incoming - outgoing) < incoming * .09, $"{mode} paused or accelerated across {gap}s");
                for (int frame = -10; frame <= 10; frame++)
                {
                    double t = cut + frame * dt;
                    check(X(t) > X(t - dt) && camera.Evaluate(t).Scale == 2 && camera.WebcamProgress(t) == 1,
                        "Stationary frame, zoom dip or webcam pulse during a pan");
                }
            }

            var middle = left with { Start = 3, End = 3.09, X = .5f };
            var chain = basis with { Zooms = [left, middle, right with { Start = middle.End }] };
            camera.At(chain, 0, 1920, 1080);
            var samples = Enumerable.Range(0, 120).Select(i => camera.Evaluate(2.8 + i * dt)).ToArray();
            for (int i = 1; i < samples.Length; i++)
            {
                double t = 2.8 + i * dt;
                double travel = samples[i - 1].Offset.X - samples[i].Offset.X;
                check(travel is >= -.000001 and < .03 && (t < 2.96 || t > 3.14 || travel > .00001),
                    "Three-way handoff stalled, jumped or reversed");
                check(camera.Evaluate(2.8 + (119 - i) * dt) == samples[119 - i], "Seeking changed camera history");
            }
            Console.WriteLine($"{mode}: fixed zoom timing and pan velocity across five gaps, three lengths ({speed:F3}/s)");
        }
    }
}
