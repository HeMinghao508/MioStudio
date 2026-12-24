using System.Text.Json.Serialization;

namespace MioStudio.Core;

public sealed record FrameBorder
{
    public static readonly FrameBorder Off = new();
    public const string DefaultColor = "#67676B";
    // Visible width inside the contour at a 1080 px canvas short edge.
    public const float MinWidth = .5f, MaxWidth = 12, DefaultWidth = 1.5f, DefaultOpacity = 1;
    public bool Enabled { get; init; }
    public float Width
    {
        get;
        init => field = float.IsFinite(value) ? Math.Clamp(value, MinWidth, MaxWidth) : DefaultWidth;
    } = DefaultWidth;
    public float Opacity
    {
        get;
        init => field = float.IsFinite(value) ? Math.Clamp(value, 0, 1) : DefaultOpacity;
    } = DefaultOpacity;
    public string Color
    {
        get;
        init => field = ParseColor(value) ?? DefaultColor;
    } = DefaultColor;

    internal static string? ParseColor(string? text)
    {
        var hex = text.AsSpan().Trim();
        if (hex.StartsWith("#")) hex = hex[1..];
        if (hex.Length != 6) return null;
        foreach (var c in hex)
            if (!char.IsAsciiHexDigit(c)) return null;
        return "#" + hex.ToString().ToUpperInvariant();
    }
}

public record SceneStyle
{
    internal static readonly (string Name, double Ratio)[] FixedRatios =
        [("16:9", 16d / 9), ("16:10", 1.6), ("4:3", 4d / 3), ("1:1", 1), ("9:16", 9d / 16), ("4:5", .8), ("21:9", 21d / 9)];

    // Zero keeps the original recording aspect. Crop only affects the source rectangle.
    public double Aspect { get; init; }
    public string Background { get; init; } = "wallpaper";
    public string Color { get; init; } = "#6047DF";
    public string Color2 { get; init; } = "#FD9887";
    public string? ImagePath { get; init; }
    public const string DefaultWallpaper = "DeepSea";
    public string? Wallpaper { get; init; } = DefaultWallpaper;
    public float Padding { get; init; } = .067f;
    public float Radius { get; init; } = 24;
    public float Shadow { get; init; } = .55f;
    public bool PhysicalShadow { get; init; }
    public const float DefaultLightAngle = 333;
    public const float DefaultShadowLength = 96, MaxShadowLength = 240;
    public float LightAngle { get; init; } = DefaultLightAngle;
    // Same units as Radius: pixels at a canvas short edge of 1080.
    public float ShadowLength { get; init; } = DefaultShadowLength;
    public float Softness { get; init; } = 1;
    // Keep the flat keys used by existing project files and presets.
    [JsonIgnore] internal FrameBorder Outline { get; init; } = FrameBorder.Off;
    public bool Border { get => Outline.Enabled; init => Outline = Outline with { Enabled = value }; }
    public string BorderColor { get => Outline.Color; init => Outline = Outline with { Color = value }; }
    public float BorderWidth { get => Outline.Width; init => Outline = Outline with { Width = value }; }
    public float BorderOpacity { get => Outline.Opacity; init => Outline = Outline with { Opacity = value }; }

    public float CropLeft { get; init; }
    public float CropRight { get; init; }
    public float CropTop { get; init; }
    public float CropBottom { get; init; }
    // null = free selection, zero = original source ratio, positive = fixed ratio.
    public double? CropAspect { get; init; }

    internal bool ValidCrop => CropAspect is null or 0 or >= .05 and <= 20 &&
        CropLeft >= 0 && CropRight >= 0 && CropLeft + CropRight < 1 &&
        CropTop >= 0 && CropBottom >= 0 && CropTop + CropBottom < 1;

    internal SceneStyle FitCropToSource(double sourceAspect)
    {
        if (CropAspect is not double locked) return this;
        double ratio = locked == 0 ? 1 : locked / sourceAspect;
        double width = 1d - CropLeft - CropRight, height = 1d - CropTop - CropBottom;
        if (Math.Abs(width - height * ratio) < 1e-7) return this;

        // Preserve the fraction of the largest fitting rectangle and the position
        // within its travel. An edge-aligned crop stays on that edge on wider inputs.
        double extent = Math.Max(width, height);
        double w = extent * Math.Min(1, ratio), h = extent * Math.Min(1, 1 / ratio);
        // With no recorded travel on an axis, anchor at the lower left.
        static double Offset(double start, double end, double room) => start > 0 ? room * (start / (start + end)) : 0;
        double left = Offset(CropLeft, CropRight, 1 - w);
        double bottom = Offset(CropBottom, CropTop, 1 - h);
        return this with
        {
            CropLeft = (float)left, CropRight = (float)(1 - w - left),
            CropTop = (float)(1 - h - bottom), CropBottom = (float)bottom
        };
    }
}
// Persisted numeric IDs are independent of the order in the settings panel.
public enum MotionMode { Smooth = 0, LegacySmooth = 1, Responsive = 2, Fast = 3 }

