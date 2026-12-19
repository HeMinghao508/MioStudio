using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace MioStudio.UI;

internal static partial class Kit
{
    internal static UniformGrid Choices(string[] labels, int index, Action<int> choose, int columns = 0)
    {
        var row = new UniformGrid { Columns = columns > 0 ? columns : labels.Length };
        for (int i = 0; i < labels.Length; i++)
        {
            int j = i;
            var b = Btn(Txt(labels[i], 12), () => choose(j));
            b.Padding = new(3, 3, 3, 3);
            System.Windows.Automation.AutomationProperties.SetName(b, labels[i]);
            row.Children.Add(b.Inset(2));
        }
        HighlightChoice(row, index);
        return row;
    }

    internal static void HighlightChoice(UniformGrid row, int index)
    {
        for (int i = 0; i < row.Children.Count; i++)
        {
            var button = (Button)row.Children[i];
            button.Background = B(i == index ? "Tint" : "Field");
            ((TextBlock)button.Content).Foreground = B(i == index ? "Bright" : "Text");
        }
    }

    internal static UniformGrid Palette(string selected, Action<string> change, string[]? shades = null)
    {
        shades ??= ["#FFFFFF", "#19191B", "#FF655F", "#FFCE53", "#4FD6A5", "#649DFF", "#AD82FA", "#FF93C2"];
        var colors = new UniformGrid { Columns = shades.Length };
        foreach (var color in shades)
        {
            var sample = new Border
            {
                Width = 21,
                Height = 21,
                CornerRadius = new(12),
                Background = B(color)
            };
            var b = Btn(sample, () => change(color));
            b.Tag = color;
            System.Windows.Automation.AutomationProperties.SetName(b, color);
            b.Padding = new(0);
            colors.Children.Add(b);
        }
        HighlightPalette(colors, selected);
        return colors.Pad(0, 7, 0, 0);
    }

    internal static void HighlightPalette(UniformGrid colors, string selected)
    {
        foreach (Button button in colors.Children)
        {
            var sample = (Border)button.Content;
            bool active = string.Equals(button.Tag as string, selected, StringComparison.OrdinalIgnoreCase);
            var border = B(active ? "Accent" : "Line");
            if (sample.BorderBrush == border) continue;
            sample.BorderBrush = border;
            sample.BorderThickness = new(active ? 3 : 1);
        }
    }
}
