namespace MioStudio.Core;

// Framing and presentation travel together. Media, cuts and visibility of
// captured information always stay with the receiving project.
public sealed record StylePreset(SceneStyle? Scene = null, CursorStyle? Cursor = null,
    CameraStyle? Camera = null, CaptionStyle? Captions = null, ActionSounds? Sounds = null,
    ShortcutStyle? Shortcuts = null, string? Name = null)
{
    // Preserve the existing appearance of imported videos independently of
    // the recording preset and of defaults used to read older project files.
    internal static StylePreset ForImports { get; } = new(
        Scene: new()
        {
            Wallpaper = "Midnight", Color = "#FF93C2", Color2 = "#5ABFFF",
            Padding = .059577662f, Radius = 15, Shadow = .7602996f,
            PhysicalShadow = true, LightAngle = 317, ShadowLength = 35, Softness = 1.9203496f,
            Border = true, BorderColor = "#5C5C5C", BorderWidth = 1.3f, BorderOpacity = 1
        },
        Cursor: new()
        {
            Size = 2, Smooth = .63f, Blur = .3f, Sway = 1, Sharpness = .75f,
            Press = .62f, PressDurationMs = 335, UseReal = false
        },
        Camera: new(Blur: 3, Motion: MotionMode.Smooth),
        Captions: new() { Card = new(56, "#19191B", .8772853f, 1) },
        Sounds: new(Mouse: true, MouseVolume: .5f),
        Shortcuts: new(Size: .9f, Hold: .8f))
    {
        IncludesFraming = true, Voice = VoiceEnhancement.Off,
        Webcam = new()
        {
            Fixed = new(0, 1, .36f), Size = .3f, Margin = 35, Roundness = 1,
            Outline = new() { Enabled = true, Color = "#FFFFFF", Width = 1, Opacity = .1f },
            Mirror = false, AvoidCursor = true, Shrink = .3f, Blur = 2,
            PhysicalShadow = true, LightAngle = 325, Softness = 1, Shadow = .5f
        }
    };

    internal const string NoPaddingChinese = "无留白", NoPaddingEnglish = "No padding";
    internal static bool IsNoPaddingName(string? name)
    {
        var label = name?.Trim();
        return label == NoPaddingChinese || string.Equals(label, NoPaddingEnglish, StringComparison.OrdinalIgnoreCase);
    }

    internal static StylePreset NoPadding { get; } = ForImports with
    {
        Scene = ForImports.Scene! with { Padding = 0, Border = false, BorderWidth = .5f },
        Cursor = ForImports.Cursor! with { Smooth = .37f },
        Camera = new(Blur: 3, SafeArea: .32f, Motion: MotionMode.Responsive)
        {
            Tuning = new(Enabled: true, Tracking: .5f)
        },
        Webcam = ForImports.Webcam! with { Roundness = .45f },
        Voice = null
    };

    // A profile-local sequence keeps rapid saves ordered even if the system clock changes.
    public long SavedOrder { get; init; }
    // Older saves wrote zeroes for framing. Only an explicit capture can mean
    // "original canvas, uncropped" rather than "leave the current framing alone".
    public bool IncludesFraming { get; init; }
    public WebcamStyle? Webcam { get; init; }
    // Keep the older border-only representation readable by previous versions.
    public FrameBorder? WebcamBorder { get => Webcam?.Outline ?? field; init; }
    public VoiceEnhancement? Voice { get; init; }

    // Pre-framing saves lost the rectangle. Accept only an exact supported
    // ratio name, never a substring or a name on a newly saved preset.
    internal StylePreset RestoreLegacyFraming()
    {
        if (IncludesFraming || Name == null || Scene is not { Aspect: 0, CropAspect: null,
                CropLeft: 0, CropRight: 0, CropTop: 0, CropBottom: 0 }) return this;
        string label = Name.Trim().Replace('比', ':').Replace('：', ':');
        double ratio = SceneStyle.FixedRatios.FirstOrDefault(r => r.Name == label).Ratio;
        return ratio == 0 ? this : this with
        {
            IncludesFraming = true, Scene = Scene with { Aspect = ratio, CropAspect = ratio }
        };
    }

    public static StylePreset Take(Project p, string? name = null) => new(
        p.Scene with { ImagePath = null },
        p.Cursor with { Library = [], OriginalPrimary = false, ShowKeys = false, UseReal = false, Visible = true },
        p.Camera, p.CaptionStyle, p.Sounds, p.Shortcuts with { SuppressMotionBlur = false }, name)
        { IncludesFraming = true, Webcam = p.Webcam?.Style ?? p.PendingWebcamStyle, Voice = p.Microphone?.Voice };

    public Project Apply(Project p)
    {
        var scene = p.Scene;
        if (Scene != null)
            scene = scene with
            {
                Outline = Scene.Outline,
                Background = Scene.Background == "image" ? scene.Background : Scene.Background,
                ImagePath = Scene.Background == "image" ? scene.ImagePath : null,
                Wallpaper = Scene.Background == "wallpaper" ? Scene.Wallpaper : scene.Wallpaper,
                Color = Scene.Color,
                Color2 = Scene.Color2,
                Padding = Scene.Padding,
                Radius = Scene.Radius,
                Shadow = Scene.Shadow,
                PhysicalShadow = Scene.PhysicalShadow,
                ShadowLength = Scene.ShadowLength,
                Softness = Scene.Softness,
                LightAngle = Scene.LightAngle
            };
        if (IncludesFraming && Scene is { ValidCrop: true, Aspect: 0 or >= .05 and <= 20 })
        {
            var frame = Scene.FitCropToSource((double)p.Width / p.Height);
            if (frame.ValidCrop)
            {
                scene = scene with
                {
                    Aspect = frame.Aspect,
                    CropAspect = frame.CropAspect,
                    CropLeft = frame.CropLeft, CropRight = frame.CropRight,
                    CropTop = frame.CropTop, CropBottom = frame.CropBottom
                };
            }
        }
        var inset = p.Webcam;
        var pending = p.PendingWebcamStyle;
        if (Webcam is { Valid: true })
        {
            if (inset == null) pending = Webcam;
            else inset = inset with { Style = Webcam };
        }
        else if (Webcam == null && WebcamBorder != null && inset != null)
            inset = inset with { Outline = WebcamBorder };
        var result = p with
        {
            Webcam = inset, PendingWebcamStyle = pending,
            Camera = Camera ?? p.Camera,
            CaptionStyle = Captions ?? p.CaptionStyle,
            Microphone = p.Microphone is { } mic && Voice is { Valid: true } ? mic with { Voice = Voice } : p.Microphone,
            // Presets written before action sounds were supported leave the mix alone.
            Sounds = Sounds is { Valid: true } ? Sounds : p.Sounds,
            Shortcuts = Shortcuts is { Valid: true } ? Shortcuts : p.Shortcuts,
            Cursor = Cursor == null ? p.Cursor : Cursor with
            {
                Visible = p.Cursor.Visible,
                UseReal = p.Cursor.UseReal,
                ShowKeys = p.Cursor.ShowKeys,
                OriginalPrimary = p.Cursor.OriginalPrimary,
                Library = p.Cursor.Library
            }
        };
        // Reframe marks through the same path as a manual canvas change.
        return result.WithScene(scene);
    }
}

