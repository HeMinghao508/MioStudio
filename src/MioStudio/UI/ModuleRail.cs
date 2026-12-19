using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    // Keep a single set of buttons through inspector changes and resizing.
    // Timeline selections still open their own per-clip properties.
    sealed class ModuleRail : StackPanel
    {
        readonly Grid grid = new();
        readonly List<(Tab? Page, Button Button, FrameworkElement Icon, TextBlock Name)> buttons = [];
        readonly Dictionary<Tab, FrameworkElement> dividers = [];
        Tab? selected;
        int columns = 1;
        double measuredHeight = -1;

        public ModuleRail(Action<Tab> open, bool left)
        {
            Children.Add(grid);
            void Add(Tab? page, string code, string caption)
            {
                var icon = ToolIcon(code);
                icon.HorizontalAlignment = HorizontalAlignment.Center;
                if (icon is TextBlock glyph) { glyph.Height = 19; glyph.FontSize = 17; }
                else icon.Width = icon.Height = 16;
                var name = Txt(caption, 11, "Muted");
                name.HorizontalAlignment = HorizontalAlignment.Center;
                var button = Btn(Stack(icon, name), () => { if (page is Tab section) open(section); });
                if (page is Tab module)
                {
                    button.Tip(Label(module));
                    AutomationProperties.SetName(button, Label(module));
                }
                else
                    FeedbackMenu.Attach(button.Tip(FeedbackMenu.Label), this);
                button.Padding = new(0);
                button.VerticalAlignment = VerticalAlignment.Stretch;
                buttons.Add((page, button, icon, name));
                grid.Children.Add(button);
            }

            void DivideBefore(Tab page)
            {
                var line = Separator().Pad(9, 0, 9, 0);
                line.VerticalAlignment = VerticalAlignment.Center;
                line.IsHitTestVisible = false;
                dividers.Add(page, line);
                grid.Children.Add(line);
            }

            if (left)
            {
                Add(Tab.Captions, "\uE7F0", L("字幕", "Captions"));
                Add(Tab.SpeechCut, "\uE720", L("口播", "Speech"));
                return;
            }
            Add(Tab.Scene, "\uE790", L("画布", "Canvas"));
            Add(Tab.Cursor, "pointer", L("光标", "Cursor"));
            Add(Tab.Input, "\uE765", L("按键", "Keys"));
            Add(Tab.Mark, "\uE70F", L("标注", "Markup"));
            Add(Tab.Webcam, "\uE714", L("摄像头", "Camera"));
            Add(Tab.Mixer, "\uE767", L("音频", "Audio"));
            DivideBefore(Tab.Settings);
            Add(Tab.Settings, "\uE713", L("设置", "Settings"));
            Add(null, FeedbackMenu.Icon, L("反馈", "Feedback"));
        }

        protected override Size MeasureOverride(Size constraint)
        {
            // Reflow before measuring. An oversized stack can be clipped without a SizeChanged event.
            if (double.IsFinite(constraint.Height) && measuredHeight != constraint.Height)
            {
                measuredHeight = constraint.Height;
                ArrangeTools(measuredHeight);
            }
            return base.MeasureOverride(constraint);
        }

        void ArrangeTools(double height)
        {
            bool labels = height >= 305 || buttons.Count == 2;
            // A single icon row needs 28 px plus margins, with 16 px for insets and the divider.
            columns = height < buttons.Count * 30 + 16 && buttons.Count > 2 ? 2 : 1;
            bool narrow = columns == 2;
            int rows = (buttons.Count + columns - 1) / columns;
            double inset = narrow ? 2 : 5;
            double gap = narrow ? 0 : labels ? 9 : 6;
            double room = Math.Max(0, height - 2 * inset - dividers.Count * gap);
            double step = Math.Min(room / rows, narrow ? 47 : labels ? 54 : 40);
            bool dense = labels && step < 44;
            grid.Margin = new(inset);
            grid.ColumnDefinitions.Clear();
            grid.RowDefinitions.Clear();
            for (int i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new());
            for (int i = 0; i < buttons.Count; i++)
            {
                var (page, button, icon, name) = buttons[i];
                if (page is Tab section && dividers.TryGetValue(section, out var divider))
                {
                    divider.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
                    if (!narrow)
                    {
                        Grid.SetRow(divider, grid.RowDefinitions.Count);
                        grid.RowDefinitions.Add(new() { Height = new(gap) });
                    }
                }
                if (i % columns == 0) grid.RowDefinitions.Add(new() { Height = new(step) });
                button.At(i % columns, grid.RowDefinitions.Count - 1);
                button.Margin = narrow ? new(1) : new(0, 1, 0, 1);
                if (icon is TextBlock) icon.Height = dense ? 17 : 19;
                name.Margin = new(0, dense ? 0 : 2, 0, 0);
                name.Visibility = labels ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        public void Highlight(Tab? current)
        {
            if (selected == current) return;
            selected = current;
            foreach (var (page, button, icon, name) in buttons)
            {
                bool active = page != null && page == current;
                button.Background = B(active ? "Tint" : "Transparent");
                name.Foreground = B(active ? "Bright" : "Muted");
                name.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                var ink = B(active ? "Bright" : "Text");
                if (icon is TextBlock glyph) glyph.Foreground = ink;
                else if (icon is System.Windows.Shapes.Path path)
                {
                    path.Stroke = ink;
                    if (path.Fill != null) path.Fill = ink;
                }
            }
        }

        public bool Navigate(Key key)
        {
            int i = buttons.FindIndex(item => item.Button.IsKeyboardFocused);
            if (i < 0) return false;
            int next = key switch
            {
                Key.Home => 0,
                Key.End => buttons.Count - 1,
                Key.Up => i - columns,
                Key.Down => Math.Min(i + columns, buttons.Count - 1),
                Key.Left when columns > 1 => i % columns == 0 ? i : i - 1,
                Key.Right when columns > 1 => i % columns == 0 && i + 1 < buttons.Count ? i + 1 : i,
                _ => -1
            };
            return (uint)next < (uint)buttons.Count && buttons[next].Button.Focus();
        }
    }
}
