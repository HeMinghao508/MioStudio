using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using MioStudio.Core;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    void SetPreviewOptions(int divisor, int rate)
    {
        bool resize = Prefs.PreviewDivisor != divisor;
        if (!resize && Prefs.PreviewRate == rate) return;
        bool resume = clock.IsRunning && audition == null;
        Pause();
        Prefs.PreviewDivisor = divisor;
        Prefs.PreviewRate = rate;
        SavePrefs();
        if (resize) ResetPreview();
        if (resume) Play();
    }

    static Button PreviewChoice(string title, double width, IReadOnlyList<int> choices,
        int current, Func<int, string> format, Action<int> apply)
    {
        var value = Txt(format(current), 12);
        var button = Btn(Row(value, Glyph("\uE70D", 9, "Muted").Pad(5, 1, 0, 0)), () => { }, "Field").Tip(title);
        button.Width = width;
        button.Padding = new(4, 4, 4, 4);
        PressMenu.Attach(button, () => choices.Select(n => (format(n), (Action)(() =>
        {
            apply(n);
            Update(n);
        }))));
        Update(current);
        return button;

        void Update(int choice)
        {
            value.Text = format(choice);
            PressMenu.SetCurrent(button, value.Text);
            AutomationProperties.SetName(button, title);
            AutomationProperties.SetItemStatus(button, value.Text);
        }
    }

    Grid PreviewToolbar()
    {
        Button Brush(string kind, string label) =>
            drawButtons[kind] = KeyTool(kind, label, MarkCommands[kind], () => AddMark(kind), 28);
        var tools = Row(
            Brush("arrow", L("添加箭头", "Add arrow")),
            Brush("line", L("线条", "Line")),
            Brush("rect", L("矩形", "Rectangle")),
            Brush("ellipse", L("椭圆", "Ellipse")),
            Brush("text", L("文字", "Text")),
            Brush("blur", L("区域模糊", "Blur region")),
            Brush("spotlight", MarkName("spotlight")),
            Brush("loupe", MarkName("loupe")));
        var dock = Box(tools.Inset(2), "Panel", 10);
        var compact = Tool("\uE70F", L("标注工具", "Annotation tools"), () => { }, false, 28);
        PressMenu.Attach(compact, PreviewTools);
        string Quality(int q) => q switch { 0 => Prefs.PreviewWidth + " px", 1 => L("全分辨率", "Full"), _ => $"1/{q}" };
        var resolution = PreviewChoice(L("预览分辨率", "Preview resolution"), 80, Preferences.PreviewDivisors,
            Prefs.PreviewDivisor, Quality, q => SetPreviewOptions(q, Prefs.PreviewRate));
        var rate = PreviewChoice(L("预览帧率", "Preview frame rate"), 64, Preferences.PreviewRates,
            Prefs.PreviewRate, f => $"{f} fps", f => SetPreviewOptions(Prefs.PreviewDivisor, f));
        var actions = Row(dock, compact, resolution.Pad(6, 0, 0, 0), rate.Pad(4, 0, 0, 0));

        previousVolume = 1;
        const double compactVolume = 80, fullVolume = 96;
        volumeTrack = new EditorSlider { Width = fullVolume, Minimum = 0, Maximum = 1, Value = 1 };
        volumeTrack.ToolTip = L("预览音量，不影响导出", "Monitor volume, does not affect export");
        volumeLabel = Txt(Percent(1), 11, "Muted").Pad(6, 0, 0, 0);
        volumeLabel.MinWidth = 35;
        volumeTrack.ValueChanged += (_, _) => SyncAudioButton();
        var volume = Row(volumeTrack, volumeLabel);
        // Anchor warning colors to the scale, not the changing width of the fill.
        var scale = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute, EndPoint = new(MeterWidth, 0),
            GradientStops =
            {
                new(B("#6ECE9A").Color, 0), new(B("#6ECE9A").Color, MeterFraction(-12)),
                new(B("#F1C35B").Color, MeterFraction(-6)), new(B("#F16060").Color, 1)
            }
        };
        scale.Freeze();
        meter = new Border { Background = scale, Height = 4, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new(2) };
        var readout = meterLabel = Txt("", 11, "Muted");
        meterLabel.Width = 61;
        UpdateMeter(0);
        audioToggle = Tool("\uE767", L("预览静音", "Mute preview"), () =>
            volumeTrack.Value = volumeTrack.Value > .001 ? 0 : previousVolume, false, 29);
        SyncAudioButton();
        var gauge = new Border { Width = MeterWidth, Height = 4, CornerRadius = new(2), Background = B("Track"), Child = meter };
        var toggle = Tool("\uE89F", L("切换属性面板", "Toggle inspector"), () => SetPane(!paneHidden), false, 29);
        var level = Row(audioToggle, volume, gauge, readout.Pad(6, 0, 0, 0), toggle);
        var footer = Pair(actions, level).Pad(8, 0, 8, 0);
        // Reserve both selectors and the two monitor buttons even with both inspectors open.
        double fixedWidth = resolution.Width + rate.Width + 10 + audioToggle.Width + toggle.Width;
        double toolsWidth = tools.Children.OfType<Button>().Sum(b => b.Width) + 4;
        footer.SizeChanged += (_, e) =>
        {
            // Reserve room for an operable slider before expanding the annotation menu.
            // Its 38 px thumb keeps at least 42 px of travel even with both panels open.
            double free = e.NewSize.Width - fixedWidth - 8;
            bool full = free >= toolsWidth + MeterWidth + compactVolume;
            dock.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
            compact.Visibility = full ? Visibility.Collapsed : Visibility.Visible;
            free -= full ? toolsWidth : compact.Width;
            bool slider = free >= compactVolume;
            bool showMeter = free >= MeterWidth + (slider ? compactVolume : 0);
            gauge.Visibility = showMeter ? Visibility.Visible : Visibility.Collapsed;
            if (showMeter) free -= MeterWidth;
            volume.Visibility = slider ? Visibility.Visible : Visibility.Collapsed;
            volumeTrack.Width = Math.Clamp(Math.Floor(free), compactVolume, fullVolume);
            if (slider) free -= volumeTrack.Width;
            bool showGain = slider && free >= volumeLabel.MinWidth + 6;
            volumeLabel.Visibility = showGain ? Visibility.Visible : Visibility.Collapsed;
            if (showGain) free -= volumeLabel.MinWidth + 6;
            readout.Visibility = showMeter && free >= readout.Width + 6 ? Visibility.Visible : Visibility.Collapsed;
        };
        return footer;
    }

    void SyncAudioButton()
    {
        double gain = volumeTrack.Value;
        if (gain > 0) previousVolume = gain;
        if (preview != null) preview.MonitorGain = (float)gain;
        if (gain == 0) UpdateMeter(0);
        volumeLabel.Text = Percent(gain);
        var code = gain <= .001 ? "\uE74F" : gain < .5 ? "\uE993" : "\uE767";
        if (audioToggle.Content is not TextBlock icon || icon.Text != code) audioToggle.Content = Glyph(code, 15, "Muted");
    }
}
