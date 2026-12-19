using MioStudio.Core;
using MioStudio.Media;
using SkiaSharp;

internal static class WebcamMediaTests
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    internal static async Task Run(Project screen, string folder)
    {
        var photo = Path.Combine(folder, "横图.png");
        var rotated = Path.Combine(folder, "竖拍.jpg");
        var movie = Path.Combine(folder, "竖屏 clip.mp4");
        var doc = Path.Combine(folder, "小窗.miostudio");
        using (var bitmap = new SKBitmap(240, 120))
        using (var canvas = new SKCanvas(bitmap))
        using (var fill = new SKPaint { Color = SKColors.Gold })
        {
            canvas.Clear(SKColors.Blue);
            canvas.DrawRect(60, 0, 120, 120, fill);
            fill.Color = SKColors.Red;
            canvas.DrawRect(60, 0, 30, 120, fill);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(photo, data.ToArray());
            // EXIF orientation 6 turns the left stripe into the top stripe.
            using var jpeg = bitmap.Encode(SKEncodedImageFormat.Jpeg, 95);
            byte[] exif = Convert.FromHexString("FFE100224578696600004D4D002A00000008000101120003000000010006000000000000");
            using var file = File.Create(rotated);
            file.Write(jpeg.AsSpan()[..2]);
            file.Write(exif);
            file.Write(jpeg.AsSpan()[2..]);
        }
        using (var process = new MediaProcess([
            "-f", "lavfi", "-i", "color=blue:size=120x240:rate=12:duration=1," +
                "drawbox=x=0:y=60:w=120:h=120:color=red:t=fill," +
                "drawbox=x=0:y=60:w=120:h=120:color=lime:t=fill:enable='gte(t,0.5)'",
            "-f", "lavfi", "-i", "sine=duration=1:frequency=440",
            "-c:v", "libx264", "-threads", "2", "-c:a", "aac", movie
        ], default)) process.Finish(default);

        var still = await WebcamSource.InspectAsync(screen, photo, true, default);
        var loop = await WebcamSource.InspectAsync(screen, movie, false, default);
        Check(still.IsImage && loop is { IsImage: false, Duration: 1, Fps: 12 }, "Inspect still and 12 fps inset");
        var standAlone = screen.WithWebcamReplacement(still);
        ProjectStore.Save(doc, standAlone);
        var reopened = ProjectStore.Load(doc);
        Check(reopened.Webcam is { Path: null } && reopened.Webcam.Replacement == still &&
            reopened.WithWebcamReplacement(null).Webcam == null, "Add and remove a standalone inset after save");
        var take = screen with
        {
            HasAudio = false,
            Clips = [new(0, 1.25), new(2.55, 3.45, 2)],
            Webcam = new(screen.Source, screen.SourceDuration, [new(0, new(.5f, .5f, .5f))])
            {
                Outline = new() { Enabled = true, Color = "#BF9A43" },
                Mirror = true, Roundness = 1, LightAngle = 145, Visible = false
            }
        };
        var replaced = take.WithWebcamReplacement(loop);
        Check(replaced.Webcam!.Visible && replaced.WithWebcamReplacement(null).Webcam == (take.Webcam! with { Visible = true }),
            "Replacing and restoring a hidden camera preserves placement and styling");
        ProjectStore.Save(doc, replaced);
        replaced = ProjectStore.Load(doc);
        Check(replaced.Webcam?.Replacement == loop && replaced.Webcam.Path == screen.Source &&
              !File.ReadAllText(doc).Contains(":" + @"\\", StringComparison.Ordinal),
            "Both media paths round-trip as sibling references");
        using var view = new WebcamSource(240);
        var pixels = view.Frame(standAlone, 0, default)!;
        Check(pixels.Width == pixels.Height && pixels.GetPixel(3, 20) == SKColors.Red &&
              pixels.GetPixel(pixels.Width - 3, 20) == SKColors.Gold &&
              ReferenceEquals(pixels, view.Frame(standAlone, 2, default)), "Still is center cropped and reused");
        var upright = view.Frame(screen.WithWebcamReplacement(new(rotated)), 0, default)!;
        Check(upright.GetPixel(60, 10).Green < 25 && upright.GetPixel(10, 60).Green > 190,
            "Orient a phone portrait before the webcam mirror transform");
        Check(view.Frame(take, 0, default) == null, "Hiding the camera releases the replacement");
        foreach (var t in new[] { .1, .58, .94, 1.0, 1.23, 1.25, 1.49, 1.62, .28, 1.25, .97 })
        {
            var inset = view.Frame(replaced, t, default, true)!;
            var top = inset.GetPixel(120, 8);
            bool green = replaced.SourceTime(t) % 1 >= .5;
            Check(green ? top.Green > 220 && top.Red < 20 : top.Red > 220 && top.Green < 20,
                $"Portrait crop, loop, cut and retime at {t:F2}s");
        }
        Check(view.Frame(replaced.WithWebcamReplacement(still), .5, default)!.GetPixel(80, 80) == SKColors.Gold,
            "Switch video to image without retaining a stale frame");
        foreach (var media in new[] { still, loop })
        {
            var output = Path.Combine(folder, media.IsImage ? "still.mp4" : "loop.mp4");
            var project = replaced.WithWebcamReplacement(media);
            await Exporter.ExportAsync(project, output, 640, 360, 20, 1, new ProgressLog(), default, false);
            var info = await MediaProbe.ReadAsync(output);
            Check(!info.HasAudio, "Replacement never adds audio to the mix");
            using var decoder = new VideoDecoder(project with
            {
                Source = output, SourceDuration = info.Duration, Fps = info.Fps, Clips = [new(0, info.Duration)]
            }, 640);
            foreach (var t in new[] { .1, .6, 1.05, 1.3, 1.6 })
            {
                using var frame = decoder.Frame(t, default);
                var color = frame.GetPixel(380, 180);
                bool green = !media.IsImage && project.SourceTime(t) % 1 >= .5;
                Check(green ? color.Green > 210 && color.Red < 35 : color.Red > 210 && color.Green < 35,
                    $"Exported {Path.GetExtension(media.Path)} matches mirrored inset at {t:F2}s");
            }
        }
        try
        {
            await Exporter.ExportAsync(replaced, movie, 320, 180, 20, 1, new ProgressLog(), default, false);
            throw new Exception("Replaced media overwritten");
        }
        catch (IOException) { Check(true, "Protect replacement video from export overwrite"); }
        try
        {
            await WebcamSource.InspectAsync(screen, doc, true, default);
            throw new Exception("Invalid replacement accepted");
        }
        catch (InvalidDataException) { Check(true, "Invalid still rejected before committing"); }
    }
}
