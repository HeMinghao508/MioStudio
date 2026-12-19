using System.Diagnostics;
using System.Runtime.InteropServices;
using MioStudio.Core;

namespace MioStudio.Capture;

// The recorder's Recording / Paused transitions drive this monotonic clock. Its
// frame callbacks use wall time and can stop on a static desktop, even while a
// cursor moves. Keep cursor sampling independent of the video frame rate.
internal sealed class PointerSampler : IDisposable
{
    private readonly CaptureTarget _target;
    private readonly CaptureTarget.Bounds _original;
    private readonly PointerFilter _filter;
    private readonly Stopwatch _clock = new();
    private readonly Lock _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _reader;
    private readonly CursorArchive _archive = new();
    private readonly List<PointerSample> _samples = [];
    private readonly List<ClickEvent> _clicks = [];
    private readonly List<KeyEvent> _keys = [];
    private readonly nint _controls;
    private readonly KeycapOverlay? _keycaps;
    private readonly List<double> _taps = [];
    private readonly bool[] _down = new bool[256];
    private bool _inTarget;
    private Cadence _cadence;
    private int _heldKeys;
    private bool _disposed;

    public PointerSampler(CaptureTarget target, CaptureTarget.Bounds original, nint controls, bool displayKeys = false)
    {
        _target = target;
        _original = original;
        _filter = new(target, controls);
        _controls = controls;
        if (displayKeys && controls != 0) _keycaps = new();
        _reader = new Thread(ReadInput) { IsBackground = true, Name = "MioStudio pointer" };
        _reader.Start();
    }

    public void SetRunning(bool running)
    {
        lock (_gate)
        {
            if (_disposed || _clock.IsRunning == running) return;
            if (running)
            {
                _archive.Invalidate();
                _cadence = new(Buttons());
                _clock.Start();
            }
            else
            {
                _clock.Stop();
                if (_samples.Count > 0)
                    Store(_samples[^1] with { Time = _clock.Elapsed.TotalSeconds });
            }
            _wake.Set();
        }
    }

    // Only read the three physical button flags at high frequency. Position,
    // window geometry and command chords are sampled at ~125 Hz, plus an
    // immediate sample on each button transition. Sleep indefinitely on pause.
    private void ReadInput()
    {
        int wait = Timeout.Infinite;
        while (true)
        {
            _wake.WaitOne(wait);
            lock (_gate)
            {
                if (_disposed) return;
                wait = _clock.IsRunning ? 2 : Timeout.Infinite;
                if (!_clock.IsRunning) continue;
                int buttons = Buttons();
                double time = _clock.Elapsed.TotalSeconds;
                bool initial = _cadence.First;
                if (!_cadence.Sample(time, buttons, out int pressed)) continue;
                if (_samples.Count == 0) time = 0;
                SampleCommands(time, initial);
                Sample(time, pressed, buttons);
            }
        }
    }

    internal struct Cadence(int held)
    {
        private double _next;
        public readonly bool First => _next == 0;

        public bool Sample(double time, int buttons, out int pressed)
        {
            pressed = buttons & ~held;
            if (time < _next && buttons == held) return false;
            held = buttons;
            _next = time + .007;
            return true;
        }
    }

    private static int Buttons() => (Pressed(1) ? 1 : 0) | (Pressed(2) ? 2 : 0) | (Pressed(4) ? 4 : 0);

    // The recorder bar is absent from the video. Keep the pointer moving over
    // it, but never turn a control click or subsequent drag into an edit event.
    internal sealed class PointerFilter(CaptureTarget target, nint controls)
    {
        private int _ignored;

        internal (bool Visible, bool OverControls, int Pressed, bool Down) Resolve(
            nint window, bool inside, int pressed, int buttons)
        {
            bool over = controls != 0 && window == controls;
            // A release and a new press may both occur while paused.
            _ignored &= buttons & ~pressed;
            if (over) _ignored |= pressed;
            bool visible = inside && (over ? target.Available : target.IncludesWindow(window));
            return (visible, over, visible && !over ? pressed : 0, visible && (buttons & ~_ignored) != 0);
        }
    }

    private void Sample(double time, int pressed, int buttons)
    {
        var cursor = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        bool available = GetCursorInfo(ref cursor);
        var point = cursor.Position;
        var rect = available ? _target.GetBounds() : default;
        bool inside = point.X >= rect.Left && point.X < rect.Right && point.Y >= rect.Top && point.Y < rect.Bottom;
        // A drag can start on the bar outside a window recording's bounds.
        var window = available && (inside || pressed != 0) ? GetAncestor(WindowFromPoint(point), 2) : 0;
        var hit = _filter.Resolve(window, inside, pressed, buttons);
        var last = _samples.Count == 0 ? new PointerSample(0, .5f, .5f, "hidden") : _samples[^1];
        PointerSample sample;
        if (hit.Visible)
        {
            var (x, y) = MapToVideo(_original, rect, point.X, point.Y);
            var (shape, asset) = hit.OverControls ? _archive.Arrow(time) :
                _archive.Observe(cursor.Flags == 1 ? cursor.Handle : 0, time);
            sample = new(time, x, y, shape, hit.Down, asset);
            for (int button = 0; button < 3; button++)
                if ((hit.Pressed & (1 << button)) != 0) _clicks.Add(new(time, x, y, button));
        }
        else sample = new(time, last.X, last.Y, "hidden");
        Store(sample);
    }

