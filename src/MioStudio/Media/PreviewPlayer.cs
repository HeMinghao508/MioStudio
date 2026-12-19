using System.Diagnostics;
using System.Runtime.InteropServices;
using MioStudio.Core;
using NAudio;
using NAudio.Wave;
using SkiaSharp;

namespace MioStudio.Media;

public sealed class PreviewPlayer(Project project, int maxWidth) : IDisposable
{
    private readonly VideoDecoder _decoder = new(project, maxWidth);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _gate = new(1);
    private readonly Lock _state = new();
    private int _readers;
    private TaskCompletionSource? _drained;
    private Playback? _audio;
    private volatile float _gain = 1;
    public float MonitorGain
    {
        get => _gain;
        set => _gain = Math.Clamp(value, 0, 1);
    }
    public float Peak => (_audio?.Peak ?? 0) * _gain;
    internal static void ApplyMonitorGain(Span<float> samples, float from, float to)
    {
        if (from == 1 && to == 1) return;
        if (from == 0 && to == 0) { samples.Clear(); return; }
        // A 5ms stereo ramp prevents a discontinuity when muting or dragging.
        int frames = Math.Min(samples.Length / AudioMix.Channels, AudioMix.Rate / 200);
        int i = 0;
        for (int f = 1; f <= frames; f++)
        {
            float gain = float.Lerp(from, to, f / (float)frames);
            for (int ch = 0; ch < AudioMix.Channels; ch++) samples[i++] *= gain;
        }
        for (; i < samples.Length; i++) samples[i] *= to;
    }
    /// <summary>Absolute playback time, or null when the caller's clock should take over.</summary>
    public double? AudioTime => _audio?.Time;
    public event Action<string>? AudioError;

    // The caller owns the returned immutable bitmap. Cancel obsolete scrubs to
    // interrupt blocked pipe reads before they reach the render thread.
    public async Task<SKBitmap> FrameAsync(double timelineSeconds, CancellationToken token = default, bool playing = false)
    {
        CancellationToken lifetime;
        lock (_state)
        {
            ObjectDisposedException.ThrowIf(_lifetime.IsCancellationRequested, this);
            lifetime = _lifetime.Token;
            _readers++;
        }
        try
        {
            using var linked = token.CanBeCanceled ? CancellationTokenSource.CreateLinkedTokenSource(token, lifetime) : null;
            var stop = linked?.Token ?? lifetime;
            await _gate.WaitAsync(stop).ConfigureAwait(false);
            try
            {
                return await Task.Run(() => _decoder.Frame(timelineSeconds, stop, playing), stop).ConfigureAwait(false);
            }
            finally { _gate.Release(); }
        }
        finally
        {
            lock (_state)
                if (--_readers == 0) _drained?.TrySetResult();
        }
    }

    // VideoDecoder owns the original video edit list. Audio is snapshotted
    // separately at Play so mixing edits never restart its FFmpeg process.
    internal bool CanDecode(Project p) => project.Clips == p.Clips && project.Source == p.Source &&
        project.Width == p.Width && project.Height == p.Height && project.Fps == p.Fps &&
        project.SourceDuration == p.SourceDuration && project.PointerPath == p.PointerPath;

    internal static bool OnlyAudioChanged(Project before, Project after) =>
        (before.Audio != after.Audio || before.Volume != after.Volume || before.SourceMuted != after.SourceMuted ||
            before.Microphone != after.Microphone || before.Sounds != after.Sounds || before.Ducking != after.Ducking) &&
        (before with { Audio = after.Audio, Volume = after.Volume, SourceMuted = after.SourceMuted,
            Microphone = after.Microphone, Sounds = after.Sounds, Ducking = after.Ducking }) == after;

    public void PlayAudio(double timelineSeconds, Project? snapshot = null)
    {
        lock (_state)
        {
            ObjectDisposedException.ThrowIf(_lifetime.IsCancellationRequested, this);
            StopAudio();
            var source = snapshot ?? project;
            if (!ActionTrack.Enabled(source) && source.SourceGain <= 0 &&
                source.Microphone is not { Gain: > 0 } && !source.Audio.Any(a => a.Volume > 0 && a.End > timelineSeconds))
                return;
            _audio = new Playback(source, timelineSeconds, this, message => AudioError?.Invoke(message));
        }
    }

