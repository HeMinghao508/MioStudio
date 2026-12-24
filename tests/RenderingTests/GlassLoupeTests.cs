using MioStudio.Core;
using MioStudio.Rendering;
using SkiaSharp;

internal static class GlassLoupeTests
{
    private static void Require(bool result, string message)
    {
        if (!result) throw new InvalidOperationException(message);
    }

    private static void CheckParallelPixels(Project source)
    {
        const int w = 483, h = 317;
        var project = source with
        {
            Width = w, Height = h, Camera = new(Blur: 2),
            Annotations = [
                new(0, 3, "loupe", X: .11f, Y: .15f, Width: .63f) { Loupe = new(3) },
                new(3, 8, "loupe", X: .91f, Y: .86f, Width: .79f) { Loupe = new(4) }
            ]
        };
        using var serial = new GlassLoupe(false);
        using var parallel = new GlassLoupe();
        using var a = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var b = new SKBitmap(a.Info);
        using var left = new SKCanvas(a);
        using var right = new SKCanvas(b);
        using var pen = new SKPaint { IsAntialias = true, StrokeWidth = 2.5f };
        var camera = new Camera();
        var motion = new EditedPointer();
        var track = new LoupeTrack();
        // Two opposite clipped corners, fast and slow exposure, then an out-of-order seek.
        foreach (double time in new[] { 1.5, 3.1, 3.28, 5.5, 3.1 })
        {
            var pose = camera.At(project, time, w, h);
            var mark = project.Annotations[time < 3 ? 0 : 1];
            var center = track.At(mark, project, time, motion, pose, w, h).Center;
            void Draw(GlassLoupe lens, SKCanvas canvas, SKBitmap output)
            {
                canvas.Clear(SKColors.DarkSlateBlue);
                pen.Color = SKColors.Gold;
                for (int x = -h; x < w; x += 13) canvas.DrawLine(x, 0, x + h, h, pen);
                lens.Draw(canvas, output, null, project, project.Annotations, time, motion, pose);
            }
            void Cursor(GlassLoupe lens, SKCanvas canvas, SKBitmap output)
            {
                var layer = lens.CursorLayer(canvas);
                Require(layer != canvas, "Expected an isolated cursor layer inside the visible loupe");
                pen.Color = new SKColor(23, 224, 181, 137);
                layer.DrawCircle(center, 18.5f, pen);
                pen.Color = new SKColor(246, 57, 123, 96);
                layer.DrawLine(0, 0, w, h, pen);
                lens.FinishCursor(canvas, output);
            }
            Draw(serial, left, a);
            Draw(parallel, right, b);
            Require(a.GetPixelSpan().SequenceEqual(b.GetPixelSpan()), $"Parallel glass pixel mismatch at {time}");
            Cursor(serial, left, a);
            Cursor(parallel, right, b);
            Require(a.GetPixelSpan().SequenceEqual(b.GetPixelSpan()), $"Parallel glass cursor mismatch at {time}");
        }
    }

