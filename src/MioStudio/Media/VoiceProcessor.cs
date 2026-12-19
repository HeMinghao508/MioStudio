using NWaves.Filters.BiQuad;
using NWaves.Operations;

namespace MioStudio.Media;

// One continuous stream per input. Equalizers keep independent channel history,
// while dynamics share one detector to keep the stereo image stationary.
internal sealed class VoiceProcessor(float strength)
{
    private const int Rate = AudioMix.Rate;
    private readonly Channel _left = new(strength), _right = new(strength);
    private readonly EnvelopeFollower _level = new(Rate, .003f, .075f);
    private readonly EnvelopeFollower _sibilance = new(Rate, .0015f, .028f);

    private sealed class Channel(float amount)
    {
        private const int Rest = 32;
        private int _quiet = Rest;
        private readonly HighPassFilter _rumble = new(76 * Math.Sqrt(amount) / Rate, .707);
        private readonly PeakFilter _lowMid = new(310d / Rate, .85, -2.4 * amount);
        private readonly PeakFilter _presence = new(3200d / Rate, .95, 2.8 * amount);
        private readonly BandPassFilter _ess = new(6700d / Rate, 1.35);

        public float Equalize(float sample, out float hiss)
        {
            if (sample == 0 && _quiet == Rest) return hiss = 0;
            var signal = _presence.Process(_lowMid.Process(_rumble.Process(sample)));
            hiss = _ess.Process(signal);
            // After the tail has decayed below -240 dB, drop residual filter
            // state before subnormal arithmetic makes digital silence expensive.
            if (sample != 0 || Peak(signal, hiss) > 1e-12f)
                _quiet = 0;
            else if (++_quiet == Rest)
            {
                _rumble.Reset();
                _lowMid.Reset();
                _presence.Reset();
                _ess.Reset();
            }
            return signal;
        }
    }

    public void Process(Span<float> stereo)
    {
        for (int i = 0; i < stereo.Length; i += 2)
        {
            float left = _left.Equalize(stereo[i], out float highL);
            float right = _right.Equalize(stereo[i + 1], out float highR);
            // A detector floor keeps long releases normal without adding signal.
            float level = _level.Process(Math.Max(1e-12f, Peak(left, right)));
            float hiss = _sibilance.Process(Math.Max(1e-12f, Peak(highL, highR)));

            // Only attenuate the sibilant band when it dominates the signal.
            float ess = Math.Clamp((hiss - .42f * level) / Math.Max(.005f, .5f * level), 0, 1);
            left -= highL * (.44f * strength * ess);
            right -= highR * (.44f * strength * ess);

            // Ease into the noise floor instead of cutting off quiet word tails.
            float open = Math.Clamp((level - .0015f) / .009f, 0, 1);
            float gain = float.Lerp(.18f, 1.38f, open * open * (3 - 2 * open));
            gain *= MathF.Sqrt(.18f / Math.Max(.18f, level));
            gain = float.Lerp(1, gain, strength);
            float peak = Peak(left, right) * gain;
            if (peak > .9f)
                gain *= (.9f + .1f * (peak - .9f) / (peak - .8f)) / peak;
            stereo[i] = left * gain;
            stereo[i + 1] = right * gain;
        }
    }

    private static float Peak(float left, float right) => Math.Max(Math.Abs(left), Math.Abs(right));
}
