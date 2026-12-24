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
    private FocusPath[] _tracks = [];
    private Project? _model;
    private SKRect _frame;
    private SKRect _crop;

    public static ZoomClip[] Suggest(Project project) => ZoomSuggestions.Create(project);

    internal static SKRect Crop(SceneStyle style) =>
        new(style.CropLeft, style.CropTop, 1 - style.CropRight, 1 - style.CropBottom);

    public CameraPose At(Project project, double time, int width, int height) =>
        At(project, time, width, height, SceneRenderer.GetFrameRect(width, height, project));

    internal CameraPose At(Project project, double time, int width, int height, SKRect frame)
    {
        _frame = new(frame.Left / width, frame.Top / height, frame.Right / width, frame.Bottom / height);
        if (ReferenceEquals(project, _model)) return Evaluate(time);
        var crop = Crop(project.Scene);
        // Retiming the zoom or adjusting its spring leaves the gesture plan
        // unchanged. Avoid re-reading a long pointer recording on each edit.
        var old = _model;
        bool lensesChanged = old == null || old.Zooms != project.Zooms || old.Camera.Connect != project.Camera.Connect;
        if (_zoom == null || lensesChanged || old?.Camera.Motion != project.Camera.Motion ||
            old.Camera.ActiveTuning != project.Camera.ActiveTuning)
            _zoom = new(project);
        if (lensesChanged || old == null || old.Clips != project.Clips || old.Pointer != project.Pointer || crop != _crop ||
            old.Camera.EffectiveSafeArea != project.Camera.EffectiveSafeArea ||
            old.Camera.TrackingRate != project.Camera.TrackingRate)
        {
            _crop = crop;
            var lenses = _zoom.Lenses;
            _tracks = new FocusPath[lenses.Length];
            for (int i = 0; i < lenses.Length; i++) _tracks[i] = new(project, lenses[i], crop);
        }
        _model = project;
        return Evaluate(time);
    }

    internal float WebcamProgress(double time) => _zoom?.WebcamProgress(time) ?? 0;

    internal CameraPose Evaluate(double time)
    {
        if (_zoom == null) return new(1, default, _frame, _crop);
        var weights = _zoom.AtTime(time);
        var pose = Vector3.Zero;
        while (weights.Next(out int lens, out float weight))
            pose += _tracks[lens].At(time) * weight;

        // A custom spring may overshoot, but the canvas must stay covered.
        float gain = Math.Clamp(pose.X, 0, 9);
        float limit = .5f * gain;
        float dx = Math.Clamp(pose.Y, -limit, limit) * _frame.Width;
        float dy = Math.Clamp(pose.Z, -limit, limit) * _frame.Height;
        return new(1 + gain, new(dx - limit, dy - limit), _frame, _crop);
    }
}
