using System.Runtime.CompilerServices;
using MioStudio.Core;

namespace MioStudio.Rendering;

// One immutable response for both time directions and the settings graph.
// Keep the native samples byte-for-byte for existing projects. Custom responses
// belong to their immutable camera snapshot and retire with it.
internal sealed class ZoomResponse
{
    private const int Steps = 2048;
    private static readonly double[] Drive = BuildDrive();
    private static readonly ZoomResponse Smooth = new(MotionMode.Smooth);
    private static readonly ZoomResponse Legacy = new(MotionMode.LegacySmooth);
    private static readonly ZoomResponse Responsive = new(MotionMode.Responsive);
    private static readonly ZoomResponse Quick = new(MotionMode.Fast);
    private static readonly ConditionalWeakTable<CameraStyle, ZoomResponse> Overrides = new();

    private readonly float[] samples;
    internal readonly double HalfTime;

    internal static ZoomResponse For(CameraStyle camera)
    {
        if (camera.ActiveTuning is { Spring: not null } or { Bias: not 0 })
            return Overrides.GetValue(camera, static c => new(c.Motion, c.ActiveTuning!.Spring, c.CurveBias));
        return camera.Motion switch
        {
            MotionMode.Fast => Quick,
            MotionMode.LegacySmooth => Legacy,
            MotionMode.Responsive => Responsive,
            _ => Smooth
        };
    }

    private ZoomResponse(MotionMode mode, CameraSpring? custom = null, float bias = 0)
    {
        samples = mode == MotionMode.Fast && custom == null ? Fast() : Integrate(mode, custom ?? CameraSpring.Default);
        if (bias != 0)
        {
            for (int i = 1; i < Steps; i++)
            {
                double x = samples[i];
                // Extend the easing at unit progress by its tangent. This
                // preserves the sign of an overshoot even at maximum bias.
                samples[i] = (float)(x + bias * Math.Min(1, x) * (1 - x));
            }
        }
        // Search the rising branch only, even for a spring with several peaks.
        int hi = Array.FindIndex(samples, p => p >= .5f);
        double part = (.5 - samples[hi - 1]) / (samples[hi] - samples[hi - 1]);
        HalfTime = (hi - 1 + part) / Steps;
    }

    internal float At(double phase)
    {
        if (phase <= 0) return 0;
        if (phase >= 1) return 1;
        double offset = Steps * phase;
        int index = (int)offset;
        return float.Lerp(samples[index], samples[index + 1], (float)(offset - index));
    }

    private static float[] Fast()
    {
        const double join = .1444, exponent = 2.13, k = 9.65;
        const double shift = join * (1 - 1 / exponent);
        var result = new float[Steps + 1];
        double end = 1 - Math.Exp((shift - 1) * k);
        for (int i = 1; i <= Steps; ++i)
        {
            double t = i / (double)Steps;
            double x = t >= join ? t - shift : Math.Pow(t / join, exponent) * (join / exponent);
            result[i] = (float)((1 - Math.Exp(-k * x)) / end);
        }
        return result;
    }

    // Sample the original cubic timing path at the middle of each interval.
    private static double[] BuildDrive()
    {
        var values = new double[Steps];
        for (int i = 0; i < Steps; ++i)
        {
            double target = (i + .5) / Steps;
            double low = 0, high = 1;
            for (int bit = 0; bit < 20; bit++)
            {
                double u = (low + high) / 2;
                if (u * (.48 + u * (.58 * u - .06)) >= target) high = u;
                else low = u;
            }
            double distance = 1 - (low + high) / 2;
            values[i] = 1 - distance * distance * distance;
        }
        return values;
    }

    private static float[] Integrate(MotionMode mode, CameraSpring spring)
    {
        const double dt = 1.522575 / Steps;
        var response = new float[Steps + 1];
        double x = 0, v = 0;
        for (int i = 0; i < Steps; i++)
        {
            double error = Drive[i] - x;
            double a = (spring.Stiffness * error - spring.Damping * v) / spring.Mass;
            double xHalf = x + dt * .5 * v, vHalf = v + dt * .5 * a;
            v += dt * ((spring.Stiffness * (Drive[i] - xHalf) - spring.Damping * vHalf) / spring.Mass);
            x += dt * vHalf;
            response[i + 1] = (float)x;
        }
        // Preserve preset normalization. For a moving tail, join to the
        // final hold with zero velocity and acceleration at both blend ends.
        bool native = spring == CameraSpring.Default;
        for (int i = 1; i < Steps; ++i)
        {
            float t = i / (float)Steps;
            float s = Math.Clamp((t - .6f) / .4f, 0, 1);
            float settle = s * s * s * (10 + s * (6 * s - 15));
            float progress = native ? response[i] / response[Steps] : float.Lerp(response[i], 1, settle);
            response[i] = mode switch
            {
                MotionMode.Responsive => progress * (1 + .52f * (1 - progress)),
                MotionMode.LegacySmooth => float.Lerp(progress, t * t * (3 - 2 * t), .68f),
                _ => progress
            };
        }
        response[Steps] = 1;
        return response;
    }
}
