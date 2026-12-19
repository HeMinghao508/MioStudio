using System.Diagnostics;
using MioStudio.Core;
using MioStudio.Media;

namespace MioStudio.Capture;

// The screen worker's acknowledged state drives the same pausable clock as
// the pointer sampler. The pre-recording placement is fixed for this take.
internal sealed class WebcamRecording : IDisposable
{
    private readonly object gate = new();
    private readonly Stopwatch clock = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly Task<WebcamTrack> encoded;
    private bool stopping;
    internal string Path { get; }

    internal WebcamRecording(WebcamFeed feed, string screenFile)
    {
        Path = System.IO.Path.ChangeExtension(screenFile, ".camera.mp4");
        if (File.Exists(Path)) throw new IOException("Camera file already exists.");
        var placement = feed.Placement;
        encoded = Task.Run(() => Encode(feed, placement, lifetime.Token));
    }

    internal void SetRunning(bool running)
    {
        lock (gate)
        {
            if (stopping) return;
            if (running) clock.Start(); else clock.Stop();
            Monitor.PulseAll(gate);
        }
    }

    private WebcamTrack Encode(WebcamFeed feed, WebcamPlacement placement, CancellationToken token)
    {
        const int rate = WebcamTrack.Fps;
        using var pipe = new MediaProcess(["-n", "-f", "rawvideo", "-pix_fmt", "bgra", "-video_size",
            $"{WebcamTrack.Edge}x{WebcamTrack.Edge}", "-framerate", MediaProcess.Number(rate), "-i", "pipe:0",
            "-an", "-filter_threads", "1", "-c:v", "libx264", "-threads", "2", "-preset", "superfast",
            "-tune", "zerolatency", "-crf", "18", "-g", MediaProcess.Number(rate), "-pix_fmt", "yuv420p",
            "-movflags", "+frag_keyframe+empty_moov+default_base_moof", Path], token, write: true);
        var pixels = new byte[WebcamFeed.Stride * WebcamTrack.Edge];
        long version = 0;
        int frame = 0;
        while (true)
        {
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                double until = frame / (double)rate - clock.Elapsed.TotalSeconds;
                if (stopping && until >= 0) break;
                if (!stopping && (!clock.IsRunning || until > 0))
                {
                    Monitor.Wait(gate, clock.IsRunning ? Math.Max(1, (int)Math.Ceiling(until * 1000)) : Timeout.Infinite);
                    continue;
                }
            }
            feed.CopyTo(pixels, ref version);
            if (feed.Failure != null) throw new IOException("Camera disconnected during capture.", feed.Failure);
            pipe.Input.Write(pixels);
            frame++;
        }
        pipe.Finish(token);
        if (frame == 0) throw new IOException("Camera did not produce frames.");
        return new(Path, frame / (double)rate, [new(0, placement)]);
    }

    internal async Task<WebcamTrack> FinishAsync()
    {
        lock (gate)
        {
            clock.Stop();
            stopping = true;
            Monitor.PulseAll(gate);
        }
        lifetime.CancelAfter(TimeSpan.FromSeconds(5));
        return await encoded.WaitAsync(TimeSpan.FromSeconds(6)).ConfigureAwait(false);
    }

    public void Dispose()
    {
        lifetime.Cancel();
        lock (gate) Monitor.PulseAll(gate);
        _ = encoded.ContinueWith(t => { _ = t.Exception; lifetime.Dispose(); }, TaskScheduler.Default);
    }
}
