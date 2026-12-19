using MioStudio.Core;
using NAudio.Wave;

namespace MioStudio.Media;

// Only the producer touches codecs and pipes. Six reusable PCM blocks cover
// 240 ms of decoder jitter without increasing the device's output latency.
internal sealed class AudioReadAhead : IWaveProvider, IAsyncDisposable
{
    internal const int BlockMs = 40, DeviceBuffers = 3;
    internal const int BlockBytes = AudioMix.Rate * AudioMix.Channels * sizeof(float) * BlockMs / 1000;
    private const int Capacity = DeviceBuffers * 2;
    private readonly CancellationTokenSource _stop;
    private readonly SemaphoreSlim _free = new(Capacity);
    private readonly SemaphoreSlim _filled = new(0);
    private readonly byte[][] _pcm = new byte[Capacity][];
    private readonly int[] _length = new int[Capacity];
    private readonly float[] _peaks = new float[Capacity];
    private readonly Task _producer;
    private readonly TaskCompletionSource _primed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _read, _offset;
    private volatile float _peak;
    public float Peak => _peak;
    public WaveFormat WaveFormat { get; }
    public bool HasAudio { get; }
    public Task Ready => _primed.Task;

    public AudioReadAhead(Project project, double start, CancellationToken token)
    {
        _stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var mix = new AudioMix(project, start, _stop.Token, playback: true);
        WaveFormat = mix.WaveFormat;
        HasAudio = mix.HasAudio;
        // Produce owns mix and must enter its cleanup even if already cancelled.
        _producer = Task.Run(() => Produce(mix), CancellationToken.None);
    }

    private async Task Produce(AudioMix mix)
    {
        using var source = mix;
        try
        {
            for (int i = 0; ; i = (i + 1) % Capacity)
            {
                await _free.WaitAsync(_stop.Token).ConfigureAwait(false);
                var block = _pcm[i] ??= new byte[BlockBytes];
                int n = source.Read(block, 0, BlockBytes);
                if (n == 0) break;
                _length[i] = n;
                _peaks[i] = source.Peak;
                _filled.Release();
                if (_filled.CurrentCount >= DeviceBuffers) _primed.TrySetResult();
            }
        }
        finally
        {
            // The extra permit carries EOF or the producer exception.
            _filled.Release();
            _primed.TrySetResult();
        }
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        int copied = 0;
        while (copied < count && _read >= 0)
        {
            if (_offset == 0)
            {
                _filled.Wait(_stop.Token);
                if (_length[_read] == 0)
                {
                    _read = -1;
                    _producer.GetAwaiter().GetResult();
                    break;
                }
                _peak = _peaks[_read];
            }
            int take = Math.Min(count - copied, _length[_read] - _offset);
            Buffer.BlockCopy(_pcm[_read], _offset, buffer, offset + copied, take);
            copied += take;
            _offset += take;
            if (_offset == _length[_read])
            {
                _length[_read] = _offset = 0;
                _read = (_read + 1) % Capacity;
                _free.Release();
            }
        }
        return copied;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        try { await _producer.ConfigureAwait(false); }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        finally { _free.Dispose(); _filled.Dispose(); _stop.Dispose(); }
    }
}
