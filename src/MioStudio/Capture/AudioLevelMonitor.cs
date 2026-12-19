using System.Diagnostics;
using NAudio.CoreAudioApi;

namespace MioStudio.Capture;

internal enum AudioLevelState { Starting, Ready, Muted, Unavailable }

internal interface IAudioLevelMonitor : IDisposable
{
    float Peak { get; }
    AudioLevelState State { get; }
    Task StopAsync();
}

/// <summary>Owns the selected endpoint on one worker. Only its peak reaches the UI.</summary>
internal sealed class AudioLevelMonitor : IAudioLevelMonitor
{
    private readonly object _gate = new();
    private readonly Task _worker;
    private volatile bool _stopping;
    private volatile float _peak;
    private volatile AudioLevelState _state;

    public float Peak => _stopping ? 0 : _peak;
    public AudioLevelState State => _stopping ? AudioLevelState.Unavailable : _state;

    internal AudioLevelMonitor(AudioDevice device, bool microphone)
    {
        _worker = Task.Factory.StartNew(() => Run(device, microphone), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private static DataFlow Flow(bool microphone) => microphone ? DataFlow.Capture : DataFlow.Render;

    private void Run(AudioDevice device, bool microphone)
    {
        try
        {
            if (_stopping) return;
            using var devices = new MMDeviceEnumerator();
            using var endpoint = string.IsNullOrEmpty(device.Id)
                ? devices.GetDefaultAudioEndpoint(Flow(microphone), Role.Multimedia)
                : devices.GetDevice(device.Id);
            if (_stopping || endpoint.DataFlow != Flow(microphone) || endpoint.State != DeviceState.Active) return;
            var meter = endpoint.AudioMeterInformation;
            var volume = endpoint.AudioEndpointVolume;

            // A software microphone meter only runs while a shared capture stream is
            // active. Leave speakers passive so preview never opens a loopback stream.
            using var input = microphone ? endpoint.AudioClient : null;
            AudioCaptureClient? packets = null;
            if (input != null)
            {
                input.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.None,
                    TimeSpan.TicksPerMillisecond * 100, 0, input.MixFormat, Guid.Empty);
                packets = input.AudioCaptureClient;
                if (_stopping) return;
                input.Start();
            }
            try
            {
                int tick = 0;
                bool muted = false;
                while (!_stopping)
                {
                    // Release packets in place without copying, decoding or saving PCM.
                    if (packets != null)
                    {
                        while (!_stopping && packets.GetNextPacketSize() > 0)
                        {
                            packets.GetBuffer(out int frames, out _);
                            packets.ReleaseBuffer(frames);
                        }
                    }
                    if (tick++ % 8 == 0)
                    {
                        if (endpoint.State != DeviceState.Active) break;
                        muted = volume.Mute;
                    }
                    float value = muted ? 0 : meter.MasterPeakValue;
                    _peak = float.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
                    _state = muted ? AudioLevelState.Muted : AudioLevelState.Ready;
                    lock (_gate)
                        if (!_stopping) Monitor.Wait(_gate, 20);
                }
            }
            finally { input?.Stop(); }
        }
        catch (Exception ex) { Trace.TraceWarning("Audio meter unavailable: {0:X}", ex.HResult); }
        finally
        {
            _peak = 0;
            _state = AudioLevelState.Unavailable;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _stopping = true;
            Monitor.Pulse(_gate);
        }
    }

    public async Task StopAsync()
    {
        Dispose();
        // Device removal or a stalled driver must not hold up a new recording.
        try { await _worker.WaitAsync(TimeSpan.FromMilliseconds(400)).ConfigureAwait(false); }
        catch (TimeoutException) { }
    }
}
