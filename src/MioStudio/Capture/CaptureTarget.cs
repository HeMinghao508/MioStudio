using System.Runtime.InteropServices;
using ScreenRecorderLib;

namespace MioStudio.Capture;

public sealed record AudioDevice(string Name, string Id);

public sealed class CaptureTarget
{
    public string Name { get; }
    public bool IsWindow => Handle != 0;
    internal nint Handle { get; }
    internal uint OwnerId => _pid;
    internal string? DisplayName => _display;
    private readonly string? _display;
    private readonly uint _pid;
    private readonly Bounds _screen;
    private readonly nint _monitor;

    private CaptureTarget(string display, Bounds area, nint monitor)
    {
        Name = $"{display.Replace(@"\\.\DISPLAY", "Display ")}  ·  {area.Width} × {area.Height}";
        _screen = area;
        _display = display;
        _monitor = monitor;
    }

    internal CaptureTarget(string title, nint handle)
    {
        Name = title;
        Handle = handle;
        if (GetWindowThreadProcessId(handle, out _pid) == 0) _pid = 0;
    }

    public override string ToString() => Name;

    internal static IReadOnlyList<CaptureTarget> Enumerate()
    {
        var result = new List<CaptureTarget>();
        EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                var item = new CaptureTarget(info.Device, info.Rect, monitor);
                if ((info.Flags & 1) == 1) result.Insert(0, item);
                else result.Add(item);
            }
            return true;
        }, 0);
        foreach (var window in Recorder.GetWindows())
        {
            if (window.Pid != Environment.ProcessId && !window.IsMinmimized() &&
                !string.IsNullOrWhiteSpace(window.Title))
                result.Add(new CaptureTarget(window.Title, window.Handle));
        }
        return result;
    }

    internal bool IncludesWindow(nint hwnd)
    {
        if (GetWindowThreadProcessId(hwnd, out var pid) == 0 || pid == 0) return false;
        return IsWindow ? Handle == hwnd && _pid == pid : pid != Environment.ProcessId;
    }

    internal bool IncludesCommands(nint foreground) => foreground != 0 && IncludesWindow(foreground) &&
        (IsWindow || MonitorFromWindow(foreground, 0) == _monitor);

    internal static bool Visible(nint window) => window != 0 && !IsIconic(window) && IsWindowVisible(window);
    internal bool Available => !IsWindow || (IncludesWindow(Handle) && Visible(Handle));

    internal RecordingSourceBase CreateSource()
    {
        if (IsWindow)
        {
            if (!Available)
                throw new InvalidOperationException("The selected window was closed or minimized.");
            return new WindowRecordingSource(Handle) { IsCursorCaptureEnabled = false };
        }
        return new DisplayRecordingSource(_display)
        {
            RecorderApi = RecorderApi.WindowsGraphicsCapture,
            IsCursorCaptureEnabled = false
        };
    }

    internal Bounds GetBounds()
    {
        if (!IsWindow) return _screen;
        const uint ExtendedFrameBounds = 9;
        // DWM reports visible physical pixels, excluding the invisible resize gutter.
        if (DwmGetWindowAttribute(Handle, ExtendedFrameBounds, out var rect, Marshal.SizeOf<Bounds>()) < 0)
            GetWindowRect(Handle, out rect);
        return rect;
    }

    // Use physical pixels for both the display work area and native window bounds.
    // The taskbar, scaling or even the monitor set can change after source selection.
    internal static Bounds WorkArea(nint window, CaptureTarget? source = null)
    {
        const uint nearest = 2;
        nint monitor = source is { IsWindow: false } ? source._monitor :
            MonitorFromWindow(source?.Handle ?? window, nearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (GetMonitorInfo(monitor, ref info) ||
            GetMonitorInfo(MonitorFromWindow(window, nearest), ref info))
            return info.Work;
        return default;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Bounds
    {
        public int Left, Top, Right, Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public Bounds Rect, Work;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    private delegate bool MonitorCallback(nint monitor, nint dc, nint rect, nint data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint rect, MonitorCallback callback, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint hwnd, uint attribute, out Bounds rect, int size);
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(nint hwnd, out Bounds rect);
}
