using System.Text.Json.Serialization;

namespace MioStudio.Core;

// Normalized travel within the frame, independent of DPI and output aspect.
public readonly record struct WebcamPlacement(float X, float Y, float Size)
{
    public const float Minimum = .15f, Maximum = .65f;
    public static WebcamPlacement Default => new(0, 1, .36f);
    internal bool Valid => X is >= 0 and <= 1 && Y is >= 0 and <= 1 && Size is >= Minimum and <= Maximum;
}

public readonly record struct WebcamKey(double Time, WebcamPlacement Placement);

// Stills have no clock. A video keeps its own frame rate, even when the
// original camera used the recorder's fixed rate.
public sealed record WebcamReplacement(string Path, double Duration = 0, double Fps = 0)
{
    [JsonIgnore] public bool IsImage => Duration == 0;
    internal bool Valid => !string.IsNullOrWhiteSpace(Path) && (IsImage ? Fps == 0 :
        Duration > 0 && double.IsFinite(Duration) && Fps is >= 1 and <= 240);
}

// Only appearance and explicit placement overrides travel with a preset.
// Null Fixed / Size let the receiving recording supply position / size.
public sealed record WebcamStyle
{
    internal static WebcamStyle Default { get; } = new();
    public float Margin { get; init; } = WebcamTrack.DefaultMargin;
    public float Roundness { get; init; } = WebcamTrack.DefaultRoundness;
    public FrameBorder Outline { get; init => field = value ?? FrameBorder.Off; } = FrameBorder.Off;
    public bool Mirror { get; init; }
    public bool PhysicalShadow { get; init; } = true;
    public bool AvoidCursor { get; init; }
    public float Shrink { get; init; } = .2f;
    public float Blur { get; init; } = 1;
    public float LightAngle { get; init; } = WebcamTrack.DefaultLightAngle;
    public float Softness { get; init; } = 1;
    public float Shadow { get; init; } = .5f;
    public WebcamPlacement? Fixed { get; init; }
    public float? Size { get; init; }

    internal bool Valid => Fixed is not { Valid: false } &&
        Size is null or >= WebcamPlacement.Minimum and <= WebcamPlacement.Maximum &&
        Margin is >= 0 and <= WebcamTrack.MaxMargin && Roundness is >= 0 and <= 1 &&
        Shrink is >= 0 and <= .8f && Blur is >= 0 and <= 2 &&
        LightAngle is >= 0 and <= 360 && Softness is >= .1f and <= 2 && Shadow is >= 0 and <= 1;
}

public sealed record WebcamTrack(string? Path, double Duration, WebcamKey[] Keys)
{
    // Path always refers to the original take. A media-only inset has no take.
    public WebcamReplacement? Replacement { get; init; }
    public bool Visible { get; init; } = true;
    public const int Edge = 720, Fps = 30;
    public const float DefaultRoundness = .34f, DefaultLightAngle = 325;
    // Reference pixels at a 1080px short edge. Leave travel for the largest inset.
    public const float DefaultMargin = 60, MaxMargin = 160;

    // Preserve the flat keys in existing project files while sharing a single
    // immutable style with presets. No recording data can escape via Style.
    [JsonIgnore] internal WebcamStyle Style { get; init; } = WebcamStyle.Default;
    public float Margin { get => Style.Margin; init => Style = Style with { Margin = value }; }
    public float Roundness { get => Style.Roundness; init => Style = Style with { Roundness = value }; }
    public FrameBorder Outline { get => Style.Outline; init => Style = Style with { Outline = value }; }
    public bool Mirror { get => Style.Mirror; init => Style = Style with { Mirror = value }; }
    public bool PhysicalShadow { get => Style.PhysicalShadow; init => Style = Style with { PhysicalShadow = value }; }
    public bool AvoidCursor { get => Style.AvoidCursor; init => Style = Style with { AvoidCursor = value }; }
    public float Shrink { get => Style.Shrink; init => Style = Style with { Shrink = value }; }
    public float Blur { get => Style.Blur; init => Style = Style with { Blur = value }; }
    public float LightAngle { get => Style.LightAngle; init => Style = Style with { LightAngle = value }; }
    public float Softness { get => Style.Softness; init => Style = Style with { Softness = value }; }
    public float Shadow { get => Style.Shadow; init => Style = Style with { Shadow = value }; }
    public WebcamPlacement? Fixed { get => Style.Fixed; init => Style = Style with { Fixed = value }; }
    public float? Size { get => Style.Size; init => Style = Style with { Size = value }; }

    public WebcamPlacement At(double sourceTime)
    {
        if (Fixed is { } position) return position with { Size = Size ?? position.Size };
        int lo = 0, hi = Keys.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (Keys[mid].Time <= sourceTime) lo = mid + 1;
            else hi = mid;
        }
        var a = Keys[Math.Max(0, lo - 1)];
        var p = a.Placement;
        if (lo > 0 && lo < Keys.Length)
        {
            var b = Keys[lo];
            float u = (float)((sourceTime - a.Time) / (b.Time - a.Time));
            p = new(float.Lerp(p.X, b.Placement.X, u), float.Lerp(p.Y, b.Placement.Y, u),
                float.Lerp(p.Size, b.Placement.Size, u));
        }
        return p with { Size = Size ?? p.Size };
    }

    internal bool Valid()
    {
        if ((Path == null ? Replacement == null : string.IsNullOrWhiteSpace(Path)) ||
            Replacement is { Valid: false } || Duration <= 0 || !double.IsFinite(Duration) ||
            Keys is not { Length: > 0 } || Keys[0].Time != 0 || !Style.Valid) return false;
        double last = -1;
        foreach (var k in Keys)
        {
            if (!(k.Time > last && k.Time <= Duration) || !k.Placement.Valid) return false;
            last = k.Time;
        }
        return true;
    }
}
