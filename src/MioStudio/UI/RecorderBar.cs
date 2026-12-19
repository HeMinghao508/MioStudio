using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MioStudio.Capture;
using MioStudio.Core;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

sealed class RecorderBar : Window
{
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint hwnd, int id);
    readonly TextBlock status = Txt("", 14, "Text", true);
    readonly Stopwatch elapsed = new();
    readonly TaskCompletionSource<bool> stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Button pause, stop, hide, cancel;
    bool saving;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    RecorderService? recording;
    readonly CaptureTarget target;
    bool finished, checkQueued, firstLayout = true;
    nint handle;
    internal nint ControlHandle => handle;

    public RecorderBar(CaptureTarget target, bool showAllKeys = false)
    {
        this.target = target;
        Title = "MioStudio • REC";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.CanMinimize;
        ShowInTaskbar = true;
        Topmost = true;
        Background = Brushes.Transparent;
        Cursor = Cursors.Arrow;
        SizeToContent = SizeToContent.WidthAndHeight;
        status.MinWidth = 72;
        pause = Tool("\uE769", L("暂停 / 继续", "Pause / Resume"), Toggle);
        stop = Tool("\uE71A", L("完成", "Finish"), () => stopped.TrySetResult(true));
        var hideHint = L("最小化到任务栏，点击 MioStudio 恢复", "Minimize to the taskbar. Click MioStudio to restore.");
        if (showAllKeys) hideHint += L("\n最小化时暂停保存普通键名。", "\nSaving ordinary key names pauses while minimized.");
        hide = Tool("\uE921", hideHint, ToggleVisibility);
        cancel = Tool("\uE74D", L("放弃本次录制", "Discard recording"), Cancel);
        pause.IsEnabled = stop.IsEnabled = false;
        var controls = Row(Glyph("\uE76F", 13, "Dim").Pad(5, 0, 10, 0), Glyph("\uEA3A", 13, "Red").Pad(0, 0, 7, 0),
            status, pause, stop, hide, cancel);
        if (showAllKeys)
        {
            var notice = Row(Glyph("\uE765", 15).Pad(0, 0, 5, 0), Txt(L("全部按键", "All keys"), 12, "Text", true));
            controls.Children.Insert(3, notice.Pad(0, 0, 8, 0).Tip(L("正在保存单键和组合键的键名", "Saving individual key names and shortcuts")));
        }
        Content = Box(controls.Inset(7));
        MouseLeftButtonDown += (_, _) => DragMove();
        Closing += (_, e) => { if (!finished) { e.Cancel = true; stopped.TrySetResult(true); } };
        SourceInitialized += (_, _) =>
        {
            handle = new WindowInteropHelper(this).Handle;
            RecorderService.ExcludeFromCapture(handle);
            HwndSource.FromHwnd(handle)?.AddHook(WindowMessage);
        };
        SizeChanged += (_, _) => CheckAfterLayout();
        // A restore from the Windows taskbar can bypass ShowControls without a size change.
        StateChanged += (_, _) => { if (WindowState == WindowState.Normal) CheckAfterLayout(); };
        timer.Tick += (_, _) =>
        {
            if (!saving) status.Text = Clock(elapsed.Elapsed.TotalSeconds);
            else
            {
                string label = recording?.IsRecovering == true ? L("正在恢复", "Recovering") : L("正在保存", "Saving");
                status.Text = $"{label}  {elapsed.Elapsed.TotalSeconds:0} s";
            }
        };
    }

    public void ShowControls()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (!IsVisible) Show();
        Position(firstLayout);
        // Moving to a different monitor can resize the HWND again before first paint.
        if (firstLayout) CheckAfterLayout();
    }

    // On first show use the recording monitor. Later, keep a dragged position if it
    // is still usable. Never mix WPF's system work area with per-monitor DIP units.
    internal static (int X, int Y) Placement(CaptureTarget.Bounds bar, CaptureTarget.Bounds work, double dpi, bool first)
    {
        int right = Math.Max(work.Left, work.Right - bar.Width);
        int bottom = Math.Max(work.Top, work.Bottom - bar.Height);
        if (first || bar.Top >= work.Bottom || bar.Bottom <= work.Top || bar.Left >= work.Right || bar.Right <= work.Left)
            return (work.Left + (right - work.Left) / 2, Math.Max(work.Top, bottom - (int)Math.Round(24 * dpi)));
        return (Math.Clamp(bar.Left, work.Left, right), Math.Clamp(bar.Top, work.Top, bottom));
    }

    void Position(bool first)
    {
        if (finished || !IsVisible || WindowState == WindowState.Minimized ||
            !CaptureTarget.GetWindowRect(handle, out var bar) || bar.Width <= 0 || bar.Height <= 0) return;
        var work = CaptureTarget.WorkArea(handle, first ? target : null);
        if (work.Width <= 0 || work.Height <= 0) return;
        var (x, y) = Placement(bar, work, VisualTreeHelper.GetDpi(this).DpiScaleY, first);
        if (bar.Left == x && bar.Top == y) return;
        const uint moveOnly = 0x0001 | 0x0004 | 0x0010; // NOSIZE | NOZORDER | NOACTIVATE
        SetWindowPos(handle, 0, x, y, 0, 0, moveOnly);
    }

    void CheckAfterLayout()
    {
        if (checkQueued || finished || !IsVisible) return;
        checkQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            checkQueued = false;
            Position(firstLayout);
            firstLayout = false;
        }, DispatcherPriority.Loaded);
    }

    nint WindowMessage(nint hwnd, int msg, nint id, nint lp, ref bool handled)
    {
        const int displayChanged = 0x7E, settingsChanged = 0x1A, dpiChanged = 0x2E0, dragEnded = 0x232;
        if (msg is displayChanged or settingsChanged or dpiChanged or dragEnded) CheckAfterLayout();
        if (msg != 0x312 || saving) return 0;
        handled = true;
        if (id == 1) Toggle();
        if (id == 2) stopped.TrySetResult(true);
        if (id == 3) ToggleVisibility();
        return 0;
    }
    internal void ToggleVisibility()
    {
        if (!IsVisible || WindowState == WindowState.Minimized) ShowControls();
        else WindowState = WindowState.Minimized;
    }
    async void Toggle()
    {
        if (recording == null || saving || !pause.IsEnabled) return;
        pause.IsEnabled = false;
        bool pausing = elapsed.IsRunning;
        bool confirmed = await recording.SetPausedAsync(pausing);
        if (saving || finished) return;
        if (!confirmed) { stopped.TrySetResult(true); return; }
        if (pausing) { elapsed.Stop(); pause.Content = Glyph("\uE768"); }
        else { elapsed.Start(); pause.Content = Glyph("\uE769"); }
        pause.IsEnabled = true;
    }
    void Cancel()
    {
        if (recording == null || MessageBox.Show(this, L("放弃并删除本次录制？", "Discard this recording?"), "MioStudio", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            stopped.TrySetResult(false);
    }

    internal bool Started => recording != null;

    public async Task<PointerTrack?> Run(RecorderService service, Func<Task> start)
    {
        RegisterHotKey(handle, 1, 0x4006, 0x78);
        RegisterHotKey(handle, 2, 0x4006, 0x79);
        if (RegisterHotKey(handle, 3, 0x4006, 0x7A))
            hide.ToolTip += "\nCtrl + Shift + F11";
        for (int n = Prefs.Countdown; n > 0; n--)
        {
            status.Text = $"{n}";
            if (await Task.WhenAny(stopped.Task, Task.Delay(1000)) == stopped.Task) return null;
        }
        status.Text = "•••";
        service.Failed += _ => stopped.TrySetResult(true);
        await start();
        recording = service;
        elapsed.Start();
        timer.Start();
        pause.IsEnabled = stop.IsEnabled = true;
        bool save = await stopped.Task;
        saving = true;
        ShowControls();
        pause.IsEnabled = stop.IsEnabled = hide.IsEnabled = cancel.IsEnabled = false;
        elapsed.Restart();
        status.Text = L("正在保存", "Saving");
        var track = await service.StopAsync();
        return save ? track : null;
    }
    public void Finish()
    {
        if (handle != 0)
            for (int id = 1; id <= 3; id++) UnregisterHotKey(handle, id);
        finished = true;
        recording = null;
        timer.Stop();
        Close();
    }
}
