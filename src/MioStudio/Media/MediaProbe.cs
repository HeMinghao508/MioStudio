using System.Globalization;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static MioStudio.Media.MediaProcess;

namespace MioStudio.Media;

public sealed record MediaInfo(int Width, int Height, double Duration, double Fps, bool HasAudio);

public static class MediaProbe
{
    public static Task<MediaInfo> ReadAsync(string path, CancellationToken token = default) =>
        Task.Run(() => Read(path, token), token);

    private static MediaInfo Read(string path, CancellationToken token)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Media file not found", path);
        using var probe = new MediaProcess([
            "-show_entries", "format=duration:stream=codec_type,width,height,avg_frame_rate,r_frame_rate,duration:" +
            "stream_disposition=attached_pic:stream_side_data=rotation",
            "-of", "json", "-protocol_whitelist", "file", Path.GetFullPath(path)
        ], token, probe: true);
        using var json = new MemoryStream();
        // Only the selected metadata fields should be returned. Bound stdout
        // independently of the number of streams declared in the container.
        var chunk = new byte[8192];
        while (probe.Output.Read(chunk) is int n and > 0)
        {
            token.ThrowIfCancellationRequested();
            if (json.Length + n > 4 * 1024 * 1024) throw new InvalidDataException("Excessive media metadata.");
            json.Write(chunk, 0, n);
        }
        probe.Finish(token);
        using var document = JsonDocument.Parse(json.GetBuffer().AsMemory(0, (int)json.Length));
        var root = document.RootElement;
        int width = 0, height = 0;
        double duration = 0, fps = 0;
        var hasAudio = false;
        foreach (var stream in root.GetProperty("streams").EnumerateArray())
        {
            if (!stream.TryGetProperty("codec_type", out var type)) continue;
            if (type.GetString() == "audio") hasAudio = true;
            if (width > 0 || type.GetString() != "video" ||
                stream.GetProperty("disposition").GetProperty("attached_pic").GetInt32() != 0) continue;
            width = stream.GetProperty("width").GetInt32();
            height = stream.GetProperty("height").GetInt32();
            if (stream.TryGetProperty("side_data_list", out var list) &&
                list.EnumerateArray().Any(item => item.TryGetProperty("rotation", out var r) && r.GetInt32() % 180 != 0))
                (width, height) = (height, width);
            fps = Rational(stream.GetProperty("avg_frame_rate").GetString());
            if (fps is < 1 or > 240) fps = Rational(stream.GetProperty("r_frame_rate").GetString());
            if (fps is < 1 or > 240) fps = 30;
            duration = Seconds(stream);
        }
        if (duration <= 0 && root.TryGetProperty("format", out var format)) duration = Seconds(format);
        if (duration <= 0 || !double.IsFinite(duration) || (!hasAudio && width == 0) ||
            width is < 0 or > 16384 || height is < 0 or > 16384 || (width > 0 && height == 0) ||
            (long)width * height > 67_108_864)
            throw new InvalidDataException("Unsupported media duration or dimensions");
        return new(width, height, duration, fps, hasAudio);
    }

    private static double Seconds(JsonElement stream) => stream.TryGetProperty("duration", out var d) &&
        double.TryParse(d.GetString(), CultureInfo.InvariantCulture, out var seconds) ? seconds : 0;

    private static double Rational(string? text)
    {
        var parts = text?.Split('/');
        return parts?.Length == 2 && long.TryParse(parts[0], out var n) && long.TryParse(parts[1], out var d) && d > 0
            ? (double)n / d : 0;
    }

    public static Task<BitmapSource[]> ThumbnailsAsync(string path, int count, CancellationToken token = default) =>
        Task.Run(() =>
        {
            var info = Read(path, token);
            if (info.Width == 0 || count <= 0) return [];
            const int width = 128;
            var height = Math.Clamp((int)Math.Round((double)width * info.Height / info.Width), 1, 512);
            count = Math.Min(count, 128);
            var result = new List<BitmapSource>(count);
            var pixels = new byte[width * height * 4];
            // For long material seek to each sample instead of decoding the entire movie.
            var seek = info.Duration * info.Fps > 120 * count;
            var rate = Number(count / info.Duration);
            var filter = (seek ? "" : $"fps={rate}:round=up,") + $"scale={width}:{height}:flags=fast_bilinear";
            for (var i = 0; i < (seek ? count : 1); i++)
            {
                using var decoder = new MediaProcess([
                    "-ss", Number(info.Duration * i / count), "-threads", "2", "-protocol_whitelist", "file",
                    "-i", Path.GetFullPath(path), "-map", "0:V:0", "-an", "-filter_threads", "1", "-vf", filter,
                    "-frames:v", seek ? "1" : count.ToString(CultureInfo.InvariantCulture),
                    "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1"
                ], token);
                while (decoder.Output.ReadAtLeast(pixels, pixels.Length, false) == pixels.Length)
                {
                    var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
                    image.Freeze();
                    result.Add(image);
                }
                decoder.Finish(token);
            }
            return result.ToArray();
        }, token);

    public static Task<float[]> WaveformAsync(string path, int count, CancellationToken token = default) =>
        Task.Run(() =>
        {
            var info = Read(path, token);
            return info.HasAudio ? Waveform(path, count, 0, info.Duration, token) : [];
        }, token);

    // Imported clips already carry source times. Avoid a second probe and
    // decoding the unused tail of a long recording for a short timeline.
    internal static Task<float[]> WaveformAsync(string path, int count, double start, double end, CancellationToken token) =>
        Task.Run(() => Waveform(path, count, start, end, token), token);

    static float[] Waveform(string path, int count, double start, double end, CancellationToken token)
    {
        if (count <= 0 || end <= start || start < 0 || !double.IsFinite(end - start)) return [];
        const int sampleRate = 8000;
        var result = new float[Math.Min(count, 200_000)];
        using var decoder = new MediaProcess([
            "-ss", Number(start), "-threads", "1", "-protocol_whitelist", "file", "-i", Path.GetFullPath(path),
            "-t", Number(end - start), "-map", "0:a:0", "-vn", "-filter_threads", "1", "-ac", "1",
            "-af", AudioMix.AlignTimestamps, "-ar", Number(sampleRate), "-f", "f32le", "pipe:1"
        ], token);
        var samples = new float[8192];
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan());
        long index = 0;
        double scale = result.Length / (sampleRate * (end - start));
        while (decoder.Output.ReadAtLeast(bytes, bytes.Length, false) is var n && n > 0)
        {
            for (int i = 0; i < n / sizeof(float); i++, index++)
            {
                var bin = Math.Min((int)(index * scale), result.Length - 1);
                result[bin] = Math.Max(result[bin], Math.Min(1, Math.Abs(samples[i])));
            }
        }
        decoder.Finish(token);
        return result;
    }
}
