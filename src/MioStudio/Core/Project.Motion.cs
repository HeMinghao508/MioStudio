using System.Text.Json.Serialization;

namespace MioStudio.Core;

public sealed record CameraSpring(double Mass = 1, double Stiffness = 100, double Damping = 21)
{
    internal const double MinMass = .25, MaxMass = 4;
    internal const double MinStiffness = 25, MaxStiffness = 400;
    internal const double MinDamping = 2, MaxDamping = 80;
    internal static readonly CameraSpring Default = new();

    internal double DampingRatio => .5 * Damping / Math.Sqrt(Stiffness * Mass);
    internal bool Valid => this is
    {
        Mass: >= MinMass and <= MaxMass,
        Damping: >= MinDamping and <= MaxDamping,
        Stiffness: >= MinStiffness and <= MaxStiffness
    };
}

public sealed record CameraTuning(bool Enabled = false, double EnterScale = 1, double ExitScale = 1,
    float Tracking = 1, float? SafeArea = null, double ConnectionGap = CameraTuning.DefaultConnectionGap,
    float Bias = 0)
{
    internal const double DefaultConnectionGap = 1.35, MaxConnectionGap = 3;
    internal const float MinScale = .25f, MaxScale = 2.5f;
    internal const float MinArea = .1f, MaxArea = .92f, MaxBias = .9f;

    // Invalid physics must not discard independent timing edits.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CameraSpring? Spring { get; init => field = value?.Valid == true ? value : null; }

    private static bool AllowedRate(double value) => value is >= MinScale and <= MaxScale;
    internal bool Valid => AllowedRate(Tracking) && AllowedRate(EnterScale) && AllowedRate(ExitScale)
        && (SafeArea == null || SafeArea is >= MinArea and <= MaxArea)
        && Math.Abs(Bias) <= MaxBias && ConnectionGap is >= 0 and <= MaxConnectionGap;

    internal (double In, double Out) Stretch((double In, double Out) timing) =>
        (Math.Max(ZoomClip.MinTransition, EnterScale * timing.In),
         Math.Max(ZoomClip.MinTransition, ExitScale * timing.Out));
}
