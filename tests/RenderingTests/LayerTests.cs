using MioStudio.Core;
using MioStudio.Rendering;
using SkiaSharp;

internal static class LayerTests
{
    public static void Run()
    {
        var rng = new Random(6623);
        var cues = Enumerable.Range(0, 513).Select(i =>
            new Caption(i / 4, i / 4 + rng.Next(1, 31) * .125, "Cue " + i)).ToArray();
        cues[0] = cues[0] with { End = 200 };
        var index = new LayerIndex<Caption>(static c => c.Start, static c => c.End);
        var unordered = cues.ToArray();
        rng.Shuffle(unordered);
        foreach (var track in new[] { cues, unordered, cues })
        {
            _ = index.Candidates(track, 0);
            for (int i = 0; i < 400; i++)
            {
                double t = rng.Next(1100) * .125;
                var expected = track.Where(c => c.Start <= t && t < c.End).ToArray();
                if (!index.Candidates(track, t).SequenceEqual(expected))
                    throw new InvalidOperationException($"Layer order or boundary at {t}");
            }
        }
        Console.WriteLine("PASS 1200 seeks across sorted, unsorted, nested and tied layer intervals");

        const int width = 320, height = 180;
        var marks = Enumerable.Range(0, 80).Select(i => new Annotation(i, i + .8, "line")).ToArray();
        marks[0] = new(2, 8, "rect", Size: 18, Color: "#2244EE", Animate: false);
        marks[3] = new(4, 6, "blur", X: .25f, Width: .4f);
        marks[4] = new(4, 6, "magnify", X: .25f, Width: .4f);
        marks[12] = new(3, 7, "spotlight", Width: .42f) { Spot = new(Follow: false) };
        marks[65] = marks[0] with { Start = 1, End = 5, Color = "#FD3600" };
        var model = new Project
        {
            Source = "synthetic", Width = width, Height = height, Fps = 60,
            SourceDuration = 200, Clips = [new(0, 200)], Annotations = marks, Captions = unordered,
            Cursor = new() { Visible = false },
            Scene = new() { Padding = 0, Radius = 0, Shadow = 0, Background = "solid" }
        };
        using var source = new SKBitmap(width, height);
        source.Erase(SKColors.DarkGray);
        source.SetPixel(80, 90, SKColors.White);
        using var preview = new SKBitmap(width, height);
        using var export = new SKBitmap(width, height);
        using var a = new SKCanvas(preview);
        using var b = new SKCanvas(export);
        using var editor = new SceneRenderer();
        using var encoder = new SceneRenderer();
        void Compare(Project p, double time)
        {
            var filtered = p with
            {
                Annotations = p.Annotations.Where(m => m.Start <= time && time < m.End).ToArray(),
                Captions = p.Captions.Where(c => c.Start <= time && time < c.End).ToArray()
            };
            editor.Draw(a, source, preview, p, time, true);
            encoder.Draw(b, source, export, filtered, time);
            if (!preview.GetPixelSpan().SequenceEqual(export.GetPixelSpan()))
                throw new InvalidOperationException($"Indexed rendering differs from full scan at {time}");
        }
        var edit = model with { Annotations = marks.Reverse().ToArray(), Captions = cues };
        foreach (var p in new[] { model, edit, model })
            foreach (double t in new[] { 0, 4.4, 5, 1, 2, 4, 3.25, 8, 7, 6, double.BitDecrement(5), 51, 200 })
                Compare(p, t);
        Console.WriteLine("PASS indexed preview matches filtered export pixel for pixel across boundaries, edits and undo");
    }
}
