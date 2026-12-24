using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MioStudio.Core;
using MioStudio.Rendering;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    // Positions here are unzoomed canvas fractions. Only a committed lens
    // stores its center in uncropped source coordinates.
    sealed record Drawing(Point Origin, Annotation Original, int Index, BoxHandle Handle);
    EditedPointer stagePointer = new();
    readonly Dictionary<string, Button> drawButtons = [];
    static readonly Dictionary<string, EditKey> MarkCommands = new()
    {
        ["text"] = EditKey.Text, ["arrow"] = EditKey.Arrow, ["line"] = EditKey.Line, ["rect"] = EditKey.Rectangle,
        ["ellipse"] = EditKey.Ellipse, ["dashed"] = EditKey.Dashed, ["blur"] = EditKey.Blur, ["spotlight"] = EditKey.Spotlight,
        ["loupe"] = EditKey.Loupe
    };
    static readonly string[] MarkTools = [.. MarkCommands.Keys];
    static bool IsFrameTool(string kind) => Annotation.IsBox(kind) || kind is "ellipse" or "blur";
    bool constrain;
    Point dragPoint;
    string? drawTool;
    bool focusText;
    Drawing? drawing;
    Annotation? draft;
    ZoomClip? framing;
    Vector gripOffset;
    (int Lens, int Mark) shown = (-1, -1);
    double StageTime => Math.Min(time, Math.Max(0, P.Duration - .0001));

    (int Lens, int Mark) EditingSelection()
    {
        if (clock.IsRunning) return (-1, -1);
        int i = Index(Lane.Zoom);
        if (tab == Tab.Zoom && i >= 0 && i < P.Zooms.Length && P.Zooms[i] is { Follow: false } lens &&
            lens.Start <= StageTime && StageTime < lens.End) return (i, -1);
        i = Index(Lane.Mark);
        if (tab == Tab.Mark && i >= 0 && i < P.Annotations.Length && P.Annotations[i] is var m &&
            m.Start <= StageTime && StageTime < m.End) return (-1, i);
        return (-1, -1);
    }

    // Guides and fully visible edit poses never enter the saved project.
    Project PreviewModel()
    {
        shown = EditingSelection();
        if (webcamDraft is { } inset && P.Webcam is { } cam)
            return P with { Webcam = cam with { Fixed = inset, AvoidCursor = false } };
        if (shown.Lens >= 0) return P with { Zooms = [] };
        if (draft != null && drawing is { Index: -1 })
            return P with { Annotations = [.. P.Annotations, draft with { Animate = false }] };
        if (shown.Mark >= 0)
        {
            var mark = draft ?? P.Annotations[shown.Mark];
            return P with { Annotations = P.Annotations.Replace(shown.Mark, mark with { Animate = false }) };
        }
        return P;
    }

    void SyncStage()
    {
        if (tab != Tab.Mark || Selected != null) drawTool = null;
        foreach (var (tool, button) in drawButtons)
            button.Background = B(drawTool == tool ? "Accent" : "Transparent");
        if (preview != null && shown != EditingSelection()) RenderStage();
        StageCursor();
    }

    void StageCursor(Point? hover = null)
    {
        var cursor = drawTool != null ? Cursors.Cross
            : shown.Lens >= 0 || webcamDraft != null ? Cursors.SizeAll
            : drawing != null ? BoxGeometry.CursorFor(drawing.Handle) : Cursors.Arrow;
        if (drawing == null && shown.Mark >= 0 && shown.Mark < P.Annotations.Length && drawTool == null && screen.IsMouseOver)
        {
            var mark = StageMark(P.Annotations[shown.Mark]);
            var box = AnnotationGeometry.ScreenBounds(mark, CurrentView(), screen.RenderSize);
            cursor = BoxGeometry.CursorFor(AnnotationGeometry.Hit(mark, box, hover ?? Mouse.GetPosition(screen), true));
        }
        if (screen.Cursor != cursor) screen.Cursor = cursor;
    }

    static Annotation NewDrawing(Annotation fresh) =>
        Prefs.DrawingTools.GetValueOrDefault(fresh.Kind)?.Apply(fresh) ?? fresh;

    // Sliders update memory only. The normal preferences save (including on
    // close) persists the final value without writing on every pointer move.
    void RememberDrawing(Annotation mark, bool resized = false)
    {
        if (!MarkCommands.ContainsKey(mark.Kind)) return;
        var previous = Prefs.DrawingTools.GetValueOrDefault(mark.Kind);
        SpotlightStyle? light = mark.Kind == "spotlight" ? mark.Light : null;
        if (light != null && P.Pointer.Samples.Length == 0)
            light = light with { Follow = previous?.Light?.Follow ?? true };
        LoupeStyle? glass = mark.Kind == "loupe" ? mark.Glass : null;
        if (glass != null && P.Pointer.Samples.Length == 0)
            glass = glass with { Follow = previous?.Loupe?.Follow ?? false };
        Prefs.DrawingTools[mark.Kind] = new(AnnotationLook.Take(mark),
            resized ? mark.Width : previous?.Width, resized ? mark.Height : previous?.Height, light, glass);
    }

    void AddMark(string kind)
    {
        if (!MarkCommands.ContainsKey(kind)) return;
        Pause();
        selection.Clear();
        timeline.Refresh();
        drawTool = kind is "spotlight" or "loupe" ? null : kind;
        OpenTab(Tab.Mark);
        if (drawTool != null) return;

        var (start, end) = Interval(3);
        var pose = CurrentView();
        var center = pose.ToScene(new(.5f, .5f));
        if (kind == "loupe")
        {
            // Use the current hotspot when visible, but keep a newly placed
            // lens steady while the pointer works inside it.
            if (stagePointer.VisiblePosition(P, StageTime, out _) is { } pointer && pose.Crop.Contains(pointer))
            {
                var point = pose.Frame.Map(pose.Crop, pointer);
                if (SkiaSharp.SKRect.Create(1, 1).Contains(pose.ToScreen(point))) center = point;
            }
            float size = .8f * Math.Min(1, 1 / (float)P.Aspect) / pose.Scale;
            var mark = NewDrawing(new(start, end, kind, X: center.X, Y: center.Y, Width: size)
                { Loupe = LoupeStyle.Default });
            var style = mark.Glass with { Follow = mark.Glass.Follow && P.Pointer.Samples.Length > 0 };
            PlaceMark(mark with { Height = mark.Width * (float)P.Aspect, Loupe = style });
            return;
        }
        float diameter = .25f / pose.Scale;
        PlaceMark(NewDrawing(new(start, end, kind, X: center.X, Y: center.Y, Width: diameter,
            Height: Math.Min(1, diameter * (float)P.Aspect))
        {
            Spot = new(Follow: P.Pointer.Samples.Length > 0)
        }));
    }

    void PlaceMark(Annotation mark)
    {
        drawTool = null;
        focusText = mark.Kind == "text";
        Commit(P with { Annotations = [.. P.Annotations, mark] });
        PickItem(Lane.Mark, P.Annotations.Length - 1);
    }

    CameraPose CurrentView() => navigator.At(shown.Lens >= 0 ? P with { Zooms = [] } : P,
        StageTime, Math.Max(2, (int)(screen.Source?.Width ?? screen.ActualWidth)),
        Math.Max(2, (int)(screen.Source?.Height ?? screen.ActualHeight)));

    Annotation StageMark(Annotation mark)
    {
        if (mark.Kind == "loupe") return LoupeTrack.Resolve(mark, P, StageTime, stagePointer, CurrentView());
        if (mark.Kind != "spotlight") return mark;
        var pose = CurrentView();
        var resolved = Spotlight.Resolve(mark, P, StageTime, stagePointer, pose.Frame, pose.Crop);
        return mark.Light.Shape == "circle" ? resolved with { Height = mark.Width * (float)P.Aspect } : resolved;
    }

    Point ScreenPoint(MouseEventArgs e)
    {
        var pt = e.GetPosition(screen);
        return new(Math.Clamp(pt.X / Math.Max(1, screen.ActualWidth), 0, 1),
                   Math.Clamp(pt.Y / Math.Max(1, screen.ActualHeight), 0, 1));
    }

    static Point ScenePoint(Point point, CameraPose pose)
    {
        var p = pose.ToScene(new((float)point.X, (float)point.Y));
        return new(p.X, p.Y);
    }

    PressMenu.Item[] PreviewTools()
    {
        if (working || history == null || screen.IsMouseCaptured || drawing != null || framing != null || webcamDraft != null) return [];
        Pause();
        return MarkCommands.Select(pair => new PressMenu.Item(
            EditorKeys.Hint(pair.Value, MarkName(pair.Key), "\t"), () => AddMark(pair.Key),
            Divider: pair.Key == "blur", Icon: pair.Key)).ToArray();
    }

    void PreviewDown(object sender, MouseButtonEventArgs e)
    {
        if (!BeginCanvas(ScreenPoint(e), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))) return;
        if (!screen.CaptureMouse()) CancelCanvas();
        e.Handled = true;
    }

    void PreviewDrag(object sender, MouseEventArgs e)
    {
        if (!screen.IsMouseCaptured)
        {
            if (shown.Mark >= 0) StageCursor(e.GetPosition(screen));
            return;
        }
        constrain = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        DragCanvas(ScreenPoint(e));
    }

    void PreviewUp(object sender, MouseButtonEventArgs e)
    {
        if (!screen.IsMouseCaptured) return;
        constrain = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        EndCanvas(ScreenPoint(e));
        e.Handled = true;
    }

    bool BeginCanvas(Point point, bool shift)
    {
        Pause();
        constrain = shift;
        dragPoint = point;
        var pose = CurrentView();
        if (BeginWebcamMove(point)) return true;
        if (shown.Lens >= 0)
        {
            framing = P.Zooms[shown.Lens];
            var frame = LensBounds(framing, pose);
            gripOffset = frame.Contains(point) ? point - new Point(frame.X + frame.Width / 2, frame.Y + frame.Height / 2) : default;
            DragCanvas(point);
            return true;
        }
        Point origin = ScenePoint(point, pose);
        if (drawTool is { } kind)
        {
            var (a, b) = Interval(3);
            var mark = NewDrawing(new(a, b, kind, kind == "text" ? L("添加文字", "Your text") : "",
                (float)origin.X, (float)origin.Y, .25f / pose.Scale, .18f / pose.Scale));
            drawing = new(origin, mark, -1, BoxHandle.None);
            return true;
        }
        var here = new Point(point.X * screen.ActualWidth, point.Y * screen.ActualHeight);
        bool TryGrab(int i, bool controlsOnly)
        {
            var a = P.Annotations[i];
            if (StageTime < a.Start || StageTime >= a.End) return false;
            var mark = StageMark(a);
            var box = AnnotationGeometry.ScreenBounds(mark, pose, screen.RenderSize);
            var handle = AnnotationGeometry.Hit(mark, box, here, i == shown.Mark);
            if (handle == BoxHandle.None || controlsOnly && handle == BoxHandle.Move) return false;
            if (handle == BoxHandle.Move && shift && a.Kind is not ("line" or "arrow"))
                handle = origin.X < mark.X
                    ? origin.Y < mark.Y ? BoxHandle.TopLeft : BoxHandle.BottomLeft
                    : origin.Y < mark.Y ? BoxHandle.TopRight : BoxHandle.BottomRight;
            if (i != shown.Mark) PickItem(Lane.Mark, i);
            drawing = new(origin, mark, i, handle);
            StageCursor();
            return true;
        }
        // A visible control stays usable even if another layer covers it.
        if (shown.Mark >= 0 && TryGrab(shown.Mark, controlsOnly: true)) return true;
        for (int i = P.Annotations.Length - 1; i >= 0; i--)
            if (TryGrab(i, controlsOnly: false)) return true;
        if (shown.Mark >= 0) { selection.Clear(); timeline.Refresh(); Inspect(); }
        return false;
    }

    void DragCanvas(Point point)
    {
        dragPoint = point;
        if (webcamDraft != null)
        {
            var corner = point - gripOffset;
            webcamDraft = dragLayout.Place((float)corner.X * dragLayout.Width, (float)corner.Y);
            RenderStage();
            return;
        }
        var pose = CurrentView();
        if (framing != null)
        {
            framing = MoveLens(framing, pose, point - gripOffset);
            overlay.InvalidateVisual();
            return;
        }
        if (drawing is not { } d) return;
        var at = ScenePoint(point, pose);
        var delta = at - d.Origin;
        bool moved = Math.Abs(delta.X * screen.ActualWidth * pose.Scale) > 3 || Math.Abs(delta.Y * screen.ActualHeight * pose.Scale) > 3;
        var m = d.Original;
        if (!moved) draft = d.Index < 0 ? m : null;
        else if (d.Index < 0)
        {
            float minimum = m.Kind is "line" or "arrow" ? .000001f : .008f;
            if (constrain && IsFrameTool(m.Kind))
            {
                // Points are percentages of two different axes. Compare lengths
                // in canvas-height units, preserving the press corner in all quadrants.
                double aspect = P.Aspect;
                double side = Math.Max(Math.Abs(delta.X) * aspect, Math.Abs(delta.Y));
                double roomX = delta.X < 0 ? d.Origin.X : 1 - d.Origin.X;
                double roomY = delta.Y < 0 ? d.Origin.Y : 1 - d.Origin.Y;
                side = Math.Min(side, Math.Min(roomX * aspect, roomY));
                delta = new Vector(Math.CopySign(side / aspect, delta.X), Math.CopySign(side, delta.Y));
                at = d.Origin + delta;
                minimum = .000001f;
            }
            draft = AnnotationGeometry.FromPoints(m, d.Origin, at, minimum);
        }
        else
        {
            if (m.Kind == "loupe" && m.Glass.Follow) m = m with { Loupe = m.Glass with { Follow = false } };
            if (m.Spot is { Follow: true } light) m = m with { Spot = light with { Follow = false } };
            draft = d.Handle != BoxHandle.Move ? AnnotationGeometry.Resize(m, d.Handle, delta, P.Aspect, constrain) : m with
            {
                X = Math.Clamp(m.X + (float)delta.X, 0, 1),
                Y = Math.Clamp(m.Y + (float)delta.Y, 0, 1)
            };
        }
        RenderStage();
    }

    void ConstrainDrawing(bool held)
    {
        if (drawing == null || constrain == held || drawing.Index < 0 && !IsFrameTool(drawing.Original.Kind)) return;
        constrain = held;
        DragCanvas(dragPoint);
    }

    void EndCanvas(Point point)
    {
        DragCanvas(point);
        var lens = framing;
        var mark = draft;
        var gesture = drawing;
        var inset = webcamDraft;
        ClearGesture();
        if (inset is { } place && P.Webcam is { } cam)
        {
            var p = cam.At(P.SourceTime(StageTime));
            if (Math.Abs(place.X - p.X) + Math.Abs(place.Y - p.Y) > .00001f)
                CommitAppearance(P with { Webcam = cam with { Fixed = place } });
            else RenderStage();
        }
        else if (lens != null && shown.Lens >= 0)
        {
            if (lens != P.Zooms[shown.Lens]) Commit(P with { Zooms = P.Zooms.Replace(shown.Lens, lens) });
        }
        else if (mark != null && gesture != null)
        {
            if (mark.Width != gesture.Original.Width || mark.Height != gesture.Original.Height)
                RememberDrawing(mark with { Spot = gesture.Original.Spot, Loupe = gesture.Original.Loupe }, resized: true);
            if (gesture.Index < 0) PlaceMark(mark);
            else Commit(P with { Annotations = P.Annotations.Replace(gesture.Index, mark) }, null, true);
        }
    }

    void ClearGesture()
    {
        draft = null;
        drawing = null;
        framing = null;
        webcamDraft = null;
        if (screen.IsMouseCaptured) screen.ReleaseMouseCapture();
    }

    void CancelCanvas()
    {
        ClearGesture();
        drawTool = null;
        Inspect();
        RenderStage();
    }
}