    private void Store(PointerSample sample)
    {
        // For a stationary cursor retain both ends of the hold, otherwise the next
        // move would interpolate across the entire idle interval.
        if (_samples.Count > 1 && sample == _samples[^1] with { Time = sample.Time } &&
            sample == _samples[^2] with { Time = sample.Time })
            _samples[^1] = sample;
        else
            _samples.Add(sample);
    }

    // WindowRecordingSource stretches uniformly inside the initial frame after a resize.
    internal static (float X, float Y) MapToVideo(CaptureTarget.Bounds original, CaptureTarget.Bounds bounds, int x, int y)
    {
        float scale = Math.Min((float)original.Width / bounds.Width, (float)original.Height / bounds.Height);
        return (Math.Clamp(.5f + (x - bounds.Left - bounds.Width * .5f) * scale / original.Width, 0, 1),
                Math.Clamp(.5f + (y - bounds.Top - bounds.Height * .5f) * scale / original.Height, 0, 1));
    }

    // Tap sounds need only time. Additional display labels are confined to an
    // explicitly enabled take with a visible recording indicator.
    private void SampleCommands(double time, bool initial)
    {
        if (!_target.IncludesCommands(GetForegroundWindow()))
        {
            _heldKeys = 0;
            _inTarget = false;
            return;
        }
        initial |= !_inTarget;
        _inTarget = true;
        foreach (byte code in TapCodes)
        {
            bool down = Pressed(code);
            if (!initial && down && !_down[code]) _taps.Add(time);
            _down[code] = down;
        }
        bool ctrl = Pressed(0x11), alt = Pressed(0x12), win = Pressed(0x5b) || Pressed(0x5c);
        bool display = _keycaps != null && CaptureTarget.Visible(_controls);
        if (_keycaps != null)
        {
            if (initial || !display) _keycaps.Leave();
            if (display)
            {
                _down[0x11] = ctrl;
                _down[0x12] = alt;
                _down[0x5B] = win;
                _down[0x10] = Pressed(0x10);
                foreach (byte key in KeycapOverlay.AdditionalKeys) _down[key] = Pressed(key);
                _keycaps.Update(time, _down);
            }
        }
        var commands = (ctrl, alt, win) switch
        {
            (true, false, false) => "ACFKNOPRSTVWXYZ",
            (false, true, false) => "\t",
            (false, false, true) => "DEIRS",
            _ => ""
        };
        if (commands.Length == 0)
        {
            _heldKeys = 0;
            return;
        }
        int held = 0;
        for (var i = 0; i < commands.Length; i++)
        {
            char key = commands[i];
            if (!_down[key]) continue;
            held |= 1 << i;
            if (!initial && (_heldKeys & (1 << i)) == 0)
            {
                string prefix = win ? "Win" : alt ? "Alt" : "Ctrl";
                string label = key == '\t' ? "Tab" : key.ToString();
                bool shift = display ? _down[0x10] : Pressed(0x10);
                var shortcut = new KeyEvent(time, $"{prefix} + {(shift ? "Shift + " : "")}{label}");
                _keys.Add(shortcut);
                if (!display) _keycaps?.IncludeShortcut(shortcut);
            }
        }
        _heldKeys = held;
    }

    // Exclude modifiers, mouse buttons, media keys and IME packet codes.
    private static readonly byte[] TapCodes = Enumerable.Range(8, 220)
        .Where(k => k is 8 or 9 or 13 or 27 or (>= 32 and <= 40) or 45 or 46
            or (>= 48 and <= 57) or (>= 65 and <= 90) or (>= 96 and <= 135)
            or (>= 186 and <= 192) or (>= 219 and <= 223) or 226)
        .Select(k => (byte)k).ToArray();

    public PointerTrack Finish()
    {
        Dispose();
        return new([.. _samples], [.. _clicks], [.. _keys])
        {
            Assets = _archive.ToArray(), Taps = [.. _taps], DisplayKeys = _keycaps?.Finish()
        };
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _clock.Stop();
            _wake.Set();
        }
        _reader.Join();
        _wake.Dispose();
    }

    private static bool Pressed(int code) => GetAsyncKeyState(code) < 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public int Size, Flags;
        public nint Handle;
        public Point Position;
    }

    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
}
