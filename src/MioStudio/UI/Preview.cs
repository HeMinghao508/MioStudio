using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MioStudio.Core;
using MioStudio.Media;

namespace MioStudio.UI;

// Requests coalesce to the newest timestamp. WPF owns both display buffers.
// A single render worker borrows the back buffer only while WPF has it locked.
sealed class Preview : IDisposable
{
    readonly Image image;
    readonly int quality;
    readonly CancellationTokenSource life = new();
    readonly FrameComposer composer;
    PreviewPlayer? player;
    Project? loaded;
    Project? pending;
    double requestTime;
    long presented, transport;
    bool running, playing, composing;
    Task? stopping, reading;
    WriteableBitmap? display;
    // Dispatcher-only. A synchronous WPF snapshot must let Render finish and unlock first.
    internal bool IsRendering => running;
    public double? AudioTime => player?.AudioTime;
    public float Peak => player?.Peak ?? 0;
    public float MonitorGain
    {
        get;
        set { field = value; if (player != null) player.MonitorGain = value; }
    } = 1;
    public event Action<string>? Failed;
    public event Action<string>? AudioError;
    public Preview(Image image, int quality)
    {
        this.image = image;
        this.quality = quality;
        composer = new(quality);
    }
    public void Play(double t)
    {
        transport++;
        playing = true;
        if (loaded != null) player?.PlayAudio(t, loaded);
    }
    public void Pause()
    {
        transport++;
        playing = false;
        player?.StopAudio();
    }

    public void Request(Project p, double t)
    {
        if (life.IsCancellationRequested) return;
        var previous = loaded;
        loaded = p;
        if (player == null || !player.CanDecode(p))
        {
            player?.Dispose();
            var maxWidth = Math.Min(quality, (int)Math.Ceiling(quality * Math.Min(1d, (double)p.Width / p.Height)));
            var decoder = player = new PreviewPlayer(p, maxWidth) { MonitorGain = MonitorGain };
            player.AudioError += message => image.Dispatcher.InvokeAsync(() =>
            {
                if (life.IsCancellationRequested || player != decoder) return;
                App.Log(new IOException(message));
                AudioError?.Invoke(message);
            });
        }
        // A paused volume drag or audio-only trim changes the next mix, but
        // neither the displayed pixels nor an in-flight decode of this frame.
        else if (!playing && t == requestTime && previous != null &&
            PreviewPlayer.OnlyAudioChanged(previous, p)) return;
        pending = p;
        requestTime = t;
        if (!running) _ = Render();
        else if (composing) ReadAhead();
    }

    // Advance only to real playback requests, including a tick that already
    // arrived while the previous frame was still decoding. Never build a queue.
    void ReadAhead()
    {
        if (playing && pending != null && player != null && reading is not { IsCompleted: false })
            reading = Prepare(player, VideoDecoder.PreviewTime(pending, requestTime));
    }

    static async Task Prepare(PreviewPlayer decoder, double time)
    {
        try
        {
            // The decoder retains its own reference. The foreground request
            // can reuse it or advance further if the audio clock has moved.
            using var frame = await decoder.FrameAsync(time, playing: true).ConfigureAwait(false);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or
            InvalidDataException or System.ComponentModel.Win32Exception) { } // retry on demand
        catch (Exception e) { App.Log(e); }
    }

    async Task Render()
    {
        running = true;
        try
        {
            while (pending is { } project && !life.IsCancellationRequested)
            {
                var decoder = player!;
                long generation = transport;
                bool Stale() => generation != transport || player != decoder || life.IsCancellationRequested;
                bool live = playing;
                var time = live ? VideoDecoder.PreviewTime(project, requestTime) : requestTime;
                pending = null;
                try
                {
                    using var frame = await decoder.FrameAsync(time, playing: live);
                    if (Stale()) continue;
                    // Coalesce obsolete slider/scrub requests, but still show
                    // intermediate frames during a continuous slow seek.
                    if (!live && pending != null && display != null && Environment.TickCount64 - presented < 33) continue;
                    var aspect = project.Aspect;
                    int shortEdge = Math.Max(2, (int)Math.Round(quality * Math.Min(aspect, 1 / aspect)));
                    var (w, h) = project.OutputSize(shortEdge);
                    var target = display;
                    if (target == null || target.PixelWidth != w || target.PixelHeight != h)
                        target = new(w, h, 96, 96, PixelFormats.Pbgra32, null);
                    // Let WPF hand off the previous dirty region before relocking.
                    // A slow compositor must never block the input dispatcher.
                    if (target == display) await Dispatcher.Yield(DispatcherPriority.Loaded);
                    bool locked = false;
                    while (!Stale() && !(locked = target.TryLock(TimeSpan.Zero)))
                        await Task.Delay(1, life.Token);
                    if (!locked) continue;
                    try
                    {
                        var address = target.BackBuffer;
                        var stride = target.BackBufferStride;
                        composing = live && frame.ByteCount <= 32 * 1024 * 1024;
                        if (composing) ReadAhead();
                        await Task.Run(() =>
                        {
                            using var surface = FrameSurface.Borrow(w, h, address, stride);
                            composer.Draw(surface, frame, project, time, life.Token, live);
                        }, life.Token);
                        if (Stale()) continue;
                        target.AddDirtyRect(new Int32Rect(0, 0, w, h));
                    }
                    finally { composing = false; target.Unlock(); }
                    if (display != target && !Stale()) image.Source = display = target;
                    presented = Environment.TickCount64;
                }
                catch (Exception ex)
                {
                    if (Stale()) continue;
                    App.Log(ex);
                    Failed?.Invoke(ex.Message);
                    break;
                }
            }
        }
        finally
        {
            running = false;
            if (life.IsCancellationRequested) Release();
        }
    }
    void Release()
    {
        _ = Task.Run(async () =>
        {
            try { await stopping!.ConfigureAwait(false); }
            finally { composer.Dispose(); life.Dispose(); }
        });
    }
    public void Dispose()
    {
        if (life.IsCancellationRequested) return;
        stopping = life.CancelAsync();
        player?.Dispose();
        pending = loaded = null;
        player = null;
        display = null;
        if (!running) Release();
    }
}
