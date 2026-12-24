using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MioStudio.Core;
using MioStudio.Rendering;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

// Sample the same normalized response as the renderer. Hovering changes only
// the readout and crosshair, leaving both plotted geometries intact.
internal sealed class MotionCurveView : Grid
{
    const int Steps = 256;
    readonly float[] reference = new float[Steps + 1];
    readonly float[] response = new float[Steps + 1];
    readonly TextBlock value = Txt("", 11, "Muted");
    CameraStyle? camera;
    StreamGeometry? original, current;
    Rect plot;
    double limit, hover = -1;
    bool differs;

    internal MotionCurveView(CameraStyle style)
    {
        Height = 90;
        Margin = new(0, 6, 0, 2);
        Cursor = Cursors.Cross;
        var heading = Pair(Txt(L("变焦进度", "Zoom progress"), 12, bold: true), value);
        heading.VerticalAlignment = VerticalAlignment.Top;
        Children.Add(heading.Pad(10, 7, 10, 0));
        AutomationProperties.SetHelpText(this, L("横轴是时间，纵轴是变焦进度。蓝线显示当前曲线，灰线显示预设。",
            "Zoom progress over time. Blue shows the current response and gray shows the preset."));
        var preset = style with { Tuning = null };
        for (int i = 0; i <= Steps; i++)
            reference[i] = ZoomCurve.Progress(preset, i / (double)Steps);
        Update(style);
    }

    internal void Update(CameraStyle style)
    {
        if (camera != null && camera.ActiveTuning?.Spring == style.ActiveTuning?.Spring &&
            camera.CurveBias == style.CurveBias) return;
        camera = style;
        for (int i = 0; i <= Steps; i++)
            response[i] = ZoomCurve.Progress(style, i / (double)Steps);
        differs = !response.AsSpan().SequenceEqual(reference);
        limit = Math.Ceiling(Math.Max(1d, response.Max()) * 10) / 10;
        current = null;
        Readout(hover);
    }

    void Readout(double fraction)
    {
        hover = fraction;
        if (fraction < 0)
            value.Text = differs ? L("灰线为预设", "Preset in gray") : "";
        else
        {
            var progress = ZoomCurve.Progress(camera!, fraction);
            value.Text = L($"时间 {fraction:P0} · 进度 {progress:P0}", $"{fraction:P0} time · {progress:P0} zoom");
        }
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var position = e.GetPosition(this);
        Readout(position.Y < plot.Top - 5 ? -1 : Math.Clamp((position.X - plot.Left) / plot.Width, 0, 1));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Readout(-1);
    }

    Point Position(double time, double progress) =>
        new(plot.Left + time * plot.Width, plot.Bottom - progress / limit * plot.Height);

    StreamGeometry Trace(float[] values)
    {
        var path = new StreamGeometry();
        using (var geometry = path.Open())
        {
            geometry.BeginFigure(Position(0, values[0]), false, false);
            for (int i = 1; i <= Steps; i++)
                geometry.LineTo(Position(i / (double)Steps, values[i]), true, true);
        }
        path.Freeze();
        return path;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var next = new Rect(12, 32, Math.Max(1, ActualWidth - 24), Math.Max(1, ActualHeight - 43));
        if (plot != next || current == null)
        {
            plot = next;
            original = differs ? Trace(reference) : null;
            current = Trace(response);
        }
        var line = new Pen(B("Line"), 1);
        dc.DrawRoundedRectangle(B("Stage"), line, new Rect(RenderSize), 9, 9);
        for (int i = 0; i <= 4; i++)
        {
            double x = i * .25, y = x * limit;
            dc.DrawLine(line, Position(x, 0), Position(x, limit));
            dc.DrawLine(line, Position(0, y), Position(1, y));
        }
        if (limit > 1)
            dc.DrawLine(new Pen(B("Muted"), 1) { DashStyle = DashStyles.Dash }, Position(0, 1), Position(1, 1));
        if (original != null) dc.DrawGeometry(null, new Pen(B("Dim"), 1.5), original);
        var ink = B(Dark ? "ActiveEdge" : "Accent");
        var pen = new Pen(ink, 2);
        dc.DrawGeometry(null, pen, current);
        if (hover < 0) return;
        var point = Position(hover, ZoomCurve.Progress(camera!, hover));
        dc.DrawLine(new Pen(ink, 1), Position(hover, 0), point);
        dc.DrawEllipse(B("Stage"), pen, point, 3, 3);
    }
}
