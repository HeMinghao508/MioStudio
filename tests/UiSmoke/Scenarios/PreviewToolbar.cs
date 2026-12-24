using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MioStudio.Core;
using MioStudio.UI;

sealed partial class UiScenarios
{
    Grid PreviewStage() => (Grid)Value<Image>("screen").Parent;

    void CheckPreviewBar(string name)
    {
        var stage = PreviewStage();
        var buttons = Buttons(stage).Where(b => b.IsVisible).ToArray();
        var resolution = buttons.Single(b => Name(b) == Kit.L("预览分辨率", "Preview resolution"));
        var rate = buttons.Single(b => Name(b) == Kit.L("预览帧率", "Preview frame rate"));
        var bounds = new Rect(stage.RenderSize);
        Rect Area(FrameworkElement b) => b.TransformToAncestor(stage).TransformBounds(new Rect(b.RenderSize));
        bool Reachable(FrameworkElement b)
        {
            var center = b.TranslatePoint(new Point(b.ActualWidth / 2, b.ActualHeight / 2), window);
            return b.IsEnabled && bounds.Contains(Area(b)) && window.InputHitTest(center) is DependencyObject target &&
                (b == target || b.IsAncestorOf(target));
        }
        CheckThat(Area(resolution).Top >= stage.ActualHeight - 44 && Area(resolution).Right < Area(rate).Left &&
            buttons.Any(b => Area(b).Right < Area(resolution).Left) && Area(rate).Right <= Area(Value<Button>("audioToggle")).Left &&
            buttons.All(Reachable), $"{name} keeps both preview selectors between reachable annotation and audio controls");
        if (stage.ActualWidth >= 400)
        {
            var volume = Value<Slider>("volumeTrack");
            CheckThat(volume.IsVisible && volume.ActualWidth >= 80 && Reachable(volume) &&
                Area(volume).Left >= Area(Value<Button>("audioToggle")).Right - .1,
                $"{name} keeps the preview volume slider reachable after toolbar reflow");
        }
    }

    static Button[] MenuEntries(Button button)
    {
        var menu = PressMenu.Toggle(button) ?? throw new Exception("Could not open " + Name(button));
        return Buttons(VisualTreeHelper.GetChild(menu, 0)).ToArray();
    }

    void CheckCompactPreviewTools()
    {
        var tools = Buttons(PreviewStage()).Single(b => Name(b) == "标注工具");
        var options = MenuEntries(tools);
        CheckThat(tools.IsVisible && options.Length == 9 && options.Any(b => Name(b) == "玻璃放大") && options.Any(b => Name(b) == "箭头"),
            "A narrow preview retains the annotation menu");
        Press(window, Key.Escape);
    }

    async Task CheckPreviewChoicesAsync()
    {
        var stage = PreviewStage();
        var res = Buttons(stage).Single(b => Name(b) == "预览分辨率");
        var rate = Buttons(stage).Single(b => Name(b) == "预览帧率");
        var settings = Value<ContentControl>("inspector").Content;
        var original = Project();
        var player = Value<Preview>("preview");
        void Choose(Button trigger, string from, string to, int count)
        {
            var options = MenuEntries(trigger);
            var marked = options.Single(b => Tree(b).OfType<TextBlock>().Any(t => t.Text == "\uE73E"));
            CheckThat(options.Length == count && Name(marked) == from, $"Preview menu marks {from}");
            Hit(options.Single(b => Name(b) == to));
            window.UpdateLayout();
            CheckThat(Tree(trigger).OfType<TextBlock>().Any(t => t.Text == to && t.IsVisible),
                $"Preview selector displays {to}");
        }

        Run("Play");
        Choose(rate, "60 fps", "30 fps", 4);
        CheckThat(ReferenceEquals(player, Value<Preview>("preview")) && Value<System.Diagnostics.Stopwatch>("clock").IsRunning,
            "Frame rate changes keep the decoder and resume playback");
        Choose(res, "1280 px", "全分辨率", 5);
        CheckThat(!ReferenceEquals(player, Value<Preview>("preview")) && Value<System.Diagnostics.Stopwatch>("clock").IsRunning &&
            ProjectStore.LoadPreferences() is { PreviewDivisor: 1, PreviewRate: 30 },
            "Resolution rebuilds the preview and saves both choices during playback");
        Run("Pause");
        Choose(rate, "30 fps", "60 fps", 4);
        await WaitForPreview();
        await Save("PreviewSettings");
        Choose(res, "全分辨率", "1280 px", 5);
        await WaitForPreview();
        CheckThat(!Value<System.Diagnostics.Stopwatch>("clock").IsRunning && ReferenceEquals(original, Project()) &&
            ReferenceEquals(settings, Value<ContentControl>("inspector").Content) && !Value<History>("history").CanUndo &&
            ProjectStore.LoadPreferences() is { PreviewDivisor: 0, PreviewRate: 60 },
            "Paused changes preserve the inspector, project and undo history");
    }
}
