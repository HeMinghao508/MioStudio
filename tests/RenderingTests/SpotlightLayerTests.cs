using MioStudio.Core;
using MioStudio.Rendering;
using SkiaSharp;

internal static class SpotlightLayerTests
{
    internal static void Run()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("Spotlight compositing: " + message);
        }

        // On the middle scanline the aperture spans x=100..300. It cuts
        // through both the red rectangle (60..160) and the green inset (240..400).
        var box = new Annotation(0, 3, "rect", X: .275f, Width: .25f, Height: .4f, Color: "#FF0000", Size: 24)
            { Glow = 1, Shadow = 0 };
        var plain = new Project
        {
            Source = "generated", Width = 400, Height = 400, Fps = 60, SourceDuration = 3, Clips = [new(0, 3)],
            Scene = new() { Padding = 0, Radius = 0 }, Annotations = [box],
            Webcam = new("generated", 3, []) { Fixed = new(1, .5f, .4f), Margin = 0, Shadow = 0, Shrink = 0 },
            Pointer = new([new(0, .85f, .6f)], [], []), Cursor = new() { Style = "dot", Shadow = false }
        };
        using var source = new SKBitmap(400, 400);
        using var inset = new SKBitmap(80, 80);
        source.Erase(SKColors.Black);
        inset.Erase(SKColors.Lime);
        using var preview = new SKBitmap(400, 400, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var export = new SKBitmap(400, 400, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var view = new SKCanvas(preview);
        using var final = new SKCanvas(export);
        using var editor = new SceneRenderer();
        using var encoder = new SceneRenderer();
        void Render(Project p, double time = 1)
        {
            editor.Draw(view, source, preview, p, time, true, inset);
            encoder.Draw(final, source, export, p, time, false, inset);
            Check(preview.GetPixelSpan().SequenceEqual(export.GetPixelSpan()), "preview and export differ");
        }

        Render(plain);
        int glow = preview.GetPixel(53, 200).Red;
        Check(glow is > 10 and < 250, "probe must land on the glow, outside the stroke");
        foreach (var shape in new[] { "circle", "ellipse", "rect" })
        {
            var light = new Annotation(0, 3, "spotlight", Width: .5f, Height: .5f)
                { Spot = new(shape, Follow: false, Darkness: .75f, Feather: .1f) };
            var lit = plain with { Annotations = [light, box] };
            Render(lit);
            Check(preview.GetPixel(60, 200).Red is >= 62 and <= 66, "stroke outside " + shape);
            Check(Math.Abs(preview.GetPixel(53, 200).Red - glow / 4) <= 2, "glow outside " + shape);
            Check(preview.GetPixel(340, 200).Green is >= 62 and <= 66, "inset outside " + shape);
            Check(preview.GetPixel(160, 200) == SKColors.Red && preview.GetPixel(260, 200) == SKColors.Lime,
                "stroke and inset inside " + shape);
            Check(preview.GetPixel(340, 240) == SKColors.White, "cursor over the dimmed inset");

            // The light belongs to the zoomed scene. Its screen-space boundary
            // moves across the fixed inset from x=300 to x=350.
            var zoomed = lit with { Annotations = [box, light], Zooms = [new(0, 3, 1.5f, Follow: false, Transition: .4f)] };
            Render(zoomed, .18);
            Render(zoomed);
            Check(preview.GetPixel(330, 200) == SKColors.Lime && preview.GetPixel(375, 200).Green < 70,
                "zoomed aperture lost alignment over inset");
            // Panning the focal point to 63% moves the right edge to x=272.
            Render(zoomed with { Zooms = [zoomed.Zooms[0] with { X = .63f }] });
            Check(preview.GetPixel(250, 200) == SKColors.Lime && preview.GetPixel(295, 200).Green < 70,
                "off-center zoom did not pan the aperture with the recording");
        }
        Console.WriteLine("PASS spotlight above marks, glow and webcam, below cursor, zoom and export parity");
    }
}
