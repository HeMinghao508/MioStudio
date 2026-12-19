using System.Numerics;
using MioStudio.Core;
using SkiaSharp;

namespace MioStudio.Rendering;

/// <summary>
/// Immutable mapping for a single output time. Screen and scene points are
/// fractions of the final and unzoomed canvas. Source points include the crop.
/// </summary>
public readonly record struct CameraPose(float Scale, SKPoint Offset, SKRect Frame, SKRect Crop)
{
    public SKPoint ToScene(SKPoint screen) =>
        new((screen.X - Offset.X) / Scale, (screen.Y - Offset.Y) / Scale);

    public SKPoint ToScreen(SKPoint scene) =>
        new(scene.X * Scale + Offset.X, scene.Y * Scale + Offset.Y);

    public SKPoint ToSource(SKPoint screen)
    {
        var point = ToScene(screen);
        return new(Crop.Left + Math.Clamp((point.X - Frame.Left) / Frame.Width, 0, 1) * Crop.Width,
                   Crop.Top + Math.Clamp((point.Y - Frame.Top) / Frame.Height, 0, 1) * Crop.Height);
    }

    internal void Apply(SKCanvas canvas, int width, int height)
    {
        canvas.Translate(Offset.X * width, Offset.Y * height);
        canvas.Scale(Scale);
    }
}

/// <summary>
/// Lens edits are compiled into sparse camera motion segments. Evaluation
/// uses only edit time, never elapsed wall time or the previous preview frame.
/// </summary>
public sealed class Camera
{
    private ZoomCurve? _zoom;
    private Segment[][] _tracks = [];
    private Project? _model;
    private SKRect _frame;
    private SKRect _crop;

    public static ZoomClip[] Suggest(Project project) => ZoomSuggestions.Create(project);

    internal static SKRect Crop(SceneStyle style) =>
        new(style.CropLeft, style.CropTop, 1 - style.CropRight, 1 - style.CropBottom);

    // Each shot tracks its own pivot. Blend their projected transforms using
    // the same continuous weights as the zoom and inset.
    private static readonly double Slow = (21 - Math.Sqrt(41)) / 2;
    private static readonly double Fast = (21 + Math.Sqrt(41)) / 2;
    private static readonly float Mix = (float)(Slow / (Fast - Slow));
    private readonly record struct Segment(double Time, Vector3 Goal, Vector3 Low, Vector3 High, float Rate)
    {
        public (Vector3 Low, Vector3 High) Advance(double time)
        {
            double dt = (time - Time) * Rate;
            if (dt >= 2.5) return (Goal, Goal);
            return (Goal + (Low - Goal) * (float)Math.Exp(-Slow * dt),
                    Goal + (High - Goal) * (float)Math.Exp(-Fast * dt));
        }

        public Vector3 Evaluate(double time)
        {
            var (low, high) = Advance(time);
            return low + Mix * (low - high);
        }
    }

    private void Compile(Project project)
    {
        _zoom = new(project);
        var lenses = _zoom.Lenses;
        _tracks = new Segment[lenses.Length][];
        if (lenses.Length == 0) return;

        float rate = MotionProfile.For(project.Camera.Motion).Tracking;
        var path = new List<FocusPath.Target>();
        for (int i = 0; i < lenses.Length; i++)
        {
            var lens = lenses[i];
            path.Clear();
            // An early entrance must not pick up the preceding shot's gestures.
            FocusPath.Trace(path, project, lens, _crop);
            var track = _tracks[i] = new Segment[path.Count];
            for (int k = 0; k < track.Length; k++)
            {
                var target = path[k];
                var (low, high) = k == 0 ? (target.Value, target.Value) : track[k - 1].Advance(target.Time);
                track[k] = new(target.Time, target.Value, low, high, rate);
            }
        }
    }

    public CameraPose At(Project project, double time, int width, int height) =>
        At(project, time, width, height, SceneRenderer.GetFrameRect(width, height, project));

    internal CameraPose At(Project project, double time, int width, int height, SKRect frame)
    {
        _frame = new(frame.Left / width, frame.Top / height, frame.Right / width, frame.Bottom / height);
        var crop = Crop(project.Scene);
        if (_model == null || _model.Clips != project.Clips || _model.Zooms != project.Zooms ||
            _model.Pointer != project.Pointer || _model.Camera.SafeArea != project.Camera.SafeArea ||
            _model.Camera.Motion != project.Camera.Motion || _model.Camera.Connect != project.Camera.Connect || crop != _crop)
        {
            _crop = crop;
            Compile(project);
            _model = project;
        }
        return Evaluate(time);
    }

    internal float WebcamProgress(double time) => _zoom?.WebcamProgress(time) ?? 0;

    internal CameraPose Evaluate(double time)
    {
        if (_zoom == null) return new(1, default, _frame, _crop);
        var weights = _zoom.AtTime(time);
        var pose = Vector3.Zero;
        while (weights.Next(out int lens, out float weight))
        {
            var track = _tracks[lens];
            int index = PointerMotion.LastAt(track, time, static s => s.Time);
            // Hold the initial pivot during the lead. Each track continues
            // settling after its own end while a successor comes into view.
            var v = index < 0 ? track[0].Goal : track[index].Evaluate(time);
            pose += v * weight;
        }
        float limit = pose.X * .5f;
        float dx = Math.Clamp(pose.Y, -limit, limit) * _frame.Width;
        float dy = Math.Clamp(pose.Z, -limit, limit) * _frame.Height;
        return new(1 + pose.X, new(dx - limit, dy - limit), _frame, _crop);
    }
}
