using System.Diagnostics;
using MioStudio.Core;
using MioStudio.Media;

namespace MioStudio.Capture;

// One device reader, two consumers. The UI can skip a paint without dropping
// recorded frames and the encoder never holds a driver-owned buffer.
internal sealed class WebcamFeed : IDisposable
{
    internal const int Stride = WebcamTrack.Edge * 4;
    private readonly Lock gate = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task reader;
    private byte[] latest = new byte[Stride * WebcamTrack.Edge];
    private long sequence, lastArrival;
    private volatile Exception? failure;
    private bool closed;

    internal Task Ready => ready.Task;
    internal Exception? Failure => failure;
    internal WebcamPlacement Placement { get; set; }

    internal async Task WaitForReadyAsync(CancellationToken token)
    {
        await Ready.WaitAsync(TimeSpan.FromSeconds(12), token).ConfigureAwait(false);
        lock (gate) ObjectDisposedException.ThrowIf(closed, this);
        if (failure != null) throw failure;
    }

    internal WebcamFeed(AudioDevice camera, WebcamPlacement initial)
        : this(CameraInputs(camera), initial) { }

    internal WebcamFeed(IEnumerable<string[]> inputs, WebcamPlacement initial)
    {
        Placement = initial;
        reader = Task.Run(() => Read(inputs, lifetime.Token));
    }

    private static IEnumerable<string[]> CameraInputs(AudioDevice camera)
    {
        var devices = RecorderService.GetCameras();
        int index = devices.TakeWhile(d => d.Id != camera.Id).Count(d => d.Name == camera.Name);
        if (!devices.Any(d => d.Id == camera.Id)) throw new IOException("Camera disconnected.");
        string[] source = ["-video_device_number", MediaProcess.Number(index), "-i", "video=" + camera.Name];
        // Prefer HD when available. Drivers with a fixed format can negotiate
        // their native size on the second attempt.
        yield return ["-f", "dshow", "-rtbufsize", "16M", "-video_size", "1280x720", .. source];
        yield return ["-f", "dshow", "-rtbufsize", "16M", .. source];
    }

    private void Read(IEnumerable<string[]> inputs, CancellationToken token)
    {
        try
        {
            var next = new byte[latest.Length];
            foreach (var source in inputs)
            {
                token.ThrowIfCancellationRequested();
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    using var pipe = new MediaProcess([.. source, "-map", "0:v:0", "-an", "-filter_threads", "2",
                        "-vf", $"crop='min(iw,ih)':'min(iw,ih)',scale={WebcamTrack.Edge}:{WebcamTrack.Edge}:flags=bilinear",
                        "-fps_mode", "passthrough", "-pix_fmt", "bgra", "-threads", "1", "-f", "rawvideo", "pipe:1"], deadline.Token);
                    while (pipe.Output.ReadAtLeast(next, next.Length, false) == next.Length)
                    {
                        if (sequence == 0) deadline.CancelAfter(Timeout.Infinite);
                        lock (gate)
                        {
                            (next, latest) = (latest, next);
                            lastArrival = Stopwatch.GetTimestamp();
                            sequence++;
                        }
                        ready.TrySetResult();
                    }
                    pipe.Finish(deadline.Token);
                    if (sequence > 0) throw new IOException("Camera stopped responding.");
                }
                catch (Exception e) when (!token.IsCancellationRequested && sequence == 0 &&
                    e is IOException or InvalidDataException or OperationCanceledException)
                {
                    // Continue to driver negotiation only before the first frame.
                }
            }
            throw new IOException("Camera is unavailable. Check device permissions and other camera apps.");
        }
        catch (Exception e)
        {
            if (token.IsCancellationRequested) ready.TrySetCanceled(token);
            else { failure = e; ready.TrySetException(e); }
        }
    }

    internal bool CopyTo(byte[] buffer, ref long version)
    {
        lock (gate)
        {
            if (sequence != 0 && Stopwatch.GetElapsedTime(lastArrival).TotalSeconds > 4)
                failure ??= new IOException("Camera frame timeout.");
            if (sequence == version) return false;
            latest.CopyTo(buffer, 0);
            version = sequence;
            return true;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (closed) return;
            closed = true;
        }
        ready.TrySetCanceled();
        lifetime.Cancel();
        // A failed preview can be dismissed before a recorder awaits Ready.
        _ = reader.ContinueWith(t => { _ = ready.Task.Exception; lifetime.Dispose(); }, TaskScheduler.Default);
    }
}
