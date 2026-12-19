using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

// Keep the draft in source pixels. Only hit testing and drawing use window coordinates.
internal sealed class CropCanvas(Size source, Rect initial, double initialAspect = 0) : FrameworkElement
{
    const double Gutter = 16;
    static readonly Pen Outline = Stroke("#90000000", 2.5), Border = Stroke("#FFFFFF", 1),
        Guide = Stroke("#65FFFFFF", 1), Grip = Stroke("#FFFFFF", 3.5), GripShadow = Stroke("#70000000", 5);
    static Pen Stroke(string color, double width)
    {
        var pen = new Pen(B(color), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    BitmapSource? frame;
    BoxHandle handle;
    Point origin;
    Rect start;
    internal event Action? Changed;
    internal bool Ready => frame != null;
    internal double Aspect { get; private set; } = initialAspect;
    internal Rect Selection { get; private set; } = initial;
    double Scale => Math.Max(0, Math.Min((ActualWidth - 2 * Gutter) / source.Width, (ActualHeight - 2 * Gutter) / source.Height));
    internal Rect View
    {
        get
        {
            var size = new Size(source.Width * Scale, source.Height * Scale);
            return new Rect(new Point((ActualWidth - size.Width) / 2, (ActualHeight - size.Height) / 2), size);
        }
    }
    Rect BoxOnScreen => new(View.X + Selection.X * Scale, View.Y + Selection.Y * Scale,
        Selection.Width * Scale, Selection.Height * Scale);

    internal void SetFrame(BitmapSource image)
    {
        frame = image;
        InvalidateVisual();
    }

    internal void SetAspect(double aspect, bool reset = false)
    {
        Aspect = aspect;
        Update(reset ? new Rect(source) : CropGeometry.Fit(Selection, source, aspect));
    }

    void Update(Rect next)
    {
        if (next == Selection) return;
        Selection = next;
        InvalidateVisual();
        Changed?.Invoke();
    }

    internal BoxHandle Hit(Point p)
    {
        return Ready && Scale > 0 ? BoxGeometry.Hit(BoxOnScreen, p) : BoxHandle.None;
    }

    internal bool Begin(Point p)
    {
        handle = Hit(p);
        origin = p;
        start = Selection;
        return handle != BoxHandle.None;
    }

    internal void Drag(Point p)
    {
        if (handle != BoxHandle.None && Scale > 0)
            Update(CropGeometry.Drag(start, handle, (p - origin) / Scale, source, Aspect));
    }

    internal bool End(bool cancel = false)
    {
        if (handle == BoxHandle.None) return false;
        handle = BoxHandle.None;
        if (cancel) Update(start);
        if (IsMouseCaptured) ReleaseMouseCapture();
        return true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!Begin(e.GetPosition(this))) return;
        if (!CaptureMouse()) End(true);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (IsMouseCaptured)
        {
            if (e.LeftButton == MouseButtonState.Pressed) Drag(p);
            else End();
        }
        Cursor = BoxGeometry.CursorFor(handle == BoxHandle.None ? Hit(p) : handle);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        Drag(e.GetPosition(this));
        End();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => End();

    protected override void OnRender(DrawingContext dc)
    {
        if (frame == null || Scale <= 0) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var v = View;
        var r = BoxOnScreen;
        dc.DrawImage(frame, v);
        var shade = B("#A8000000");
        void Dim(double x, double y, double right, double bottom)
        {
            if (right > x && bottom > y) dc.DrawRectangle(shade, null, new Rect(x, y, right - x, bottom - y));
        }
        Dim(v.Left, v.Top, v.Right, r.Top);
        Dim(v.Left, r.Bottom, v.Right, v.Bottom);
        Dim(v.Left, r.Top, r.Left, r.Bottom);
        Dim(r.Right, r.Top, v.Right, r.Bottom);
        if (Math.Min(r.Width, r.Height) >= 48)
        {
            for (int i = 1; i <= 2; i++)
            {
                double x = r.Left + r.Width * i / 3, y = r.Top + r.Height * i / 3;
                dc.DrawLine(Guide, new(x, r.Top), new(x, r.Bottom));
                dc.DrawLine(Guide, new(r.Left, y), new(r.Right, y));
            }
        }
        dc.DrawRectangle(null, Outline, r);
        dc.DrawRectangle(null, Border, r);
        void Grips(Pen pen)
        {
            double a = Math.Min(16, Math.Min(r.Width, r.Height) / 4);
            void Corner(Point p, int dx, int dy)
            {
                dc.DrawLine(pen, p, new(p.X + dx * a, p.Y));
                dc.DrawLine(pen, p, new(p.X, p.Y + dy * a));
            }
            Corner(r.TopLeft, 1, 1);
            Corner(r.TopRight, -1, 1);
            Corner(r.BottomRight, -1, -1);
            Corner(r.BottomLeft, 1, -1);
            double x = r.Left + r.Width / 2, y = r.Top + r.Height / 2;
            if (r.Width >= 70)
            {
                dc.DrawLine(pen, new(x - 10, r.Top), new(x + 10, r.Top));
                dc.DrawLine(pen, new(x - 10, r.Bottom), new(x + 10, r.Bottom));
            }
            if (r.Height >= 70)
            {
                dc.DrawLine(pen, new(r.Left, y - 10), new(r.Left, y + 10));
                dc.DrawLine(pen, new(r.Right, y - 10), new(r.Right, y + 10));
            }
        }
        Grips(GripShadow);
        Grips(Grip);
    }
}
