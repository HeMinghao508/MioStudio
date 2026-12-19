using System.Diagnostics;

namespace MioStudio.Media;

// The output position is sampled in coarse, sometimes irregular WinMM
// callbacks. Correct the rate between observations instead of jumping the
// picture forward or backward every time a buffer is returned.
internal sealed class PlaybackClock(double start, double end, long opened)
{
    private const int BytesPerSecond = AudioMix.Rate * AudioMix.Channels * sizeof(float);
    private readonly Lock _gate = new();
    private long _bytes;
    private long _stamp = opened;
    private double _position, _rate;

    private double Elapsed(long now) => Math.Max(0, Stopwatch.GetElapsedTime(_stamp, now).TotalSeconds);

    internal double? Time(long now)
    {
        lock (_gate)
        {
            var elapsed = Elapsed(now);
            // A cold decoder may still be priming its first PCM block. Do not
            // start the video alone and then freeze when position zero arrives.
            if (_rate == 0) return elapsed <= 2 ? start : null;
            return elapsed > .35 ? null : Math.Min(end, start + _position + _rate * elapsed);
        }
    }

    internal void Observe(uint deviceBytes, long now)
    {
        lock (_gate)
        {
            // WinMM's byte counter wraps roughly every three hours.
            uint delta = unchecked(deviceBytes - (uint)_bytes);
            if (delta > int.MaxValue || delta == 0 && _rate != 0) return;
            _bytes += delta;
            _position += _rate * Elapsed(now);
            _stamp = now;
            double error = _bytes / (double)BytesPerSecond - _position;
            _rate = 1 + Math.Clamp(error / .30, -.04, .04);
        }
    }
}