    internal static void Run()
    {
        const int w = 640, h = 360;
        var project = new Project
        {
            Source = "grid", SourceDuration = 8, Clips = [new(0, 8)], Width = w, Height = h, Fps = 60,
            Scene = new() { Padding = 0, Radius = 0 }, Cursor = new() { Visible = false }
        };
        CheckParallelPixels(project);
        using var chart = new SKBitmap(w, h);
        chart.Erase(SKColors.DarkSlateBlue);
        using (var c = new SKCanvas(chart))
        using (var paint = new SKPaint { Color = SKColors.White })
        {
            for (int x = 0; x < w; x += 12) c.DrawRect(x, 0, 2, h, paint);
            paint.Color = SKColors.Red;
            c.DrawRect(352, 96, 8, 164, paint);
        }

        using var display = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var opaque = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var screen = new SKCanvas(display);
        using var file = new SKCanvas(opaque);
        using var live = new SceneRenderer();
        using var export = new SceneRenderer();
        byte[] Render(Project p, double t)
        {
            live.Draw(screen, chart, display, p, t, preview: true);
            export.Draw(file, chart, opaque, p, t);
            Require(screen.SaveCount == 1 && file.SaveCount == 1, "Unbalanced glass clipping");
            Require(display.GetPixelSpan().SequenceEqual(opaque.GetPixelSpan()), $"Glass preview/export mismatch at {t}");
            return display.GetPixelSpan().ToArray();
        }

        var first = new Annotation(1, 4, "loupe", Width: .5f);
        var single = project with { Annotations = [first] };
        byte[] original = Render(project, 0);
        byte[] steady = Render(single, 2);
        Require(display.GetPixel(391, 184) == SKColors.Red && display.GetPixel(357, 184) != SKColors.Red,
            "Central marker must double its offset");
        Require(display.GetPixel(35, 166).Blue < chart.GetPixel(35, 166).Blue, "Missing soft shadow outside the lens");
        Render(single with { Annotations = [first with { Loupe = new(Shadow: 0) }] }, 2);
        Require(display.GetPixel(35, 166) == chart.GetPixel(35, 166), "Lens moved the surrounding chart");
        foreach (double time in new[] { 4, 1, .99, 5 })
            Require(Render(single, time).SequenceEqual(original), "Animation left pixels outside its interval");

        var flat = single with { Annotations = [first with { Loupe = new(Refraction: 0) }] };
        var rectilinear = Render(flat, 2);
        Require(!rectilinear.SequenceEqual(steady) && display.GetPixel(391, 184) == SKColors.Red, "Glass rim has no refraction");
        Render(single with { Annotations = [first with { Loupe = new(3) }] }, 2);
        Require(display.GetPixel(426, 184) == SKColors.Red, "Magnification slider did not change power");

        var next = new Annotation(4, 7, "loupe", X: .8f, Y: .75f, Width: .72f) { Loupe = new(3) };
        var chain = project with { Annotations = [next, first] };
        var pinned = single with { Annotations = [first with { Animate = false }] };
        var exact = Render(pinned, 2);
        Require(Render(pinned, 3).SequenceEqual(exact), "Animation disabled must keep a static lens");
        Require(Render(chain, 4).SequenceEqual(exact), "Adjacent lenses blinked on the seam");
        var middle = Render(chain, 4.25);
        var track = new LoupeTrack();
        var camera = new Camera();
        var motion = new EditedPointer();
        LoupePose At(Project p, Annotation a, double t) =>
            track.At(a, p, t, motion, camera.At(p, t, w, h), w, h);
        var held = first with { Start = 0, End = 8 };
        var hold = project with { Annotations = [held] };
        var sizes = new List<float>();
        for (int i = 60; i <= 420; i++)
        {
            var pose = At(hold, held, i / 60d);
            Require(pose.Center == new SKPoint(w / 2, h / 2) && pose.Zoom == 2 && pose.Amount == 1,
                "Breathing displaced the target or changed the optical power");
            float radius = pose.Radius / (held.Width * w / 2);
            Require(Math.Abs(radius - 1) <= .00701 && (sizes.Count == 0 || Math.Abs(radius - sizes[^1]) < .0005),
                "Lens breathing exceeded its range or jumped between frames");
            sizes.Add(radius);
        }
        Require(sizes.Min() < .9961f && sizes.Max() > 1.0039f &&
            sizes.Zip(sizes.Skip(144)).Any(pair => Math.Abs(pair.First - pair.Second) > .0005f),
            "A stationary lens must breathe without looping at a fixed period");
        int peak = sizes.IndexOf(sizes.Max()), trough = sizes.IndexOf(sizes.Min());
        double highTime = (peak + 60) / 60d, lowTime = (trough + 60) / 60d;
        var expanded = Render(hold, highTime);
        Require(!expanded.SequenceEqual(Render(hold, lowTime)) && expanded.SequenceEqual(Render(hold, highTime)),
            "Rendered glass must change on a still background and repeat exactly after a seek");
        var splitHold = hold with { Annotations = [held with { Start = 3.5 }, held with { End = 3.5 }] };
        foreach (double t in new[] { 3.5, 5.1, 3.49, 3.51, 6.2 })
        {
            var part = splitHold.Annotations[t < 3.5 ? 1 : 0];
            var pose = At(hold, held, t);
            Require(At(splitHold, part, t) == pose, "Splitting a hold restarted its breathing motion");
            var half = track.At(part, splitHold, t, motion, camera.At(splitHold, t, w / 2, h / 2), w / 2, h / 2);
            Require(half.Radius * 2 == pose.Radius, "Breathing depended on the render resolution");
        }
        Console.WriteLine($"PASS Loupe breathing on still frames, radius {sizes.Min():P3}–{sizes.Max():P3}, splits, seeks and scale");
        var far = first with { X = .18f, Y = .20f, Width = .46f, Loupe = new(3) };
        var there = next with { X = .87f, Y = .82f, Width = .50f, Loupe = new(4) };
        var traverse = project with { Annotations = [far, there] };
        var shortHop = next with { X = .61f, Y = .65f };
        var nearby = project with { Annotations = [first, shortHop] };
        // Normalized travel observed at 60 Hz across two moves of very
        // different lengths. Measurements are independent of output size.
        double[] local = [0, .017, .063, .131, .218, .321, .431, .533, .616, .686, .741, .788, .825, .856, .882, .902, .920];
        double[] distant = [0, .023, .079, .159, .252, .354, .457, .554, .639, .707, .762, .807, .843, .874, .901, .922, .938];
        double[] diameter = [0, .024, .084, .168, .264, .375, .483, .585, .673, .742, .796, .839, .874, .901, .922, .939, .952];
        foreach (bool wide in new[] { false, true })
        {
            var (p, a, b, expected) = wide ? (traverse, far, there, distant) : (nearby, first, shortHop, local);
            for (int i = 0; i < expected.Length; i++)
            {
                var pose = At(p, b, 4 + i / 60d);
                float x = (pose.Center.X / w - a.X) / (b.X - a.X);
                float y = (pose.Center.Y / h - a.Y) / (b.Y - a.Y);
                float size = (2 * pose.Radius / w - a.Width) / (b.Width - a.Width);
                Require(Math.Abs(x - expected[i]) < .007 && Math.Abs(x - y) < .0001 &&
                    Math.Abs(size - (wide ? diameter[i] : expected[i])) < .009,
                    $"Glass center and diameter at frame {i}, travel {x:F4} vs {expected[i]:F4}");
            }
        }
        Require(At(traverse, there, 4.14).Zoom is > 2.35f and < 2.7f && At(traverse, there, 4.75).Zoom == 4,
            "Long traverse should briefly widen the field before restoring the requested power");
        Require(At(nearby, shortHop, 4.25).Zoom is > 2.87f and < 2.92f, "Local adjustment lost optical power");
        Require(At(single, first, 1.11).Zoom is > 1.47f and < 1.54f &&
            At(single, first, 1.25).Zoom is > 1.86f and < 1.93f, "Glass entrance timing");
        Require(At(single, first, 3.46).Zoom is > 1.45f and < 1.54f &&
            At(single, first, 3.60).Zoom is > 1.07f and < 1.14f, "Glass release timing");
        Require(!middle.SequenceEqual(Render(chain with { Camera = new(Blur: 0) }, 4.25)), "No glass motion exposure");

        var cursor = single with
        {
            Pointer = new([new(0, .55f, .5f)], [], []),
            Cursor = new() { Style = "dot", Blur = 0, Size = 2, Shadow = false }
        };
        var pointed = Render(cursor, 2);
        bool Changed(int x) => !pointed.AsSpan((180 * w + x) * 4, 4).SequenceEqual(steady.AsSpan((180 * w + x) * 4, 4));
        Require(Changed(384) && !Changed(352), "Magnified hotspot shifted or duplicated");
        var follow = cursor with { Annotations = [first with { Loupe = new(Follow: true) }] };
        Require(!Render(follow, 2).SequenceEqual(pointed), "Pointer tracking did not move the lens");
        var protectedArea = single with { Annotations = [first, new(0, 7, "blur", X: .55f, Width: .2f, Height: .4f)] };
        Render(protectedArea, 2);
        Require(display.GetPixel(391, 184) != SKColors.Red, "Glass uncovered the protected source");

        // At half-size a 1 px source stripe disappears into the neighboring
        // pixel. At 2x inside the loupe it must return without leaking masks.
        using (var high = new SKBitmap(w * 2, h * 2))
        {
            high.Erase(SKColors.Black);
            using var pen = new SKPaint { Color = SKColors.White };
            using (var c = new SKCanvas(high)) c.DrawRect(700, 180, 1, 360, pen);
            foreach (bool mask in new[] { false, true })
            {
                var p = (mask ? protectedArea : single) with { Width = high.Width, Height = high.Height };
                live.Draw(screen, high, display, p, 2, preview: true);
                export.Draw(file, high, opaque, p, 2);
                Require(display.GetPixelSpan().SequenceEqual(opaque.GetPixelSpan()), "Full-detail glass differed in preview");
                Require(mask ? display.GetPixel(380, 180).Red < 80 : display.GetPixel(380, 180).Red > 245,
                    "Native detail or protected-area exclusion failed");
            }
        }

        // Measure a straight line at ~93% of the radius. It must curve
        // outward into the bevel, with no displacement in the flat lens.
        using (var grid = new SKBitmap(w, h))
        {
            grid.Erase(SKColors.Black);
            using var pen = new SKPaint { Color = SKColors.White };
            using (var c = new SKCanvas(grid)) c.DrawRect(391, 80, 2, 200, pen);
            var staticFlat = flat with { Annotations = [flat.Annotations[0] with { Animate = false }] };
            live.Draw(screen, grid, display, staticFlat, 2);
            Require(display.GetPixel(463, 180).Green > 220 && display.GetPixel(469, 180).Green < 20,
                "Unexpected displacement with refraction disabled");
            live.Draw(screen, grid, display, pinned, 2);
            Require(display.GetPixel(469, 180).Green > 205, "The curved rim bent the line in the wrong direction");

            // A two-pixel stroke travelling 84 px during the shutter must
            // leave one continuous streak, including on a reused smaller patch.
            using var exposure = new LoupeExposure();
            foreach (int radius in new[] { 272, 160 })
            {
                var pose = new LoupePose(new(434, 180), radius, 2, 0, 0, 1);
                using var integrated = exposure.Integrate(grid, pose, new(42, 0), 0);
                using var paint = new SKPaint { Shader = integrated };
                screen.DrawRect(320, 160, 150, 40, paint);
                for (int x = 353; x <= 430; x++)
                    Require(display.GetPixel(x, 180).Green is >= 28 and <= 42, $"Discrete exposure ghost at {x}");
                Require(display.GetPixel(340, 180).Green == 0, "The stroke leaked beyond its trajectory");
            }
        }

        var tiny = first with { End = 1.12 };
        var piece = first with { Start = tiny.End, End = 1.28 };
        var restored = first with { Start = piece.End };
        var divided = single with { Annotations = [restored, tiny, piece] };
        foreach (var stamp in new[] { 1.11, 1.12, 1.18, 1.28, 1.39, 1.56 })
            Require(Render(single, stamp).SequenceEqual(Render(divided, stamp)), "A split restarted the glass entrance");
        var joined = chain with { Annotations = [first, next with { Start = Math.BitDecrement(4d) }] };
        Require(Render(joined, 4.25).SequenceEqual(middle), "A rounded drag delta failed to join the lens stops");

        var combined = chain with
        {
            Zooms = [new(.4, 6.4, 1.65f, .6f, .55f, false)],
            Scene = new() { Padding = .12f, CropLeft = .05f, CropRight = .1f },
            Pointer = cursor.Pointer, Cursor = cursor.Cursor
        };
        foreach (double time in new[] { 4.25, 5.5, 1.25, 4.01, 1.01, 4.25 }) Render(combined, time);
        Require(Render(chain, 4.25).SequenceEqual(middle) && Render(single, 2).SequenceEqual(steady),
            "Glass motion depended on the previous frame or snapshot");
        Console.WriteLine("PASS Glass optics, connected stops, motion exposure, cursor, masks, seeks and preview/export parity");
    }
}