internal readonly record struct MotionProfile(double Duration, float Tracking, float SafeArea,
    float Smooth, float Sway, float CursorBlur)
{
    public static readonly MotionMode[] Presets = [MotionMode.Fast, MotionMode.Smooth, MotionMode.Responsive];

    public static MotionProfile For(MotionMode mode) => mode switch
    {
        // Fast pans use the same measured clock as Fast zooms. The follow
        // curve already supplies the acceleration around the first 150 ms.
        MotionMode.Fast => new(1d / ZoomClip.DefaultTransition, 1f, .48f, .55f, .32f, .44f),
        MotionMode.LegacySmooth => new(1.22, .78f, .44f, .93f, .17f, .66f),
        MotionMode.Responsive => new(.72, 1.38f, .32f, .37f, .54f, .33f),
        _ => new(1, 1, .50f, .63f, .28f, .47f)
    };
}

public record CameraStyle(float Blur = 2f, float SafeArea = .50f, bool Connect = true, MotionMode Motion = MotionMode.Smooth)
{
    public const float MaxBlur = 5;

    // Older projects may contain a dormant set of overrides. Opening a settings
    // panel must never turn these on or change the saved preset.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CameraTuning? Tuning { get; init => field = value?.Valid == true ? value : null; }
    internal CameraTuning? ActiveTuning => Tuning?.Enabled == true ? Tuning : null;
    internal float EffectiveSafeArea => Math.Clamp(ActiveTuning?.SafeArea ?? SafeArea, CameraTuning.MinArea, CameraTuning.MaxArea);
    internal double ConnectionGap => ActiveTuning?.ConnectionGap ?? CameraTuning.DefaultConnectionGap;
    internal float TrackingRate => (ActiveTuning?.Tracking ?? 1f) * MotionProfile.For(Motion).Tracking;
    internal float CurveBias => ActiveTuning?.Bias ?? 0f;
}

public record ShortcutStyle(string Animation = "dissolve", string Position = "auto", float Size = 1, float Hold = 1,
    bool IslandStroke = true, string IslandColor = "#39393C")
{
    // A missing value preserves the original size-dependent placement.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? IslandTopMargin { get; init; }
    public const int MaxIslandTopMargin = 300;
    internal bool Valid => Size is >= .4f and <= 3 && Hold is >= .2f and <= 5 &&
        IslandTopMargin is null or (>= 0 and <= MaxIslandTopMargin);
    [JsonIgnore] public bool SuppressMotionBlur { get; init; }
}
public record ActionSounds(bool Mouse = false, bool Keyboard = false, string Preset = "classic",
    float MouseVolume = 1, float KeyboardVolume = .8f)
{
    internal bool Valid => MouseVolume is >= 0 and <= 1 && KeyboardVolume is >= 0 and <= 1;
}

public record CursorStyle
{
    public bool Visible { get; init; } = true;
    public string Style { get; init; } = "tahoe";
    public bool Shadow { get; init; } = true;
    public float Size { get; init; } = 3.1f;
    public float Smooth { get; init; } = MotionProfile.For(MotionMode.Smooth).Smooth;
    public float Blur { get; init; } = MotionProfile.For(MotionMode.Smooth).CursorBlur;
    public string Effect { get; init; } = "none";
    public bool ShowKeys { get; init; }
    public bool UseReal { get; init; } = true;
    public bool OriginalPrimary { get; init; }
    public bool FilterChanges { get; init; } = true;
    public float Sharpness { get; init; } = .56f;
    public float Press { get; init; } = 2f / 3.5f;
    public int PressDurationMs { get; init; } = 290;
    public float Sway { get; init; } = MotionProfile.For(MotionMode.Smooth).Sway;

    public CursorReplacement[] Library { get; init; } = [];
}

public record CursorReplacement(string Fingerprint, CursorAsset Image);
