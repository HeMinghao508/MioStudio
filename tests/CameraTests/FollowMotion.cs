using MioStudio.Core;
using MioStudio.Rendering;
using SkiaSharp;

internal static class FollowMotion
{
    internal static void Run(Project basis, Action<bool, string> check)
    {
        var camera = new Camera();
        CameraPose At(Project p, double time) => camera.At(p, time, p.Width, p.Height);
        SKPoint Center(Project p, double time) => At(p, time).ToScene(new(.5f, .5f));
        var locked = basis with { Zooms = [new(0, 9, 2)] };
        Project Track(params PointerSample[] samples) => locked with { Pointer = new(samples, [], []) };

        // A later double click at the opposite edge used to pull the opening
        // zoom across the screen while the follow filter was still settling.
        var entry = basis with
        {
            Camera = new(SafeArea: .32f, Motion: MotionMode.Responsive)
                { Tuning = new(true, Tracking: .5f) },
            Pointer = new([new(1.95, .12f, .82f), new(2.03, .1f, .84f), new(2.48, .1f, .84f),
                new(3.2, .1f, .84f), new(3.6, .1f, .1f), new(4.1, .1f, .1f)],
                [new(2.5, .1f, .84f), new(4.6, .1f, .1f), new(4.75, .1f, .1f)], []),
            Zooms = [new(2, 6, 1.5f, .1f, .1f)]
        };
        var direct = entry with { Zooms = [entry.Zooms[0] with { Y = .84f, Follow = false }] };
        var generated = entry with { Zooms = Camera.Suggest(entry) };
        for (int frame = 0; frame <= 70; frame++)
        {
            double time = 2 + frame / 60d;
            var expected = At(direct, time);
            check(At(entry, time) == expected, "Saved auto zoom bent toward a later click on entry");
            check(At(generated, time) == expected, "Generated auto zoom bent toward a later click on entry");
        }
        check(generated.Zooms is [{ X: .1f, Y: .84f }] && Center(entry, 4.12).Y < .39f,
            "The first press should anchor the zoom and allow later pans");
        var jumpCut = entry with { Clips = [new(0, 2.1), new(2.45, 10)], Pointer = entry.Pointer with { Samples = [] } };
        check(At(jumpCut, 2.08) == At(entry with { Pointer = PointerTrack.Empty }, 2.08),
            "An opening press affected the preceding cut");
        var firstFrame = entry with { Pointer = new([], [new(2, .1f, .84f), new(2.36, .2f, .45f)], []) };
        check(At(firstFrame, 2.25) == At(direct, 2.25), "The next press displaced a first-frame click");
        var hidden = entry with { Pointer = entry.Pointer with { Samples = [new(2.15, .1f, .1f, "hidden")] } };
        check(At(hidden, 2.1) == At(entry with { Pointer = PointerTrack.Empty }, 2.1),
            "An opening press jumped a hidden interval");
        var croppedOut = entry with { Scene = entry.Scene with { CropLeft = .2f } };
        check(ZoomSuggestions.CanSuggest(entry) && !ZoomSuggestions.CanSuggest(croppedOut) &&
            !ZoomSuggestions.CanSuggest(entry with { Clips = [new(1, 2.75)] }) &&
            !ZoomSuggestions.CanSuggest(entry with { Clips = [new(0, 2.5)] }),
            "The zoom hint must respect cropping, short takes and the exclusive out point");

        // A menu stroke first leaves through the right edge, then turns down.
        // Measure the center of the rendered frame rather than planner events.
        var stroke = Track(Enumerable.Range(0, 31).Select(i =>
            new PointerSample(3 + i / 120d, .63f + .008f * Math.Min(15, i),
                .5f + .015f * Math.Max(0, i - 15))).ToArray());
        var split = stroke with { Clips = [new(0, 3.125), new(3.125, 10)] };
        var retimed = stroke with
        {
            SourceDuration = 20, Clips = [new(0, 20, 2)],
            Pointer = new(stroke.Pointer.Samples.Select(s => s with { Time = s.Time * 2 }).ToArray(), [], [])
        };
        double skew = 0;
        for (int frame = 0; frame <= 60; frame++)
        {
            double time = 3 + frame / 60d;
            var center = Center(stroke, time);
            double x = (center.X - .5) / .25, y = (center.Y - .5) / .225;
            skew = Math.Max(skew, Math.Abs(x - y));
            check(At(split, time) == At(stroke, time) && At(stroke, time) == At(retimed, time),
                "A source split or speed edit changed the same gesture on the edit clock");
        }
        check(skew < .001 && Center(stroke, 4).Y > .724f, "Turn became two independent pans");
        // Normalized horizontal travel from a stationary menu label during
        // the second 60 Hz reference pan. Allow two pixels of tracking error.
        (int Frame, int Distance)[] readings =
            [(0, 0), (3, 11), (6, 42), (9, 82), (12, 112), (15, 131), (18, 142), (24, 153), (30, 158)];
        double residual = readings.Max(r => Math.Abs((Center(stroke, 3 + r.Frame / 60d).X - .5) * 640 - r.Distance));
        check(residual < 2, $"Pan timing differs by {residual:F3} reference pixels");
        Console.WriteLine($"Menu pan: peak axis difference {skew:P3}, peak residual {residual:F2} of 160 px");

        // Match both full-resolution pans with the actual Fast preset. The
        // vertical movement exits the resting zone first in both cases.
        var menu = Track(new(3, .48f, .34f), new(5, .565f, .53f)).WithMotion(MotionMode.Fast);
        (double Milliseconds, double First, double Second)[] vertical =
            [(50, 24, 25.6), (100, 90.3, 104.4), (150, 173.3, 204.5),
             (200, 238.8, 280.1), (300, 300.8, 356.0), (400, 324.8, 385.4)];
        foreach (var (ms, first, second) in vertical)
        {
            double a = (.5 - Center(menu, 3 + ms / 1000).Y) / .16;
            double b = (Center(menu, 5 + ms / 1000).Y - .34) / .19;
            check(Math.Abs(a * 339.82 - first) < 3 && Math.Abs(b * 403.08 - second) < 3,
                $"Fast follow timing diverged from the two menu motions at {ms} ms");
        }
        var faster = menu with { Camera = menu.Camera with { Tuning = new(true, Tracking: 2) } };
        check((Center(faster, 3.075) - Center(menu, 3.15)).Length < .00001,
            "Fast follow ignored the user speed multiplier");

        var diagonal = Track(new(2.9, .61f, .6f), new(3, .68f, .58f), new(3.7, .69f, .59f));
        check(At(diagonal, 2.99) == At(locked, 2.99) &&
            (Center(diagonal, 5) - new SKPoint(.68f, .58f)).Length < .00001,
            "A minor axis was lost or a settled shot drifted inside its resting zone");
        var edge = Track(new(3, .99f, .5f), new(4, .98f, .53f));
        check(Center(edge, 5) == new SKPoint(.75f, .5f), "Outward edge movement disturbed the other axis");
        var held = Track(new(3, .72f, .5f), new(3.08, .2f, .2f, "hidden"), new(3.15, .72f, .7f));
        check(Center(held, 3.12).Y == .5f, "A gesture crossed a hidden interval");

        var backwards = Track(new(3, .66f, .52f), new(3.1, .5f, .5f));
        check(At(backwards, 3.17) == At(locked, 3.17), "An immediate hover reversal kicked the camera");
        var action = locked with
        {
            Zooms = [new(0, 9, 4, .125f, .125f)],
            Pointer = new([new(3.76, .72f, .8f), new(4.002, .05f, .1f)], [new(4, .95f, .93f)], [])
        };
        var arrival = At(action, 4);
        check(SKRect.Create(1, 1).Contains(arrival.ToScreen(new(.95f, .93f))), "Remote click lost on reversal");
        var cut = action with { Clips = [new(0, 3.6), new(3.99, 10)] };
        check(At(cut, 3.59) == At(action with { Pointer = PointerTrack.Empty }, 3.59),
            "A click beyond a cut moved the previous shot");

        var drag = locked with
        {
            Zooms = [new(0, 9, 4, .125f, .5f)],
            Pointer = new(Enumerable.Range(0, 241)
                .Select(i => new PointerSample(2 + i / 120d, .12f + .35f * i / 120f, .5f)).ToArray(), [], [])
        };
        var last = Center(drag, 3);
        for (int frame = 1; frame <= 36; frame++)
        {
            var center = Center(drag, 3 + frame / 60d);
            check(center.X > last.X && Math.Abs(center.X - (.47 + frame * .35 / 60)) < .004,
                "A steady drag stopped, led the cursor or fell behind");
            last = center;
        }

        var cropped = stroke with { Scene = basis.Scene with { CropLeft = .1f, CropRight = .1f } };
        var manual = stroke with { Zooms = [stroke.Zooms[0] with { Follow = false }] };
        foreach (double time in new[] { 3.09, 4.2, 2.98, 3.71, 3.12 })
        {
            var pose = At(stroke, time);
            check(At(manual, time) == At(locked, time) &&
                At(cropped, time) == new Camera().At(cropped, time, basis.Width, basis.Height) &&
                At(stroke, time) == pose, "A seek or crop change corrupted an earlier follow plan");
        }
    }
}
