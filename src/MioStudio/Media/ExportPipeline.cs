using MioStudio.Core;
using SkiaSharp;

namespace MioStudio.Media;

// One read ahead, one write behind. No queue grows with the length of the movie.
internal static class ExportPipeline
{
    private const long ExtraPixels = 8_388_608; // 32 MiB per stage, including UHD

    internal static void Run(Project project, int width, int height, int fps, MediaProcess encoder,
        Action<double> report, CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var decoder = new VideoDecoder(project, project.Width, fps);
        using var composer = new FrameComposer(Math.Min(width, height), fps);
        using var first = new FrameSurface(width, height, SKAlphaType.Opaque);
        using var second = (long)width * height <= ExtraPixels
            ? new FrameSurface(width, height, SKAlphaType.Opaque) : null;
        bool prefetch = (long)project.Width * project.Height <= ExtraPixels;
        long count = Math.Max(1L, (long)Math.Ceiling(project.Duration * fps - 1e-7));
        Task<SKBitmap>? next = null;
        Task writing = Task.CompletedTask;
        Task<SKBitmap> Read(double at) => Task.Run(() => decoder.Frame(at, stop.Token), stop.Token);
        Task Write(FrameSurface surface) => Task.Run(() => encoder.WriteVideoFrame(surface.Pixels), token);
        try
        {
            for (long i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                double time = (double)i / fps;
                using var input = next == null ? decoder.Frame(time, token) : next.GetAwaiter().GetResult();
                next = null;
                if (prefetch && i + 1 < count) next = Read((double)(i + 1) / fps);
                var target = second != null && (i & 1) != 0 ? second : first;
                composer.Draw(target, input, project, time, token);
                writing.GetAwaiter().GetResult();
                if (second == null) encoder.WriteVideoFrame(target.Pixels);
                else writing = Write(target);
                report((double)(i + 1) / count);
            }
            writing.GetAwaiter().GetResult();
        }
        catch
        {
            // Interrupt blocked pipes before joining. Keep the first failure,
            // including an encoder error that permits a software retry.
            stop.Cancel();
            encoder.Abort();
            try { next?.GetAwaiter().GetResult().Dispose(); } catch { }
            try { writing.GetAwaiter().GetResult(); } catch { }
            throw;
        }
    }
}
