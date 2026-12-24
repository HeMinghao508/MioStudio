using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MioStudio.Capture;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

internal static class DevicePicker
{
    static Button Trigger(TextBlock value)
    {
        var menu = Btn(Pair(value, Glyph("\uE70D", 10, "Muted").Pad(9, 1, 0, 0)), () => { }, "Field");
        menu.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        menu.MinWidth = 84;
        menu.Height = 30;
        return menu;
    }

    internal static Button Choice(string value, Func<IEnumerable<(string Label, Action Action)>> options,
        double maxWidth = 190)
    {
        var label = Txt(value);
        label.MaxWidth = maxWidth;
        var menu = Trigger(label);
        PressMenu.Attach(menu, options, value);
        AutomationProperties.SetName(menu, value);
        return menu;
    }

    internal static Grid Create(string symbol, string label, AudioDevice? device,
        Func<IReadOnlyList<AudioDevice>> enumerate, Action<AudioDevice?> select, FrameworkElement? indicator = null)
    {
        var icon = Glyph(symbol, 16).Pad(0, 0, 12, 0);
        var heading = Row(icon, Txt(label));
        if (indicator != null) heading.Children.Add(indicator.Pad(10, 0, 0, 0));
        string off = L("关闭", "Off");
        var name = Txt("");
        name.MaxWidth = 190;
        var menu = Trigger(name);
        void Refresh()
        {
            icon.Foreground = B(device == null ? "Muted" : "Bright");
            name.Text = device?.Name ?? off;
            menu.ToolTip = device?.Name;
            PressMenu.SetCurrent(menu, name.Text);
            AutomationProperties.SetName(menu, label + " · " + name.Text);
        }
        void Change(AudioDevice? value)
        {
            select(value);
            device = value;
            Refresh();
        }
        IEnumerable<(string, Action)> Options()
        {
            yield return (off, () => Change(null));
            IReadOnlyList<AudioDevice> devices;
            try { devices = enumerate(); }
            catch (Exception ex) { App.Log(ex); devices = []; }
            foreach (var item in devices) yield return (item.Name, () => Change(item));
            if (devices.Count == 0) yield return (L("未检测到设备", "No device available"), () => { });
        }
        PressMenu.Attach(menu, Options);
        Refresh();
        var row = Pair(heading, menu);
        row.SizeChanged += (_, _) => name.MaxWidth = Math.Clamp(row.ActualWidth - heading.DesiredSize.Width - 55, 64, 190);
        return row;
    }
}

internal sealed class RecordingAudio(bool microphone, Func<IReadOnlyList<AudioDevice>> enumerate,
    Func<AudioDevice, bool, IAudioLevelMonitor> connect)
{
    internal RecordingAudio(bool microphone) : this(microphone,
        microphone ? RecorderService.GetMicrophones : RecorderService.GetSpeakers,
        (device, input) => new AudioLevelMonitor(device, input)) { }

    private AudioDevice? active;
    private IAudioLevelMonitor? monitor;
    internal string? RecordingId => active?.Id;
    internal bool Blocked => monitor?.State is AudioLevelState.Starting or AudioLevelState.Unavailable;

    internal Task StopAsync()
    {
        var pending = monitor;
        monitor = null;
        active = null;
        return pending?.StopAsync() ?? Task.CompletedTask;
    }

    internal Grid View()
    {
        var bars = new AudioBars { Width = 19, Height = 16, VerticalAlignment = VerticalAlignment.Center };
        var warning = Txt("", 11, Dark ? "#FFC17A" : "#A44802");
        var indicator = Row(bars, warning);
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(45) };
        AudioLevelState? last = null;

        void Update()
        {
            last = monitor?.State;
            indicator.Visibility = monitor == null ? Visibility.Collapsed : Visibility.Visible;
            bars.Visibility = last is AudioLevelState.Starting or AudioLevelState.Ready ? Visibility.Visible : Visibility.Collapsed;
            warning.Text = last switch
            {
                AudioLevelState.Muted => L("已静音", "Muted"),
                AudioLevelState.Unavailable => L("不可用", "Unavailable"),
                _ => ""
            };
            bars.Clear();
            timer.IsEnabled = indicator.IsVisible && monitor != null && last != AudioLevelState.Unavailable;
        }
        void Select(AudioDevice? device)
        {
            monitor?.Dispose();
            active = device;
            monitor = device == null ? null : connect(device, microphone);
            Update();
        }
        timer.Tick += (_, _) =>
        {
            if (last != monitor?.State) Update();
            if (monitor?.State == AudioLevelState.Ready) bars.Sample(monitor.Peak);
        };
        indicator.IsVisibleChanged += (_, _) => Update();
        Update();
        return DevicePicker.Create(microphone ? "\uE720" : "\uE767",
            microphone ? L("麦克风", "Microphone") : L("系统声音", "System audio"),
            active, enumerate, Select, indicator);
    }
}

// The five ticks show the last few real endpoint peaks. Silence settles to dots.
internal sealed class AudioBars : FrameworkElement
{
    private readonly float[] levels = new float[5];
    private static ReadOnlySpan<float> Taper => [.55f, .85f, 1, .85f, .55f];

    internal void Clear()
    {
        Array.Clear(levels);
        InvalidateVisual();
    }
    internal void Sample(float peak)
    {
        float value = MathF.Sqrt(Math.Clamp(peak, 0, 1));
        if (value == 0 && levels.All(x => x == 0)) return;
        for (int i = 0; i < levels.Length - 1; i++) levels[i] = levels[i + 1];
        levels[^1] = value;
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        var brush = B(Dark ? "#58DBB5" : "#008568");
        for (int i = 0; i < levels.Length; i++)
        {
            double h = 3 + 13 * Taper[i] * levels[i];
            dc.DrawRoundedRectangle(brush, null, new Rect(i * 4, (16 - h) / 2, 2.6, h), 1.3, 1.3);
        }
    }
}
