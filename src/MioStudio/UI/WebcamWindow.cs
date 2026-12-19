using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MioStudio.Capture;
using MioStudio.Core;
using MioStudio.Rendering;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

// Preflight only. The encoder keeps reading the same feed after this window
// disappears. Layout uses physical pixels even across monitors with different DPI.
internal sealed class WebcamWindow : Window
{
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint window, nint after,
        int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out PixelPoint point);
    [StructLayout(LayoutKind.Sequential)] internal struct PixelPoint { public int X, Y; }

    internal WebcamFeed Feed { get; }
    internal float EdgeMargin { get; init; } = WebcamTrack.DefaultMargin;
    internal bool Excluded { get; private set; }
    internal event Action<Exception>? Failed;
    internal bool HasFrame => version > 0;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly WriteableBitmap bitmap = new(WebcamTrack.Edge, WebcamTrack.Edge, 96, 96, PixelFormats.Bgra32, null);
    private readonly byte[] pixels = new byte[WebcamFeed.Stride * WebcamTrack.Edge];
    private readonly Grid outer = new() { Background = B("#141416") };
    private readonly Image picture = new()
    {
        Stretch = Stretch.Fill, Visibility = Visibility.Hidden, RenderTransformOrigin = new(.5, .5)
    };
    private readonly float roundness;
    private bool locked;
    private long version;
    private nint handle;
    private CaptureTarget target;
    private CaptureTarget.Bounds bounds;
    private (int X, int Y, int Side) last;
    private PixelPoint grip;

    internal WebcamWindow(CaptureTarget source, WebcamFeed feed,
        float roundness = WebcamTrack.DefaultRoundness, bool mirror = false)
    {
        Feed = feed;
        target = source;
        Title = "MioStudio · Webcam";
        Width = Height = 160;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        ShowInTaskbar = ShowActivated = false;
        Topmost = true;
        Background = Brushes.Transparent;
        Cursor = Cursors.SizeAll;
        var loading = Txt(L("连接中…", "Connecting…"), 13, "#FFFFFF");
        loading.HorizontalAlignment = HorizontalAlignment.Center;
        outer.Children.Add(loading);
        picture.Source = bitmap;
        outer.Children.Add(picture);
        outer.SizeChanged += (_, _) => UpdateClip();
        this.roundness = roundness;
        if (mirror) picture.RenderTransform = new ScaleTransform(-1, 1);
        Content = outer;
        SourceInitialized += (_, _) =>
        {
            handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(KeepFocus);
            Excluded = RecorderService.ExcludeFromCapture(handle);
            ArrangeInset();
        };
        timer.Tick += (_, _) =>
        {
            ArrangeInset();
            if (Feed.CopyTo(pixels, ref version))
            {
                bitmap.WritePixels(new Int32Rect(0, 0, WebcamTrack.Edge, WebcamTrack.Edge), pixels, WebcamFeed.Stride, 0);
                picture.Visibility = Visibility.Visible;
            }
            if (Feed.Failure is not { } error) return;
            timer.Stop();
            Failed?.Invoke(error);
        };
        Loaded += (_, _) =>
        {
            if (locked) return;
            // WPF can reapply its initial DIP size after SourceInitialized.
            last = default;
            ArrangeInset();
            timer.Start();
        };
        DpiChanged += (_, _) => last = default;
        Closed += (_, _) => { timer.Stop(); Feed.Dispose(); };
        MouseLeftButtonDown += (_, e) =>
        {
            if (!GetCursorPos(out var at)) return;
            grip = new() { X = at.X - last.X, Y = at.Y - last.Y };
            CaptureMouse();
            e.Handled = true;
        };
        MouseMove += (_, _) =>
        {
            if (IsMouseCaptured && GetCursorPos(out var at)) MoveInset(at.X - grip.X, at.Y - grip.Y);
        };
        MouseLeftButtonUp += (_, _) => ReleaseMouseCapture();
        MouseWheel += (_, e) =>
        {
            ResizeInset(Feed.Placement.Size + e.Delta / 120f * .025f);
            e.Handled = true;
        };
    }

    private void UpdateClip()
    {
        float side = (float)outer.ActualWidth;
        if (side <= 0) return;
        if (roundness >= 1) outer.Clip = new EllipseGeometry(new Rect(outer.RenderSize));
        else
        {
            using var shape = SceneGeometry.WebcamContour(side, roundness);
            outer.Clip = Geometry.Parse(shape.ToSvgPathData());
        }
    }

    internal void HideForRecording()
    {
        locked = true;
        timer.Stop();
        if (IsMouseCaptured) ReleaseMouseCapture();
        Hide();
    }

    // Allow dragging without switching the application being recorded.
    private static nint KeepFocus(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int mouseActivate = 0x21, noActivate = 3;
        if (message != mouseActivate) return 0;
        handled = true;
        return noActivate;
    }

    internal void Retarget(CaptureTarget source)
    {
        target = source;
        ArrangeInset();
    }

    internal void ResizeInset(float size)
    {
        if (locked) return;
        Feed.Placement = Feed.Placement with { Size = Math.Clamp(size, WebcamPlacement.Minimum, WebcamPlacement.Maximum) };
        ArrangeInset();
    }

    // Use the same travel fractions for the smaller preview and the final
    // inset. Only an explicit resize may change the recorded size.
    private WebcamLayout PreviewLayout => new(bounds.Width, bounds.Height,
        Feed.Placement.Size * (2f / 3f), BaseMargin: EdgeMargin);

    internal void MoveInset(int x, int y)
    {
        if (locked || bounds.Width < 2 || bounds.Height < 2) return;
        var moved = PreviewLayout.Place(x - bounds.Left, y - bounds.Top);
        Feed.Placement = Feed.Placement with { X = moved.X, Y = moved.Y };
        ArrangeInset();
    }

    private void ArrangeInset()
    {
        if (handle == 0) return;
        var area = target.GetBounds();
        if (area.Width < 2 || area.Height < 2) return;
        bounds = area;
        var box = PreviewLayout.Box(Feed.Placement);
        var next = (X: area.Left + (int)Math.Round(box.Left), Y: area.Top + (int)Math.Round(box.Top),
            Side: Math.Max(1, (int)Math.Round(box.Width)));
        if (next == last) return;
        const uint noActivateOrReorder = 0x14;
        if (SetWindowPos(handle, 0, next.X, next.Y, next.Side, next.Side, noActivateOrReorder)) last = next;
    }
}
