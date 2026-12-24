namespace MioStudio.Core;

public record Preferences
{
    public bool English { get; set; }
    public string Theme { get; set; } = "dark";
    public string[] Recent { get; set; } = [];
    public string[] Pinned { get; set; } = [];
    public int CaptureFps { get; set; } = 60;
    public int Countdown { get; set; } = 3;
    public bool ShowAllKeysOnCapture { get; set; }
    public WebcamPlacement Webcam { get; set; } = WebcamPlacement.Default;
    public float WebcamRoundness { get; set; } = WebcamTrack.DefaultRoundness;
    public float WebcamMargin { get; set; } = WebcamTrack.DefaultMargin;
    public bool WebcamMirror { get; set; }
    public int PreviewWidth { get; set; } = 1280;
    public int PreviewDivisor { get; set; }
    public int PreviewRate { get; set; } = 60;
    public MotionMode Motion { get; set; } = MotionMode.Fast;
    public bool UseDefaultPreset { get; init; }
    public bool MotionOverridden { get; set; }
    public Dictionary<int, AnnotationLook> AnnotationStyles { get; set; } = [];
    public Dictionary<string, DrawingDefaults> DrawingTools { get; set; } = [];
    public Dictionary<string, string> EditorShortcuts { get; set; } = [];
    public bool PausedBlur { get; set; } = true;
    public int InterfaceScale { get; set; } = 100;
    public double? InspectorWidth { get; set; }
    public double? TimelineHeight { get; set; }
    public Dictionary<string, int> TrackHeights { get; set; } = [];
    public Dictionary<string, StylePreset> Styles { get; set; } = [];
    public string? Model { get; set; }
    public string Language { get; set; } = "auto";
    internal const double ShortestPause = .30, LongestPause = 3, DefaultPause = .60;
    internal const double ShortestGap = .12, LongestGap = .60, DefaultGap = .22;
    public double MinimumPause { get; set; } = DefaultPause;
    public double KeepGap { get; set; } = DefaultGap;

    // Leave at least 50 ms to trim at the threshold, even after editing by hand.
    internal static double GapLimit(double pause) => Math.Min(LongestGap, Math.Round(pause - .05, 2));

    internal static Preferences ForNewUser()
    {
        var look = StylePreset.NoPadding.Webcam!;
        var placement = look.Fixed ?? WebcamPlacement.Default;
        return new()
        {
            UseDefaultPreset = true, Motion = StylePreset.ForImports.Camera!.Motion,
            Webcam = placement with { Size = look.Size ?? placement.Size },
            WebcamMargin = look.Margin, WebcamRoundness = look.Roundness, WebcamMirror = look.Mirror
        };
    }

    // Older profiles lack a sequence. For ties keep the last stored entry first.
    internal IEnumerable<KeyValuePair<string, StylePreset>> SavedPresets() =>
        Styles.Reverse().OrderByDescending(pair => pair.Value.SavedOrder);

    internal StylePreset? PersonalRecordingStyle() => SavedPresets()
        .Select(pair => pair.Value).FirstOrDefault(style => StylePreset.IsNoPaddingName(style.Name));

    internal Project ApplyToNewProject(Project project, bool recording = false)
    {
        if (!recording && !UseDefaultPreset) return project.WithMotion(Motion);
        var preset = recording ? PersonalRecordingStyle() ?? StylePreset.NoPadding : StylePreset.ForImports;
        var styled = preset.Apply(project);
        // Automatic styling must not pin a moving camera over the recorded path.
        // Applying a preset explicitly in the editor does restore its fixed placement.
        if (project.Webcam is { } capture && styled.Webcam is { } camera)
            styled = styled with { Webcam = camera with { Fixed = capture.Fixed, Size = capture.Size } };
        // Reapplying a matching motion mode would discard custom sway, blur and smoothing.
        if (recording)
            return MotionOverridden && Motion != styled.Camera.Motion ? styled.WithMotion(Motion) : styled;
        return MotionOverridden || Motion != styled.Camera.Motion ? styled.WithMotion(Motion) : styled;
    }

    internal static IReadOnlyList<int> CaptureRates { get; } = [30, 60];
    internal static IReadOnlyList<int> Countdowns { get; } = [0, 3, 5, 10];
    internal static IReadOnlyList<int> PreviewRates { get; } = [15, 24, 30, 60];
    internal static IReadOnlyList<int> PreviewDivisors { get; } = [0, 1, 2, 4, 8];
    internal static IReadOnlyList<int> InterfaceScales { get; } = [80, 90, 100, 110, 120, 135];

    internal void Normalize()
    {
        RecentProjects.Normalize(this);
        if (!Webcam.Valid) Webcam = WebcamPlacement.Default;
        if (WebcamRoundness is not (>= 0 and <= 1)) WebcamRoundness = WebcamTrack.DefaultRoundness;
        if (WebcamMargin is not (>= 0 and <= WebcamTrack.MaxMargin)) WebcamMargin = WebcamTrack.DefaultMargin;
        Styles ??= [];
        foreach (var (key, style) in Styles.ToArray())
        {
            if (style == null) Styles.Remove(key);
            else Styles[key] = style.RestoreLegacyFraming();
        }
        AnnotationStyles ??= [];
        DrawingTools ??= [];
        foreach (var (key, look) in AnnotationStyles.ToArray())
            if (look == null) AnnotationStyles.Remove(key);
        foreach (var (key, defaults) in DrawingTools.ToArray())
            if (defaults?.Look == null || defaults.Loupe is { Valid: false }) DrawingTools.Remove(key);
        EditorShortcuts ??= [];
        TrackHeights ??= [];
        if (!MotionProfile.Presets.Contains(Motion)) Motion = MotionMode.Smooth;
        if (!PreviewDivisors.Contains(PreviewDivisor)) PreviewDivisor = 0;
        if (!PreviewRates.Contains(PreviewRate)) PreviewRate = 60;
        PreviewWidth = Math.Clamp(PreviewWidth, 160, 4096);
        InterfaceScale = Math.Clamp(InterfaceScale, InterfaceScales[0], InterfaceScales[^1]);
        if (!CaptureRates.Contains(CaptureFps)) CaptureFps = 60;
        if (!Countdowns.Contains(Countdown)) Countdown = 3;
        MinimumPause = MinimumPause is >= ShortestPause and <= LongestPause ? Math.Round(MinimumPause, 2) : DefaultPause;
        KeepGap = KeepGap is >= ShortestGap and <= LongestGap ? Math.Min(Math.Round(KeepGap, 2), GapLimit(MinimumPause)) : DefaultGap;
        if (Language is not ("auto" or "zh" or "en")) Language = "auto";
        if (Theme is not ("light" or "system" or "dark")) Theme = "dark";
    }
}
