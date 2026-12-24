using MioStudio.Core;
using MioStudio.Rendering;

internal static class TunedMotion
{
    internal static void Run(Project basis, Action<bool, string> check)
    {
        var camera = new Camera();
        CameraPose Pose(Project p, double t) => camera.At(p, t, basis.Width, basis.Height);
        static Project Apply(Project p, CameraTuning tuning) => p with { Camera = p.Camera with { Tuning = tuning } };
        var follow = basis with
        {
            Zooms = [new(0, 9, 2)],
            Pointer = new([new(3, .6f, .55f)], [], [])
        };
        var detail = new CameraTuning(true, Tracking: 1.75f, SafeArea: .25f);
        var narrow = Apply(follow, detail);
        var delayed = Apply(follow, detail with { Tracking = .5f });
        var wide = Apply(follow, detail with { SafeArea = .8f });
        var standard = Pose(follow, 3.16);
        var active = Pose(narrow, 3.16);
        var slow = Pose(delayed, 3.16);
        check(standard == Pose(wide, 3.16) && active.Offset.X < slow.Offset.X && slow.Offset.X < standard.Offset.X &&
            active.Offset.Y < slow.Offset.Y && slow.Offset.Y < standard.Offset.Y, "Tracking and safe-area controls");
        foreach (double time in new[] { .2, 3.16, 7, 3.09, 3, 8.79 })
        {
            var original = Pose(follow, time);
            var changed = Pose(narrow, time);
            check(Pose(Apply(follow, detail with { Enabled = false }), time) == original &&
                Pose(Apply(follow, new(true)), time) == original && Pose(narrow, time) == changed,
                "Neutral tuning, disabled override or restored snapshot moved the camera");
        }

        var fast = basis.WithMotion(MotionMode.Fast) with { Zooms = [new(1, 8, 2, Follow: false)] };
        var adjusted = Apply(fast, new(true, EnterScale: .5, ExitScale: 2, Bias: .6f));
        var pinned = adjusted with { Zooms = [fast.Zooms[0].WithTiming(true, 1, fast.Camera)] };
        for (int i = 0; i <= 32; ++i)
        {
            double phase = i / 32d;
            float shown = ZoomCurve.Progress(adjusted.Camera, phase);
            float entering = Pose(adjusted, 1 + phase * .5).Scale;
            check(entering == 1 + shown && camera.WebcamProgress(1 + phase * .5) == shown &&
                Math.Abs(Pose(adjusted, 6 + phase * 2).Scale - (2 - shown)) < .000001,
                "Entry, exit and webcam response disagree with the curve preview");
            check(Pose(pinned, 1 + phase).Scale == entering &&
                Math.Abs(Pose(pinned, 7 + phase).Scale - (2 - shown)) < .000001, "Explicit timings were stretched");
        }

        foreach (var mode in Enum.GetValues<MotionMode>())
        {
            var original = basis.WithMotion(mode) with { Zooms = [new(0, 3, 2), new(5, 9, 3)] };
            float Probe(CameraSpring model) =>
                ZoomCurve.Progress(Apply(original, new(true) { Spring = model }).Camera, .1);
            var normal = Probe(new());
            check(Probe(new(Mass: 2)) < normal && Probe(new(Stiffness: 200)) > normal && Probe(new(Damping: 42)) < normal,
                $"Unresponsive spring control for {mode}");
            foreach (float bias in new[] { -CameraTuning.MaxBias, CameraTuning.MaxBias })
            {
                var settings = new CameraTuning(true, Bias: bias, ConnectionGap: 2);
                var joined = Apply(original, settings);
                var previous = 0f;
                for (int i = 0; i <= 256; i++)
                {
                    double phase = i / 256d;
                    float initial = ZoomCurve.Progress(original.Camera, phase);
                    float shaped = ZoomCurve.Progress(joined.Camera, phase);
                    var expected = initial + bias * initial * (1 - initial);
                    check(shaped >= previous && shaped <= 1 && Math.Abs(shaped - expected) < .000001,
                        $"Bias changed endpoints or reversed {mode}");
                    previous = shaped;
                }
                var ringing = Apply(original, settings with { Spring = new(1.5, 180, 8) });
                foreach (var p in new[] { joined, ringing })
                {
                    var middle = Pose(p, 4);
                    check(Math.Abs(middle.Scale - 2.5) < .00001 && Pose(p, 3.99).Scale < middle.Scale &&
                        Pose(p, 4.01).Scale > middle.Scale && Pose(p, 4) == middle,
                        $"Handoff missed the first rising half-crossing for {mode}");
                }
                check(Pose(original, 4).Scale == 1 &&
                    Pose(joined with { Camera = joined.Camera with { Connect = false } }, 4).Scale == 1,
                    "A custom gap bypassed the connection switch or altered another snapshot");
            }
        }

        var corner = basis with { Zooms = [new(1, 8, 2, .75f, .25f, false, 1, 1)] };
        bool rebound = false;
        foreach (double m in new[] { CameraSpring.MinMass, CameraSpring.MaxMass })
        foreach (double k in new[] { CameraSpring.MinStiffness, CameraSpring.MaxStiffness })
        foreach (double d in new[] { CameraSpring.MinDamping, CameraSpring.MaxDamping })
        {
            var tuning = new CameraTuning(true) { Spring = new(m, k, d) };
            var p = Apply(corner, tuning);
            var saved = Pose(p, 1.25);
            check(ZoomCurve.Progress(p.Camera, 0) == 0 && ZoomCurve.Progress(p.Camera, 1) == 1,
                "An extreme spring changed its endpoints");
            foreach (var start in new[] { 1, 7 })
            for (int i = 0; i <= 128; i++)
            {
                double u = i / 128d;
                var frame = Pose(p, start + u);
                float response = ZoomCurve.Progress(p.Camera, u);
                rebound |= d == CameraSpring.MinDamping && response > 1.001f;
                float expected = Math.Clamp(start == 1 ? 1 + response : 2 - response, 1, 10);
                var min = frame.ToScreen(default);
                var max = frame.ToScreen(new(1, 1));
                check(Math.Abs(frame.Scale - expected) < .000001 && camera.WebcamProgress(start + u) is >= 0 and <= 1 &&
                    min.X <= .00001 && min.Y <= .00001 && max.X >= .99999 && max.Y >= .99999,
                    "A rebound uncovered the canvas or diverged from the curve");
            }
            check(Pose(Apply(corner, tuning with { Enabled = false }), 1.25) == Pose(corner, 1.25) &&
                saved == Pose(p, 1.25), "Spring state leaked into another project");
        }
        check(rebound, "Low damping failed to overshoot");
    }
}
