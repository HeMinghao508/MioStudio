using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using MioStudio.Core;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    enum PresetEdit { Update, Rename, Delete }

    static bool SavePresetChanges(Preferences next)
    {
        try
        {
            ProjectStore.SavePreferences(next);
            Prefs.Styles = next.Styles;
            Prefs.AnnotationStyles = next.AnnotationStyles;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            App.Log(ex);
            return false;
        }
    }

    static string PresetName(string key, StylePreset preset) =>
        !string.IsNullOrWhiteSpace(preset.Name) ? preset.Name :
        key.StartsWith("All", StringComparison.Ordinal) ? L($"预设 {key[3..]}", $"Preset {key[3..]}") : key;

    static string ClickSummary(ActionSounds s) => !s.Mouse ? L("点击关闭", "Clicks off") :
        (s.Preset == "mechanical" ? L("点击  机械", "Mechanical clicks") : L("点击  经典", "Classic clicks")) + $" {s.MouseVolume * 100:0}%";

    static string SoundSummary(ActionSounds? s) => s is not { Valid: true } ? L("沿用工程音效", "Keep project sounds") :
        ClickSummary(s) + "   ·   " + (s.Keyboard ? L($"键盘 {s.KeyboardVolume * 100:0}%", $"Typing {s.KeyboardVolume * 100:0}%")
                                              : L("键盘关闭", "Typing off"));

    FrameworkElement PresetPanel(Action close)
    {
        Pause();
        var snapshot = StylePreset.Take(P);
        static TextBox NameField(string value) => new()
        {
            Text = value, MaxLength = 28, Height = 34, Padding = new(9, 1, 9, 1),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        string DefaultName(int n) => L($"预设 {n}", $"Preset {n}");
        int slot = 1;
        while (Prefs.Styles.ContainsKey("All" + slot) || PresetNameTaken(DefaultName(slot))) slot++;
        var name = NameField(DefaultName(slot));
        AutomationProperties.SetName(name, L("预设名称", "Preset name"));
        name.GotKeyboardFocus += (_, _) => name.SelectAll();
        var status = Note("").Pad(6, 6, 6, 0);
        status.Visibility = Visibility.Collapsed;
        Action? cancelPending = null;
        var rows = Stack();
        var list = Scroll(rows);
        list.Focusable = false;
        var choices = new List<Button>();
        var content = GridOf([0], -1, -1, -1, 0);
        content.Width = 392;
        content.MaxHeight = 446;
        var add = Btn(L("保存", "Save"), Create, "Text", "Base").Tip(SoundSummary(snapshot.Sounds));
        add.MinWidth = 70;
        add.Height = name.Height;
        content.Children.Add(Pair(name, add.Pad(8, 0, 0, 0)).Pad(12, 12, 12, 0));
        content.Children.Add(status.At(0, 1));
        content.Children.Add(Separator().Pad(12, 11, 12, 5).At(0, 2));
        content.Children.Add(list.Pad(6, 0, 6, 7).At(0, 3));
        content.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && cancelPending != null)
            {
                e.Handled = true;
                CancelEdit();
            }
        };

        void CancelEdit()
        {
            cancelPending?.Invoke();
            cancelPending = null;
            name.IsEnabled = add.IsEnabled = true;
            status.Visibility = Visibility.Collapsed;
        }

        void Warn(string message)
        {
            status.Foreground = B("Red");
            status.Text = message;
            status.Visibility = Visibility.Visible;
        }

        bool Write(string key, StylePreset? preset, bool promote = false)
        {
            if (preset != null && (string.IsNullOrWhiteSpace(preset.Name) || preset.Name.Any(char.IsControl) || PresetNameTaken(preset.Name, key)))
            {
                Warn(L("名称无效或已存在", "Invalid or duplicate name"));
                return false;
            }
            // Only publish the change to the menu after the atomic settings write succeeds.
            var updated = new Dictionary<string, StylePreset>(Prefs.Styles);
            if (preset == null)
            {
                if (!updated.Remove(key)) return false;
            }
            else
            {
                if (promote)
                    preset = preset with { SavedOrder = updated.Values.Select(s => s.SavedOrder).DefaultIfEmpty().Max() + 1 };
                updated[key] = preset;
            }
            if (SavePresetChanges(Prefs with { Styles = updated })) return true;
            Warn(L("无法写入设置，原预设已保留。", "Save failed. Presets unchanged."));
            return false;
        }

        void Create()
        {
            if (cancelPending == null && Write("All" + slot, snapshot with { Name = name.Text.Trim() }, promote: true))
                close();
        }

        void Populate()
        {
            CancelEdit();
            if (rows.IsKeyboardFocusWithin) name.Focus();
            choices.Clear();
            rows.Children.Clear();
            if (Prefs.PersonalRecordingStyle() == null)
                AddRow(null, L(StylePreset.NoPaddingChinese, StylePreset.NoPaddingEnglish), StylePreset.NoPadding);
            foreach (var (key, style) in Prefs.SavedPresets())
                AddRow(key, PresetName(key, style), style);
        }

        void AddRow(string? key, string title, StylePreset style)
        {
            var row = GridOf([0]).Pad(0, 1, 0, 1);
            row.Height = 54;
            row.Tag = key;
            var tip = title + "\n" + SoundSummary(style.Sounds);
            var info = Stack(Txt(title, 13, "Text", true).Tip(tip),
                Txt(PresetSummary(style), 11, "Muted").Pad(0, 3, 0, 0));
            info.VerticalAlignment = VerticalAlignment.Center;
            var layout = GridOf([-1, 0]);
            layout.Children.Add(PresetPreview(style).Pad(0, 0, 11, 0));
            layout.Children.Add(info.At(1));
            var apply = Btn(layout, () =>
            {
                if (cancelPending != null) { CancelEdit(); return; }
                close();
                Commit(style.Apply(P), inspect: true);
            }).Tip(tip);
            apply.Height = row.Height;
            apply.Padding = new(7, 4, 7, 4);
            apply.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetName(apply, title);
            var index = choices.Count;
            choices.Add(apply);
            var normal = GridOf([0, -1]);
            apply.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Delete && key != null && !e.IsRepeat)
                {
                    e.Handled = true;
                    Edit(PresetEdit.Delete);
                }
                else if (e.Key is Key.Up or Key.Down or Key.Home or Key.End)
                {
                    e.Handled = true;
                    var next = e.Key switch { Key.Home => 0, Key.End => choices.Count - 1,
                        Key.Up => index - 1, _ => index + 1 };
                    choices[(next + choices.Count) % choices.Count].Focus();
                }
            };
            FrameworkElement actions = key == null
                ? Box(Txt(L("内置", "Built-in"), 11, "Bright", true).Pad(9, 4, 9, 4), "Tint", 7, false).Pad(0, 0, 8, 0)
                : Row(Tool("\uE74E", L("更新为当前设置", "Update from project"), () => Edit(PresetEdit.Update)),
                    Tool("\uE70F", L("重命名", "Rename"), () => Edit(PresetEdit.Rename)),
                    Tool("\uE74D", L("删除", "Delete"), () => Edit(PresetEdit.Delete)));
            actions.VerticalAlignment = VerticalAlignment.Center;
            normal.Children.Add(apply);
            normal.Children.Add(actions.At(1));
            row.Children.Add(normal);
            rows.Children.Add(row);

            void Edit(PresetEdit mode)
            {
                if (key == null) return;
                CancelEdit();
                bool rename = mode == PresetEdit.Rename, delete = mode == PresetEdit.Delete;
                var edit = rename ? NameField(title) : null;
                void Accept()
                {
                    var value = mode switch
                    {
                        PresetEdit.Delete => null,
                        PresetEdit.Rename => style with { Name = edit!.Text.Trim() },
                        _ => snapshot with { Name = title }
                    };
                    if (!Write(key, value, promote: mode == PresetEdit.Update)) return;
                    Populate();
                    if (mode == PresetEdit.Update) list.ScrollToTop();
                }
                string label = rename ? L("确定", "OK") : delete ? L("确认删除", "Delete") : L("确认更新", "Update");
                var ok = Btn(label, Accept, delete ? "Red" : "Text", delete ? "Bright" : "Base");
                var cancel = Btn(L("取消", "Cancel"), CancelEdit, "Field");
                FrameworkElement focus = edit is null ? ok : edit;
                var prompt = Pair(edit is null ? Txt(title, 13, "Text", true).Tip(title) : edit,
                    Row(cancel.Pad(6, 0, 6, 0), ok)).Pad(7, 0, 5, 0);
                row.Children.Add(prompt);
                focus.Loaded += (_, _) => { focus.BringIntoView(); focus.Focus(); edit?.SelectAll(); };
                if (edit != null)
                    edit.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Accept(); } };
                if (normal.IsKeyboardFocusWithin) focus.Focus();
                normal.Visibility = Visibility.Collapsed;
                name.IsEnabled = add.IsEnabled = false;
                cancelPending = () =>
                {
                    normal.Visibility = Visibility.Visible;
                    apply.Focus();
                    row.Children.Remove(prompt);
                };
            }
        }

        name.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Create(); }
            if (e.Key == Key.Down) { e.Handled = true; choices[0].Focus(); }
        };
        Populate();
        return content;
    }
}
