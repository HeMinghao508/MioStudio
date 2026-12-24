using System.Text.Json.Serialization;

namespace MioStudio.Core;

public record VideoClip(double In, double Out, double Speed = 1)
{
    public const double MinSpeed = .25, MaxSpeed = 20;
    [JsonIgnore] public double Duration => (Out - In) / Speed;
}
public sealed record VoiceEnhancement(bool Enabled = false, float Strength = VoiceEnhancement.DefaultStrength)
{
    public const float DefaultStrength = .7f;
    public static VoiceEnhancement Off { get; } = new();
    [JsonIgnore] public bool Valid => Strength is >= 0 and <= 1;
    [JsonIgnore] public bool Active => Enabled && Strength > 0 && Valid;
}
// Both recorded sources use the video's edit list. Only imported audio has
// independent timeline coordinates and only the microphone owns voice effects.
public sealed record MicrophoneTrack(string Path, double Volume = 1)
{
    public const double MaxVolume = 4;
    public bool Muted { get; init; }
    [JsonIgnore] public double Gain => Muted ? 0 : Volume;
    public VoiceEnhancement Voice { get; init; } = VoiceEnhancement.Off;
}
public record AudioClip(string Path, double Start, double In, double Out, double Volume = 1, double Speed = 1, double SourceDuration = 0)
{
    [JsonIgnore] public double End => Start + (Out - In) / Speed;
}
public record ZoomClip(double Start, double End, float Scale = 1.8f, float X = .5f, float Y = .5f,
    bool Follow = true, float Transition = ZoomClip.DefaultTransition, double? ExitTransition = null)
{
    public const float DefaultTransition = 1.522575f;
    public const double MinTransition = .04;
    // Older projects could set longer values on long layers.
    [JsonIgnore] public double MaxTransition => Math.Max(5, Math.Max(Timing.In, Timing.Out));

    // Transition remains the on-disk entrance field for existing projects.
    [JsonIgnore] public (double In, double Out) Timing => TimingFor(MotionMode.Smooth);
    public (double In, double Out) TimingFor(MotionMode motion)
    {
        // Durations live on the edit clock. Trimming a layer only changes
        // where to aim, never the speed of the move to or from that target.
        double enter = Math.Max(MinTransition, Transition * (ExitTransition.HasValue ? 1 : MotionProfile.For(motion).Duration));
        double leave = Math.Max(MinTransition, ExitTransition ?? (motion == MotionMode.Fast ? enter : enter * 2 / 3));
        return (enter, leave);
    }

    public (double In, double Out) TimingFor(CameraStyle camera)
    {
        var preset = TimingFor(camera.Motion);
        return ExitTransition == null && camera.ActiveTuning is { } adjustments
            ? adjustments.Stretch(preset) : preset;
    }

    public ZoomClip WithTiming(bool entering, double seconds, MotionMode motion = default) =>
        WithTiming(entering, seconds, new CameraStyle(Motion: motion));

    public ZoomClip WithTiming(bool entering, double seconds, CameraStyle camera)
    {
        var (start, finish) = TimingFor(camera);
        double limit = Math.Max(MaxTransition, Math.Max(start, finish));
        if (entering) start = Math.Clamp(seconds, MinTransition, limit);
        else finish = Math.Clamp(seconds, MinTransition, limit);
        // An explicit exit is also the persisted marker for an absolute pair.
        return this with { Transition = (float)start, ExitTransition = finish };
    }

    public ZoomClip UsePresetTiming() => this with { Transition = DefaultTransition, ExitTransition = null };
}
// Normalized offsets travel with a cue during a move or a change of speed.
public readonly record struct CaptionBeat(int Offset, double Fraction);
public record Caption(double Start, double End, string Text)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CaptionBeat[]? Beats { get; init; }
}

public record CaptionLook(float Size, string Color, float Y, float Background)
{
    // An unset sliding card follows the text contrast, including in legacy projects.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BackgroundColor
    {
        get;
        init => field = FrameBorder.ParseColor(value);
    }
}
public record CaptionStyle(float Size = 42, string Color = "#FFFFFF", float Y = .88f, float Background = .68f)
    : CaptionLook(Size, Color, Y, Background)
{
    // Old projects used WordSlide for both selecting the style and splitting the cue.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Slide { get; init; }
    [JsonIgnore]
    public bool IsSliding => Slide ?? WordSlide;
    public bool WordSlide { get; init; }
    public CaptionLook Card { get; init; } = new(90, "#19191B", .65f, 1);
}
public sealed record AnnotationFrame(double Aspect, float X, float Y, float Width, float Height)
{
    // Older reference frames implicitly used the project's current padding.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? Padding { get; init; }
}
public record Annotation(double Start, double End, string Kind, string Text = "", float X = .5f, float Y = .5f,
    float Width = .25f, float Height = .18f, string Color = Annotation.DefaultColor, float Size = 0, bool Animate = true)
{
    public const string DefaultColor = "#FFCE53";
    public const float DefaultStroke = 2;
    public const float DefaultFontSize = 56;
    public const float DefaultGlow = .2f, DefaultShadow = .5f;
    // Pixels at a 1080 px short edge. Older marks used a fixed 6 px blur and drop.
    public const float DefaultShadowSoftness = 6, MaxShadowSoftness = 32;
    public const float DefaultShadowDistance = 6, MaxShadowDistance = 64;
    public static bool IsBox(string kind) => kind is "rect" or "dashed";
    public static bool SupportsStyle(string kind) => IsBox(kind) || kind is "text" or "arrow" or "line" or "ellipse";

    public float Size { get; init; } = Size != 0 ? Size : Kind == "text" ? DefaultFontSize : DefaultStroke;
    public bool ReverseX { get; init; }
    public bool ReverseY { get; init; }
    public bool Rounded { get; init; }
    public float Glow { get; init; } = SupportsStyle(Kind) ? DefaultGlow : 0;
    public float Shadow { get; init; } = SupportsStyle(Kind) ? DefaultShadow : 0;
    public float ShadowSoftness
    {
        get;
        init => field = float.IsFinite(value) ? Math.Clamp(value, 0, MaxShadowSoftness) : DefaultShadowSoftness;
    } = DefaultShadowSoftness;
    public float ShadowDistance
    {
        get;
        init => field = float.IsFinite(value) ? Math.Clamp(value, 0, MaxShadowDistance) : DefaultShadowDistance;
    } = DefaultShadowDistance;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LoupeStyle? Loupe { get; init; }
    [JsonIgnore] public LoupeStyle Glass => Loupe ?? LoupeStyle.Default;

    public SpotlightStyle? Spot { get; init; }
    // Keep the exact drawn bounds, even when a narrower canvas must fit a mark in the margin.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AnnotationFrame? OriginalFrame { get; init; }
    // Older projects used a static rounded hole.
    [JsonIgnore] public SpotlightStyle Light => Spot ?? SpotlightStyle.Legacy;
}

public record SpotlightStyle(string Shape = "circle", bool Follow = true, float Darkness = .7f, float Feather = .22f, float Speed = 1)
{
    internal static readonly SpotlightStyle Legacy = new("rect", false);
}

// Circular lens diameter is the annotation width in unzoomed canvas units.
// Its optical power and the speed of the underlying camera are independent.
public sealed record LoupeStyle(float Zoom = 2, float Refraction = .72f, float Shadow = .48f, bool Follow = false)
{
    public const float MinZoom = 1, MaxZoom = 6;
    public static readonly LoupeStyle Default = new();
    internal bool Valid => Zoom is >= MinZoom and <= MaxZoom && Refraction is >= 0 and <= 1 && Shadow is >= 0 and <= 1;
}