// Only transfer compatible styling. Never apply text size as stroke thickness.
public sealed record AnnotationLook(string Color, float Glow, float Shadow, bool Animate,
    bool? Rounded = null, float? Stroke = null, float? FontSize = null,
    float ShadowSoftness = Annotation.DefaultShadowSoftness, float ShadowDistance = Annotation.DefaultShadowDistance)
{
    public static AnnotationLook Take(Annotation a) =>
        new(a.Color, a.Glow, a.Shadow, a.Animate, Annotation.IsBox(a.Kind) ? a.Rounded : null,
            a.Kind != "text" && Annotation.SupportsStyle(a.Kind) ? a.Size : null,
            a.Kind == "text" ? a.Size : null, a.ShadowSoftness, a.ShadowDistance);

    public Annotation Apply(Annotation a) => a with
    {
        Color = Color, Glow = Glow, Shadow = Shadow, Animate = Animate,
        ShadowSoftness = ShadowSoftness, ShadowDistance = ShadowDistance,
        Size = a.Kind == "text" ? FontSize ?? a.Size : Stroke ?? a.Size,
        Rounded = Annotation.IsBox(a.Kind) && Rounded.HasValue ? Rounded.Value : a.Rounded
    };
}

// Per-tool memory is independent of the four named slots and contains no
// project text, position, media, direction or time range.
public sealed record DrawingDefaults(AnnotationLook Look, float? Width = null, float? Height = null,
    SpotlightStyle? Light = null, LoupeStyle? Loupe = null)
{
    public Annotation Apply(Annotation fresh)
    {
        var mark = Look.Apply(fresh);
        if (fresh.Kind == "loupe" && Loupe is { Valid: true })
            mark = mark with { Loupe = Loupe };
        if (fresh.Kind == "spotlight" && Light != null)
            mark = mark with { Spot = Light with { Follow = fresh.Light.Follow && Light.Follow } };
        return mark with
        {
            Width = Width is > 0 and <= 1 ? Width.Value : fresh.Width,
            Height = Height is > 0 and <= 1 ? Height.Value : fresh.Height
        };
    }
}
