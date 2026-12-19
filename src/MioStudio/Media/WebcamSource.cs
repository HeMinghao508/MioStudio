using MioStudio.Core;
using MioStudio.Rendering;
using SkiaSharp;

namespace MioStudio.Media;

// One source per preview/export worker. The caller borrows the current frame
// until the next request. Placement, masking and lighting stay in WebcamPainter.
internal sealed class WebcamSource(int maxWidth, int outputFps = 0) : IDisposable
{
    private VideoDecoder? video;
    private SKBitmap? frame;
    private (string? Path, double Duration, WebcamReplacement? Replacement, VideoClip[]? Clips) loaded;

    internal SKBitmap? Frame(Project project, double time, CancellationToken token, bool playing = false)
    {
        token.ThrowIfCancellationRequested();
        if (project.Webcam is not { Visible: true } track)
        {
            if (frame != null || video != null) Clear();
            return null;
        }
        var media = track.Replacement;
        bool still = media is { IsImage: true };
        var key = (track.Path, media == null ? track.Duration : 0, media, still ? null : project.Clips);
        if (loaded != key)
        {
            Clear();
            if (still) frame = ReadImage(media!.Path, maxWidth);
            else video = VideoDecoder.Webcam(project, maxWidth, outputFps);
            loaded = key;
        }
        if (video != null)
        {
            frame?.Dispose();
            frame = video.Frame(time, token, playing);
        }
        return frame;
    }

    // Check a real frame before the edit enters history, including files with
    // a valid video header but an undecodable stream. Never import their audio.
    internal static async Task<WebcamReplacement> InspectAsync(Project project, string path, bool image,
        CancellationToken token)
    {
        if (!ProjectStore.Local(path)) throw new InvalidDataException("Local media files only.");
        WebcamReplacement media;
        if (image) media = new(path);
        else
        {
            var info = await MediaProbe.ReadAsync(path, token).ConfigureAwait(false);
            if (info.Width <= 0 || info.Height <= 0) throw new InvalidDataException("No video stream.");
            media = new(path, info.Duration, info.Fps);
        }
        return await Task.Run(() =>
        {
            using var test = new WebcamSource(160);
            test.Frame(project.WithWebcamReplacement(media), 0, token);
            token.ThrowIfCancellationRequested();
            return media;
        }, token).ConfigureAwait(false);
    }

    private static SKBitmap ReadImage(string path, int maxWidth)
    {
        using var image = BackgroundImageCache.OpenFile(path, maxWidth, maxWidth, out var origin)
            ?? throw new InvalidDataException("Cannot decode inset image.");
        int edge = Math.Min(maxWidth, Math.Min(image.Width, image.Height));
        var square = new SKBitmap(edge, edge, SKColorType.Bgra8888, SKAlphaType.Premul);
        try
        {
            using (var canvas = new SKCanvas(square))
            {
                canvas.Clear(SKColors.Transparent);
                // Honor phone-photo orientation before the user's mirror switch.
                // The centered square is invariant under all eight EXIF transforms.
                if (origin != SKEncodedOrigin.TopLeft)
                {
                    canvas.Translate(edge * .5f, edge * .5f);
                    canvas.RotateDegrees(origin switch
                    {
                        SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom => 90,
                        SKEncodedOrigin.BottomRight or SKEncodedOrigin.BottomLeft => 180,
                        SKEncodedOrigin.LeftBottom or SKEncodedOrigin.LeftTop => -90,
                        _ => 0
                    });
                    if (origin is SKEncodedOrigin.TopRight or SKEncodedOrigin.BottomLeft or
                        SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightBottom) canvas.Scale(-1, 1);
                    canvas.Translate(-edge * .5f, -edge * .5f);
                }
                var crop = SceneGeometry.Cover(SKRect.Create(image.Width, image.Height), 1);
                canvas.DrawImage(image, crop, SKRect.Create(edge, edge), SceneGeometry.Linear);
            }
            square.SetImmutable();
            return square;
        }
        catch { square.Dispose(); throw; }
    }

    private void Clear()
    {
        video?.Dispose();
        video = null;
        frame?.Dispose();
        frame = null;
        loaded = default;
    }

    public void Dispose() => Clear();
}
