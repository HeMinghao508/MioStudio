using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace MioStudio.Core;

public record Project
{
    public int Version { get; init; } = 1;
    public required string Source { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public double Fps { get; init; }
    public double SourceDuration { get; init; }
    public bool HasAudio { get; init; }
    public bool SystemAudio { get; init; }
    public double Volume { get; init; } = 1;
    public bool SourceMuted { get; init; }
    [JsonIgnore] public double SourceGain => HasAudio && !SourceMuted ? Volume : 0;
    public MicrophoneTrack? Microphone { get; init; }
    public VideoClip[] Clips { get; init; } = [];
    public AudioClip[] Audio { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MusicDucking? Ducking { get; init; }
    public ZoomClip[] Zooms { get; init; } = [];
    public Caption[] Captions { get; init; } = [];
    public Annotation[] Annotations { get; init; } = [];
    public SceneStyle Scene { get; init; } = new();
    public CursorStyle Cursor { get; init; } = new();
    public ShortcutStyle Shortcuts { get; init; } = new();
    // A visibility decision for this take must never travel with an appearance preset.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShowAllKeys { get; init; }
    [JsonIgnore] internal KeyEvent[] DisplayedKeys =>
        ShowAllKeys && Pointer.DisplayKeys is { Length: > 0 } keys ? keys : Pointer.Keys;
    public ActionSounds Sounds { get; init; } = new();
    public WebcamTrack? Webcam { get; init; }
    // A preset can precede adding the first inset to an imported video.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WebcamStyle? PendingWebcamStyle { get; init; }
    public CameraStyle Camera { get; init; } = new();
    public CaptionStyle CaptionStyle { get; init; } = new();
    public string? PointerPath { get; init; }
    [JsonIgnore] public PointerTrack Pointer { get; init; } = PointerTrack.Empty;
    // Editing replaces the clip array. Appearance edits, undo snapshots and
    // render workers can share the same timing index without retaining a project.
    private static readonly ConditionalWeakTable<VideoClip[], double[]> Timelines = new();
    private double[] Boundaries => Timelines.GetValue(Clips, static clips =>
    {
        var starts = new double[clips.Length + 1];
        for (int i = 0; i < clips.Length; i++) starts[i + 1] = starts[i] + clips[i].Duration;
        return starts;
    });
    [JsonIgnore] public double Duration => Clips.Length == 1 ? Clips[0].Duration : Boundaries[^1];
    [JsonIgnore] public double Aspect => Scene.Aspect > 0 ? Scene.Aspect : (double)Width / Height;

    public Project WithWebcamReplacement(WebcamReplacement? media)
    {
        if (media == null)
            return this with { Webcam = Webcam?.Path == null ? null : Webcam with { Replacement = null } };
        var track = Webcam ?? new WebcamTrack(null, SourceDuration, [new(0, WebcamPlacement.Default)])
        {
            Style = PendingWebcamStyle ?? new() { AvoidCursor = Pointer.Samples.Length > 0 }
        };
        return this with { Webcam = track with { Replacement = media, Visible = true }, PendingWebcamStyle = null };
    }

    // The cropped recording is centered and fitted uniformly inside the canvas padding.
    public (double Width, double Height) FittedVideo(double width, double height) =>
        FittedVideo(width, height, CanvasPadding);

    private float CanvasPadding => Math.Clamp(Scene.Padding, 0, .48f);

    private (double Width, double Height) FittedVideo(double width, double height, float padding)
    {
        double inset = padding * Math.Min(width, height);
        double w = Width * (1 - Scene.CropRight - Scene.CropLeft);
        double h = Height * (1 - Scene.CropBottom - Scene.CropTop);
        double scale = Math.Min((width - 2 * inset) / w, (height - 2 * inset) / h);
        return (w * scale, h * scale);
    }

    public Project WithAspect(double ratio) => WithScene(Scene with { Aspect = ratio });
    public Project WithPadding(float padding) => WithScene(Scene with { Padding = padding });

    internal Project WithScene(SceneStyle scene)
    {
        if (scene == Scene) return this;
        var next = this with { Scene = scene };
        if (Annotations.Length == 0 || (Aspect == next.Aspect && CanvasPadding == next.CanvasPadding)) return next;
        return next with { Annotations = Array.ConvertAll(Annotations, a => next.Reframe(a, this)) };
    }

    internal Annotation Reframe(Annotation mark, Project from)
    {
        if (from.Aspect == Aspect && from.CanvasPadding == CanvasPadding) return mark;
        // Always project from the original drawing. A move or resize establishes a new
        // reference, while dragging the padding slider back and forth loses no precision.
        var origin = mark.OriginalFrame;
        if (origin is { Padding: null }) origin = origin with { Padding = from.CanvasPadding };
        if (origin == null || ProjectFrame(origin, from.Aspect, from.CanvasPadding) !=
            (mark.X, mark.Y, mark.Width, mark.Height))
            origin = new(from.Aspect, mark.X, mark.Y, mark.Width, mark.Height) { Padding = from.CanvasPadding };
        var box = ProjectFrame(origin, Aspect, CanvasPadding);
        return mark with
        {
            X = box.X, Y = box.Y, Width = box.Width, Height = box.Height,
            OriginalFrame = origin.Aspect == Aspect && origin.Padding == CanvasPadding ? null : origin
        };
    }

    (float X, float Y, float Width, float Height) ProjectFrame(AnnotationFrame origin, double aspect, float padding)
    {
        if (aspect == origin.Aspect && padding == origin.Padding)
            return (origin.X, origin.Y, origin.Width, origin.Height);
        // Both fits use the same crop. Cropping alone still changes only the recording.
        double sy = FittedVideo(aspect, 1, padding).Height / FittedVideo(origin.Aspect, 1, origin.Padding!.Value).Height;
        double sx = sy * origin.Aspect / aspect;
        double w = origin.Width * sx, h = origin.Height * sy;
        double fit = Math.Max(1, Math.Max(w, h));
        w /= fit;
        h /= fit;
        double x = Math.Clamp(.5 + (origin.X - .5) * sx, w / 2, 1 - w / 2);
        double y = Math.Clamp(.5 + (origin.Y - .5) * sy, h / 2, 1 - h / 2);
        return ((float)x, (float)y, (float)w, (float)h);
    }

    public Project WithMotion(MotionMode mode)
    {
        var m = MotionProfile.For(mode);
        return this with
        {
            Camera = Camera with { Motion = mode, SafeArea = m.SafeArea },
            Cursor = Cursor with { Smooth = m.Smooth, Sway = m.Sway, Blur = m.CursorBlur }
        };
    }

    public (int Index, double SourceTime) Locate(double time)
    {
        if (Clips.Length == 0) throw new InvalidOperationException("No video clips");
        int index = 0;
        double start = 0;
        if (Clips.Length > 1)
        {
            // Keep split points half-open, including equivalent frame times
            // separated by just a few floating-point bits.
            var starts = Boundaries;
            int hi = Clips.Length - 1;
            while (index < hi)
            {
                int mid = index + (hi - index) / 2;
                if (time < starts[mid + 1] - 1e-9) hi = mid;
                else index = mid + 1;
            }
            start = starts[index];
        }
        var clip = Clips[index];
        return (index, Math.Min(clip.Out, clip.In + Math.Max(0, time - start) * clip.Speed));
    }

    // Source ranges are half-open. A split does not duplicate a tap and a
    // duplicated clip deliberately plays its events again.
    internal IEnumerable<(double Time, int Index, int Clip)> Events<T>(T[] source, Func<T, double> timestamp)
    {
        double start = 0;
        for (int c = 0; c < Clips.Length; c++)
        {
            var clip = Clips[c];
            int lo = 0, hi = source.Length;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (timestamp(source[mid]) < clip.In) lo = mid + 1;
                else hi = mid;
            }
            for (int i = lo; i < source.Length && timestamp(source[i]) < clip.Out; i++)
                yield return (start + (timestamp(source[i]) - clip.In) / clip.Speed, i, c);
            start += clip.Duration;
        }
    }

    public double SourceTime(double time) => Locate(time).SourceTime;
    public double StartOf(int index) => index <= 0 ? 0 : index >= Clips.Length ? Duration : Boundaries[index];

    public (int Width, int Height) OutputSize(int shortEdge)
    {
        static int Even(double value) => Math.Clamp((int)Math.Round(value / 2) * 2, 2, 8192);
        var aspect = Aspect;
        var edge = Math.Min(shortEdge, 8192 * Math.Min(aspect, 1 / aspect));
        return aspect >= 1 ? (Even(edge * aspect), Even(edge)) : (Even(edge), Even(edge / aspect));
    }
}
