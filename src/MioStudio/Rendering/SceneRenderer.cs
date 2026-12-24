using MioStudio.Core;
using SkiaSharp;

namespace MioStudio.Rendering;

/// <summary>
/// Use one instance per sequential preview or export worker. The caller owns the
/// source and destination buffers and must not mutate them while Draw is running.
/// </summary>
public sealed class SceneRenderer : IDisposable
{
    private readonly Camera _camera = new();
    private readonly CameraShutter _shutter = new();
    internal long AcceleratedFrames => _shutter.AcceleratedFrames;
    private readonly CursorPainter _cursor = new();
    private readonly TypePainter _type = new();
    private readonly MarkPainter _marks = new();
    private readonly LayerIndex<Annotation> _annotations = new(static a => a.Start, static a => a.End);
    private readonly BackgroundImageCache _background = new();
    private readonly VideoRaster _raster = new();
    private Backdrop? _backdrop;
    private readonly GlassLoupe _loupe = new();
    private WebcamPainter? _webcam;

    public static SKRect GetFrameRect(int width, int height, Project project)
    {
        var (w, h) = project.FittedVideo(width, height);
        float left = Math.Max(0, (float)(width - w) / 2), top = Math.Max(0, (float)(height - h) / 2);
        // Avoid a fractional black line when an uncropped output was rounded to an
        // even encoder dimension.
        if (project.Scene.Padding <= 0 && left < 1) left = 0;
        if (project.Scene.Padding <= 0 && top < 1) top = 0;
        return new(left, top, width - left, height - top);
    }

    public void Draw(SKCanvas canvas, SKBitmap source, SKBitmap output, Project project,
        double time, bool preview = false, SKBitmap? webcam = null)
    {
        int width = output.Width, height = output.Height;
        var (index, sourceTime) = project.Locate(time);
        var clip = EditedPointer.ContinuousClip(project, index);
        var frame = GetFrameRect(width, height, project);
        var pose = _camera.At(project, time, width, height, frame);
        if (_backdrop == null || _backdrop.Width != width || _backdrop.Height != height ||
            _backdrop.Frame != frame || !_backdrop.TryReuse(project.Scene))
        {
            _backdrop?.Dispose();
            _backdrop = null;
            _backdrop = new Backdrop(width, height, frame, project.Scene, _background);
        }
        var marks = _annotations.Candidates(project.Annotations, time);
        float unit = Math.Min(width, height) / 1080f;
        var exposure = _shutter.Begin(_camera, pose, time, width, height, project.Camera.Blur);
        var scene = exposure ?? canvas;
        int save = scene.Save();
        try
        {
            // Borrow the decoded pixels synchronously. SKImage.FromBitmap would
            // copy a mutable decoder buffer, costing another 32 MiB per 4K frame.
            using var video = SKImage.FromPixels(source.Info, source.GetPixels(), source.RowBytes);
            bool simple = scene.TotalMatrix.IsIdentity && scene.IsClipRect &&
                scene.DeviceClipBounds == SKRectI.Create(width, height);
            pose.Apply(scene, width, height);
            bool edges = _backdrop.Draw(scene, video, pose);
            bool border = project.Scene is { Border: true, BorderOpacity: > 0 };
            scene.Save();
            if (edges || border) scene.ClipPath(_backdrop.ContourPath, SKClipOperation.Intersect, true);
            var views = exposure == null ? null : _shutter.Views;
            if (!simple || !_raster.TryDraw(views?.Target ?? output, video, pose, frame,
                edges || border ? _backdrop.ContourPath : null, _backdrop.CornerHeight, views))
                scene.DrawImage(video, pose.Crop.Pixels(video), frame, SceneGeometry.Linear);
            _marks.DrawRegions(scene, marks, time, width, height, video, pose.Crop, frame);
            if (border) _backdrop.DrawBorder(scene, unit);
            scene.Restore();
            _marks.DrawShapes(scene, marks, time, width, height, unit, _type);
        }
        finally
        {
            scene.RestoreToCount(save);
            GC.KeepAlive(source);
        }
        if (exposure != null) _shutter.Resolve(output);
        _loupe.Draw(canvas, output, exposure == null ? source : null, project, marks, time, _cursor.Motion, pose);
        // The inset has its own motion and stays in output coordinates.
        if (webcam != null && project.Webcam is { Visible: true } track)
        {
            _webcam ??= new();
            float opacity = _webcam.Opacity(project, track, _camera, _cursor.Motion, time, width, height);
            _webcam.Draw(canvas, webcam, track, _camera, time, sourceTime, clip, output, opacity);
        }
        // Dim the finished scene and inset together, including their shadows
        // and borders. Captions, shortcuts and the cursor stay legible above it.
        Spotlight.Draw(canvas, project, marks, time, _cursor.Motion, pose, width, height);
        _type.Subtitles(canvas, project, time, width, height, unit);

        // The cursor is always the final layer, including in exports with
        // burned-in captions. Restore the camera mapping for this pass.
        if (!project.Cursor.Visible || project.Pointer.Samples.Length == 0) return;
        var foreground = _loupe.CursorLayer(canvas);
        save = foreground.Save();
        try
        {
            pose.Apply(foreground, width, height);
            _cursor.Draw(foreground, frame, pose.Crop, project, sourceTime, clip, time,
                exposure == null ? null : _shutter.CursorSweep(pose, width, height));
        }
        finally { foreground.RestoreToCount(save); }
        _loupe.FinishCursor(canvas, output);
    }

    public void Dispose()
    {
        _backdrop?.Dispose();
        _background.Dispose();
        _shutter.Dispose();
        _annotations.Clear();
        _marks.Dispose();
        _loupe.Dispose();
        _cursor.Dispose();
        _webcam?.Dispose();
        _type.Dispose();
    }
}
