using MioStudio.Core;
using MioStudio.Media;

static class CaptureTiming
{
    public static async Task Run(string directory)
    {
        foreach (int fps in new[] { 30, 60 })
        {
            // Force a keyframe at .2 so seeking inside the gap also needs the
            // preceding picture. The final black tick checks the decoder flush.
            int first = fps / 5, resume = 3 * fps / 5;
            string path = Path.Combine(directory, $"capture-gap-{fps}.mp4");
            using (var video = new MediaProcess([
                "-f", "lavfi", "-i", $"color=black:s=160x90:r={fps}:d=1",
                "-vf", $"drawbox=c=white:t=fill:enable='between(n,{first},{fps - 2})'," +
                       $"select='not(between(n,{first + 1},{resume - 1}))'",
                "-fps_mode", "vfr", "-c:v", "libx264", "-bf", "0", "-force_key_frames", "0.2", path
            ], default)) video.Finish(default);

            var info = await MediaProbe.ReadAsync(path);
            var imported = new Project
            {
                Source = path, Width = info.Width, Height = info.Height, SourceDuration = info.Duration,
                Fps = fps, Clips = [new(0, info.Duration)],
                Scene = new() { Padding = 0, Radius = 0, Shadow = 0 }
            };
            double click = (resume - 1d) / fps;
            string pointerPath = Path.ChangeExtension(path, ".miopointer");
            var capture = imported with
            {
                PointerPath = pointerPath,
                Pointer = new([new(0, .2f, .2f), new(click, .2f, .2f, Down: true),
                    new(.65, .2f, .2f), new(1, .2f, .2f)], [new(click, .2f, .2f)], [])
            };
            ProjectStore.SavePointer(pointerPath, capture.Pointer);
            using (var raw = new VideoDecoder(imported, 160))
            using (var screen = new VideoDecoder(capture, 160))
            using (var scaled = new VideoDecoder(capture, 80))
            {
                for (int i = 0; i < fps; i++)
                {
                    double t = (double)i / fps;
                    bool white = i >= resume - 1 && i < fps - 1;
                    Check(raw, t, i >= first && i < fps - 1, "import", true);
                    Check(screen, t, white, "screen", true);
                    Check(scaled, t, white, "scaled preview", true);
                }
                Check(screen, .4, false, "reverse seek inside gap");
                Check(scaled, .4, false, "scaled reverse seek inside gap");
                Check(screen, click, true, "seek to press");
                Check(screen, click - 1d / fps, false, "seek before press");
                Check(raw, .4, true, "import seek");
            }

            // Existing projects may store the measured mean rate rather than
            // the capture setting. Check well inside and outside the gap.
            using (var measured = new VideoDecoder(capture with { Fps = info.Fps }, 160))
            {
                Check(measured, .4, false, "VFR average rate");
                Check(measured, .7, true, "VFR resumed");
            }
            var inset = capture with { Webcam = new(path, info.Duration, [new(0, WebcamPlacement.Default)]) };
            using (var camera = VideoDecoder.Webcam(inset, 90)!)
            {
                Check(camera, .1, false, "webcam before gap");
                Check(camera, .4, true, "webcam within gap");
            }

            // Start a trim inside the idle interval. Retiming must happen once,
            // and the encoded result must carry the same change as playback.
            var edit = capture with { Clips = [new(.3, .9, 1.5)] };
            string output = Path.Combine(directory, $"capture-edit-{fps}.mp4");
            await Exporter.ExportAsync(edit, output, 160, 90, fps, 1, new ProgressLog(), default, false);
            var movie = imported with { Source = output, SourceDuration = edit.Duration, Clips = [new(0, edit.Duration)] };
            using var live = new VideoDecoder(edit, 160);
            using var encoded = new VideoDecoder(movie, 160);
            for (int i = 0; i < fps * .4; i++)
            {
                double t = (double)i / fps;
                bool white = .3 + t * 1.5 >= click - 1e-7;
                Check(live, t, white, "1.5x trimmed playback", true);
                Check(encoded, t, white, "1.5x trimmed MP4");
            }
            Console.WriteLine($"PASS {fps} fps VFR screen timing, seeks, import, webcam, 1.5x trim and MP4");
        }
    }

    static void Check(VideoDecoder decoder, double time, bool white, string label, bool playing = false)
    {
        using var frame = decoder.Frame(time, default, playing);
        int value = frame.GetPixel(frame.Width / 2, frame.Height / 2).Red;
        if (white ? value < 225 : value > 30)
            throw new InvalidDataException($"{label} at {time:F5}s expected {(white ? "white" : "black")}, got {value}");
    }
}
