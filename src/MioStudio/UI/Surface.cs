using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MioStudio.UI;

// A corner uses a pair of cubics with collinear end controls for zero curvature
// at the junction with the straight sides. Rebuild the path only after resizing.
public sealed class Surface : Decorator
{
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(Surface), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(Surface), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.Register(nameof(Radius), typeof(double), typeof(Surface), new FrameworkPropertyMetadata(14d, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }
    Geometry? shape;
    (double, double, double) last;
    protected override void OnRender(DrawingContext drawingContext)
    {
        var w = ActualWidth - 1;
        var h = ActualHeight - 1;
        if (w <= 0 || h <= 0) return;
        var r = Radius;
        if (shape == null || last != (w, h, r))
        {
            shape = Contour(RenderSize, Radius);
            last = (w, h, r);
        }
        drawingContext.DrawGeometry(Fill, Stroke == null ? null : new Pen(Stroke, 1), shape);
    }

    internal static Geometry Contour(Size size, double radius) => Contour(new Rect(size), radius);

    internal static Geometry Contour(Rect rect, double radius)
    {
        var w = rect.Width - 1;
        var h = rect.Height - 1;
        if (w <= 0 || h <= 0) return Geometry.Empty;
        var r = Math.Clamp(radius * 1.42, 0, Math.Min(w, h) / 2);
        var path = new StreamGeometry();
        using (var g = path.Open())
        {
            void Corner(double x, double y, int dx, int dy, bool flip)
            {
                Point At(double a, double b) => new(rect.X + .5 + x + dx * r * (flip ? b : a),
                    rect.Y + .5 + y + dy * r * (flip ? a : b));
                g.LineTo(At(1, 0), true, false);
                g.BezierTo(At(.55, 0), At(.323, 0), At(.162, .162), true, true);
                g.BezierTo(At(0, .323), At(0, .55), At(0, 1), true, true);
            }
            g.BeginFigure(new(rect.X + r + .5, rect.Y + .5), true, true);
            Corner(w, 0, -1, 1, false);
            Corner(w, h, -1, -1, true);
            Corner(0, h, 1, -1, false);
            Corner(0, 0, 1, 1, true);
        }
        path.Freeze();
        return path;
    }
}
