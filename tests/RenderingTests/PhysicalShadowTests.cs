using MioStudio.Core;
using MioStudio.Rendering;
using SkiaSharp;

static class PhysicalShadowTests
{
    internal static void Run(Project plain)
    {
        const int w = 1440, h = 810;
        using var white = new SKBitmap(w, h);
        white.Erase(SKColors.White);
        using var output = new SKBitmap(w, h);
        using var canvas = new SKCanvas(output);
        using var renderer = new SceneRenderer();
        var scene = plain with { Scene = new() { Padding = .25f, Background = "solid", Color = "#ffffff",
            LightAngle = 315, PhysicalShadow = true, Shadow = 1, Softness = .1f, ShadowLength = SceneStyle.MaxShadowLength } };
        renderer.Draw(canvas, white, output, scene, 0);
        var frame = SceneRenderer.GetFrameRect(w, h, scene);
        Profile("canvas", frame.MidX, frame.Bottom, scene.Scene.ShadowLength * h / 1080);

        const float size = .45f;
        var camera = new WebcamTrack("generated", 8, [new(0, new(.5f,.5f,size))])
            { Roundness = 1, LightAngle = 315, Shadow = 1, Softness = .1f };
        renderer.Draw(canvas, white, output, plain with { Webcam = camera }, 0, webcam: white);
        float diagonal = h * size / 2 / MathF.Sqrt(2);
        Profile("webcam", w / 2 + diagonal, h / 2 + diagonal, h * size * .38f);
        Console.WriteLine("PASS continuous diagonal canvas and webcam shadows at minimum softness");

        // A 250 px rounded inset on white. Sample the reference at the two
        // corners as well as the straight edge: a stack of offset copies
        // can match the middle row while reversing the corner contrast.
        var inset = new WebcamTrack("generated", 8, [new(0, new(.5f, .5f, 250f / h))]);
        renderer.Draw(canvas, white, output, plain with { Webcam = inset }, 0, webcam: white);
        int right = w / 2 + 125, top = h / 2 - 125;
        void Shade(int dx, int dy, int expected, int tolerance = 5)
        {
            int measured = 255 - output.GetPixel(right + dx, top + dy).Red;
            if (Math.Abs(measured - expected) > tolerance)
                throw new InvalidOperationException($"Inset shadow ({dx},{dy}): {measured}, expected {expected} ± {tolerance}");
        }
        Shade(2, 160, 72);
        Shade(12, 160, 56);
        Shade(32, 160, 30);
        Shade(52, 160, 12);
        Shade(72, 160, 2);
        Shade(2, 37, 71);
        Shade(12, 25, 0);
        Shade(12, 46, 30, 10);
        Shade(2, 252, 46);
        Shade(12, 262, 28);
        Shade(-125, 252, 72);
        using var grey = new SKBitmap(250, 250);
        grey.Erase(new SKColor(160, 160, 160));
        renderer.Draw(canvas, white, output, plain with { Webcam = inset }, 0, webcam: grey);
        // A second antialiased cutout in the shadow used to expose the
        // white background in a thin line along this upper corner.
        for (int y = top + 33; y < top + 45; y++)
            for (int x = right - 3; x <= right; x++)
                if (output.GetPixel(x, y).Red > 190)
                    throw new InvalidOperationException("Bright seam between webcam and its shadow");
        Console.WriteLine("PASS inset shadow falloff, upper tangent, lower corner and bottom contact");

        void Profile(string name, float x, float y, float reach)
        {
            // Follow the 45° cast from 10% through 110%, skipping the contact edge.
            // Both a second hard silhouette and spaced copies produce sharp jumps
            // relative to the overall falloff. Allow one level for 8-bit rounding.
            int steps = (int)(reach / MathF.Sqrt(2));
            int[] shade = Enumerable.Range(steps / 10, steps + 1)
                .Select(i => 255 - output.GetPixel((int)x + i, (int)y + i).Red).ToArray();
            double mean = (shade[0] - shade[^1]) / (double)steps;
            if (mean <= 0 || shade[steps / 2] <= shade[^1])
                throw new InvalidOperationException($"{name} shadow does not extend through the cast");
            for (int i = 1; i <= steps; i++)
            {
                int drop = shade[i - 1] - shade[i];
                if (drop < -1 || drop > 3 * mean + 1)
                    throw new InvalidOperationException($"{name} shadow step {drop} at {i}/{steps}, mean {mean:F2}");
            }
        }
    }
}
