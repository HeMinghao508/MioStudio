using System.Diagnostics;
using MioStudio.Core;
using static MioStudio.Media.MediaProcess;

namespace MioStudio.Media;

public static class Exporter
{
    private const string Cpu = "libx264";
    private sealed record EncoderSession(int Width, int Height, int Fps, int Quality, string Codec);
    private static volatile EncoderSession? _lastHardware;

    public static Task ExportAsync(Project project, string path, int width, int height, int fps, int quality,
        IProgress<double> progress, CancellationToken token, bool hardware = true) =>
        Task.Run(() =>
        {
            var destination = ProjectStore.Destination(project, path);
            bool gif = destination.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
            if (!gif && !destination.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Choose MP4 or GIF");
            if (width is < 2 or > 8192 || height is < 2 or > 8192 || (!gif && (width % 2 != 0 || height % 2 != 0)) ||
                fps is < 1 or > 240 || project.Duration <= 0 || !double.IsFinite(project.Duration))
                throw new ArgumentException("Invalid frame size, frame rate or project duration");

            string staging = Path.Combine(Path.GetDirectoryName(destination)!, $".mio-{Guid.NewGuid():N}");
            string audio = staging + ".m4a";
            string movie = staging + (gif ? ".gif" : ".mp4");
            var timer = Stopwatch.StartNew();
            double last = 0;
            void Report(double value)
            {
                if (timer.ElapsedMilliseconds < 75 || value <= last) return;
                progress.Report(last = value);
                timer.Restart();
            }
            try
            {
                progress.Report(0);
                bool sound = !gif && Mix(project, audio, false, value => Report(value * .08), token);
                double offset = sound ? .08 : 0;
                void Render(string codec) => Encode(project, movie, sound ? audio : null, width, height, fps, codec,
                    quality, value => Report(offset + (.995 - offset) * value), token);
                var encoder = gif ? "gif" : hardware ? ChooseEncoder(width, height, fps, quality, token) : Cpu;
                try
                {
                    Render(encoder);
                    if (!gif && encoder != Cpu) _lastHardware = new(width, height, fps, quality, encoder);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException &&
                    !gif && encoder != Cpu && !token.IsCancellationRequested)
                {
                    // A desktop driver can withdraw a hardware session during export.
                    _lastHardware = null;
                    Render(Cpu);
                }
                token.ThrowIfCancellationRequested();
                File.Move(movie, destination, true);
                progress.Report(1);
            }
            catch when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
            finally
            {
                File.Delete(movie);
                File.Delete(audio);
            }
        }, token);

    public static Task MixWaveAsync(Project project, string path, CancellationToken token, Action<double>? report = null) =>
        Task.Run(() =>
        {
            var destination = ProjectStore.Destination(project, path);
            var temp = Path.Combine(Path.GetDirectoryName(destination)!, $".mio-{Guid.NewGuid():N}.wav");
            try
            {
                if (!Mix(project, temp, true, report, token))
                    throw new InvalidOperationException("No audible tracks");
                token.ThrowIfCancellationRequested();
                File.Move(temp, destination, true);
            }
            catch when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
            finally { File.Delete(temp); }
        }, token);

    // Encode the mix once to a temporary AAC track. Memory stays bounded by
    // currently overlapping clips, and retrying a GPU export never remixes audio.
    private static bool Mix(Project project, string path, bool speech, Action<double>? report, CancellationToken token)
    {
        using var mix = new AudioMix(project, 0, token, includeEffects: !speech);
        if (!mix.HasAudio) return false;
        string[] format = speech ? ["-ar", "16000", "-ac", "1", "-c:a", "pcm_s16le", "-rf64", "auto"]
            : ["-c:a", "aac", "-b:a", "192k"];
        using var encoder = new MediaProcess([
            "-y", "-f", "f32le", "-ar", "48000", "-ac", "2", "-i", "pipe:0",
            .. format, path
        ], token, write: true);
        var buffer = new byte[64 * 1024];
        while (mix.Read(buffer, 0, buffer.Length) is var n && n > 0)
        {
            encoder.Input.Write(buffer, 0, n);
            // The last frame is rounded to a sample boundary. Finish the
            // encoder before reporting completion, even for sub-sample edits.
            if (mix.Position < project.Duration) report?.Invoke(mix.Position / project.Duration);
        }
        encoder.Finish(token);
        token.ThrowIfCancellationRequested();
        report?.Invoke(1);
        return true;
    }

    private static string[] EncoderOptions(string codec, int quality)
    {
        string q = quality switch { 0 => "27", 2 => "16", _ => "21" };
        return codec switch
        {
            "h264_nvenc" => ["-preset", "p4", "-rc", "vbr", "-cq", q, "-b:v", "0"],
            "h264_qsv" => ["-preset", "faster", "-global_quality", q],
            "h264_amf" => ["-quality", "balanced", "-rc", "cqp", "-qp_i", q, "-qp_p", q],
            _ => ["-preset", "veryfast", "-crf", q, "-threads", "6"]
        };
    }

    private static string ChooseEncoder(int width, int height, int fps, int quality, CancellationToken token)
    {
        // Only a completed hardware export qualifies. Don't cache an outage
        // or a negative probe, and keep the CPU fallback on every attempt.
        if (_lastHardware is { } last && last.Width == width && last.Height == height &&
            last.Fps == fps && last.Quality == quality) return last.Codec;
        foreach (var codec in new[] { "h264_nvenc", "h264_qsv", "h264_amf" })
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                using var proc = new MediaProcess([
                    "-f", "lavfi", "-i", $"color=size={width}x{height}", "-frames:v", "1", "-c:v", codec,
                    .. EncoderOptions(codec, quality), "-f", "null", "-"
                ], deadline.Token);
                proc.Finish(deadline.Token);
                return codec;
            }
            catch (InvalidDataException) { }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        }
        return Cpu;
    }

    private static void Encode(Project project, string path, string? audio, int width, int height, int fps,
        string codec, int quality, Action<double> report, CancellationToken token)
    {
        var args = new List<string>
        {
            "-y", "-f", "rawvideo", "-pix_fmt", "bgra", "-video_size", $"{width}x{height}",
            "-framerate", Number(fps), "-i", "pipe:0", "-filter_threads", "2"
        };
        if (audio != null) args.AddRange(["-i", audio, "-c:a", "copy"]);
        if (codec == "gif")
        {
            // One palette per frame instead of buffering every frame for a global palette.
            string colors = quality switch { 0 => "96", 2 => "256", _ => "192" };
            args.AddRange(["-filter_complex", $"split[a][b];[a]palettegen=stats_mode=single:max_colors={colors}:" +
                "reserve_transparent=0[p];[b][p]paletteuse=new=1:dither=bayer:bayer_scale=3", "-loop", "0"]);
        }
        else
        {
            args.AddRange(["-c:v", codec, .. EncoderOptions(codec, quality), "-pix_fmt", "yuv420p",
                "-vf", "scale=out_color_matrix=bt709", "-colorspace", "bt709", "-color_trc", "bt709",
                "-color_primaries", "bt709", "-movflags", "+faststart"]);
        }
        args.Add(path);
        using var encoder = MediaProcess.OpenVideo(args, width * height * 4, token, write: true);
        ExportPipeline.Run(project, width, height, fps, encoder, report, token);
        encoder.Finish(token);
    }
}