    public void StopAudio()
    {
        lock (_state) Interlocked.Exchange(ref _audio, null)?.Dispose();
    }

    public void Dispose()
    {
        Task cancel;
        lock (_state)
        {
            if (_lifetime.IsCancellationRequested) return;
            StopAudio();
            cancel = _lifetime.CancelAsync();
            if (_readers != 0) _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        // Interrupt reads off the dispatcher. A cancelled WaitAsync can still
        // touch its semaphore, even after the active decoder released the gate.
        _ = Task.Run(async () =>
        {
            try { await Task.WhenAll(cancel, _drained?.Task ?? Task.CompletedTask).ConfigureAwait(false); }
            finally
            {
                _decoder.Dispose();
                _lifetime.Dispose();
                _gate.Dispose();
            }
        });
    }

    private sealed class Playback : IWaveProvider, IDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private Task? _stopping;
        private readonly PlaybackClock _clock;
        private readonly PreviewPlayer _monitor;
        private float _lastGain;
        private volatile AudioReadAhead? _mix;
        private WaveOutEvent? _device;
        private volatile bool _clockUnavailable;
        public float Peak => _mix?.Peak ?? 0;
        public WaveFormat WaveFormat => _mix!.WaveFormat;

        public double? Time => _clockUnavailable ? null : _clock.Time(Stopwatch.GetTimestamp());

        public int Read(byte[] buffer, int offset, int count)
        {
            int bytes = _mix!.Read(buffer, offset, count);
            if (bytes > 0 && !_clockUnavailable)
            {
                try
                {
                    _clock.Observe((uint)_device!.GetPosition(), Stopwatch.GetTimestamp());
                }
                catch (MmException) { _clockUnavailable = true; }
            }
            float gain = _monitor.MonitorGain;
            ApplyMonitorGain(MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, bytes)), _lastGain, gain);
            _lastGain = gain;
            return bytes;
        }

        public Playback(Project project, double start, PreviewPlayer monitor, Action<string> report)
        {
            _monitor = monitor;
            _lastGain = monitor.MonitorGain;
            _clock = new PlaybackClock(start, project.Duration, Stopwatch.GetTimestamp());
            _ = Task.Run(async () =>
            {
                try
                {
                    await using var mix = new AudioReadAhead(project, start, _stop.Token);
                    if (!mix.HasAudio || _stop.IsCancellationRequested) return;
                    using var output = new WaveOutEvent
                    {
                        DesiredLatency = AudioReadAhead.BlockMs * AudioReadAhead.DeviceBuffers,
                        NumberOfBuffers = AudioReadAhead.DeviceBuffers
                    };
                    var stopped = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
                    output.PlaybackStopped += (_, args) => stopped.TrySetResult(args.Exception);
                    _mix = mix;
                    _device = output;
                    output.Init(this);
                    await mix.Ready.ConfigureAwait(false);
                    _stop.Token.ThrowIfCancellationRequested();
                    output.Play();
                    using var registration = _stop.Token.Register(output.Stop);
                    if (await stopped.Task.ConfigureAwait(false) is { } error) throw error;
                }
                catch (Exception e)
                {
                    if (!_stop.IsCancellationRequested) report(e.Message);
                }
                finally
                {
                    _clockUnavailable = true;
                    _mix = null;
                    _device = null;
                    Task? stopping;
                    lock (_stop)
                    {
                        stopping = _stopping;
                        _stopping = Task.CompletedTask;
                    }
                    try { if (stopping != null) await stopping.ConfigureAwait(false); }
                    catch (Exception e) { report(e.Message); }
                    finally { _stop.Dispose(); }
                }
            });
        }

        public void Dispose()
        {
            lock (_stop) _stopping ??= _stop.CancelAsync();
        }
    }
}
