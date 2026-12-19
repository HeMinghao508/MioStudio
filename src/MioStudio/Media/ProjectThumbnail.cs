using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MioStudio.Core;

namespace MioStudio.Media;

internal sealed record ProjectCover(BitmapSource Image, double Duration, int Width, int Height);

internal static class ProjectThumbnail
{
    // Read only the cut list. Reopening the home screen must not decompress
    // cursor tracks, load custom artwork or start a playback session.
    private sealed record Header(int Version, string Source, int Width, int Height,
        double Fps, double SourceDuration, VideoClip[] Clips);

    private readonly record struct Stamp(string Path, long Size, DateTime Written)
    {
        public static Stamp Read(string path)
        {
            var file = new FileInfo(path);
            return new(path, file.Length, file.LastWriteTimeUtc);
        }
    }

    private sealed record Entry(Stamp Document, Stamp Source, ProjectCover Cover);
    private static readonly List<Entry> Cache = [];
    private static readonly SemaphoreSlim Reader = new(1, 1);
    private const int Edge = 192, Capacity = 16;

    public static async Task<ProjectCover?> LoadAsync(string path, CancellationToken token)
    {
        // A single reader bounds the decoder working set. Repeated requests for
        // the same project observe the first result when they reach the queue.
        try
        {
            await Reader.WaitAsync(token).ConfigureAwait(false);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                return await Task.Run(() => Load(path, timeout.Token), timeout.Token).ConfigureAwait(false);
            }
            finally { Reader.Release(); }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidDataException
            or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException
            or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Missing and transiently locked files can be retried on the next visit.
            return null;
        }
    }

    private static async Task<ProjectCover?> Load(string path, CancellationToken token)
    {
        if (!ProjectStore.Local(path)) return null;
        var document = Stamp.Read(path);
        int index = Cache.FindIndex(c => c.Document.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            var entry = Cache[index];
            Cache.RemoveAt(index);
            if (entry.Document == document && (entry.Source == document || Stamp.Read(entry.Source.Path) == entry.Source))
            {
                Cache.Add(entry);
                return entry.Cover;
            }
        }

        Stamp source = document;
        MediaInfo info;
        double duration;
        VideoClip first;
        if (path.EndsWith(".miostudio", StringComparison.OrdinalIgnoreCase))
        {
            if (document.Size > ProjectStore.MaxProjectBytes) return null;
            Header? project;
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                project = await JsonSerializer.DeserializeAsync<Header>(stream, cancellationToken: token).ConfigureAwait(false);
            if (project is not { Version: 1, Clips.Length: > 0, Width: > 0 and <= 16384, Height: > 0 and <= 16384,
                Fps: > 0, SourceDuration: > 0 } || string.IsNullOrWhiteSpace(project.Source)) return null;
            string file = ProjectStore.ResolveAsset(Path.GetDirectoryName(path)!, project.Source);
            if (!ProjectStore.Local(file)) return null;
            source = Stamp.Read(file);
            info = new(project.Width, project.Height, project.SourceDuration, project.Fps, false);
            duration = 0;
            foreach (var clip in project.Clips)
            {
                if (clip is null || clip.In < 0 || clip.Out > info.Duration + .001 || clip.In >= clip.Out ||
                    clip.Speed is < VideoClip.MinSpeed or > VideoClip.MaxSpeed) return null;
                duration += clip.Duration;
            }
            first = project.Clips[0];
        }
        else
        {
            info = await MediaProbe.ReadAsync(path, token).ConfigureAwait(false);
            if (info.Width <= 0 || info.Height <= 0) return null;
            duration = info.Duration;
            first = new(0, duration);
        }

        if (duration is not (> 0 and <= 7 * 86400)) return null;
        // Skip the very first frame where possible, staying inside even a short cut.
        double offset = Math.Min(.55, (first.Out - first.In) * .5);
        double at = first.In + Math.Floor(offset * info.Fps) / info.Fps;
        var image = Frame(source.Path, info, at, token);
        if (Stamp.Read(path) != document || (source != document && Stamp.Read(source.Path) != source)) return null;
        var result = new ProjectCover(image, duration, info.Width, info.Height);
        if (Cache.Count >= Capacity) Cache.RemoveAt(0);
        Cache.Add(new(document, source, result));
        return result;
    }

    private static BitmapSource Frame(string file, MediaInfo info, double at, CancellationToken token)
    {
        double scale = (double)Edge / Math.Max(info.Width, info.Height);
        int w = Math.Max(1, (int)Math.Round(info.Width * scale));
        int h = Math.Max(1, (int)Math.Round(info.Height * scale));
        using var decoder = new MediaProcess([
            "-ss", MediaProcess.Number(at), "-threads", "1", "-protocol_whitelist", "file",
            "-i", file, "-map", "0:V:0", "-an", "-filter_threads", "1", "-vf", $"scale={w}:{h}:flags=fast_bilinear",
            "-frames:v", "1", "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1"
        ], token);
        var pixels = new byte[w * h * 4];
        decoder.Output.ReadExactly(pixels);
        decoder.Finish(token);
        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        image.Freeze();
        return image;
    }
}
