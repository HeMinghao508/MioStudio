using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    void ShortcutHelp()
    {
        Pause();
        ShortcutDialog().ShowDialog();
    }

    Window ShortcutDialog()
    {
        var draft = new Dictionary<string, string>(Prefs.EditorShortcuts);
        var content = Stack();
        var dialog = Dialog(L("编辑快捷键", "Editor shortcuts"), content, 470, closeOnEscape: false);
        var message = Note("");
        content.Children.Add(message.Pad(0, 0, 0, 6));
        var rows = Stack();
        var scroll = Scroll(rows);
        scroll.Height = Math.Clamp(SystemParameters.WorkArea.Height - 248, 200, 500);
        content.Children.Add(scroll);
        var buttons = new Dictionary<EditKey, Button>();
        EditKey? listening = null;

        void Refresh(string? error = null)
        {
            message.Foreground = B(error == null ? "Muted" : "Red");
            message.Text = error ?? (listening != null
                ? L("请按下新快捷键，按 Esc 取消录入。", "Press a new shortcut or Esc to cancel.")
                : L("点击按键修改，点击 × 清除。", "Click a shortcut to change it or × to clear it."));
            foreach (var (id, button) in buttons)
            {
                string chord = EditorKeys.Get(id, draft);
                bool active = listening == id;
                button.Content = active ? L("等待按键…", "Press keys…") : chord == "" ? "—" : chord;
                button.Foreground = B(active ? "Bright" : chord == "" ? "Muted" : "Text");
                button.Background = B(active ? "Tint" : "Field");
            }
        }

        foreach (var (id, binding) in EditorKeys.All)
        {
            string? heading = id switch
            {
                EditKey.Play => L("播放与定位", "Playback"),
                EditKey.Undo => L("时间轴", "Timeline"),
                EditKey.Zoom => L("添加图层", "Add layers"),
                EditKey.Open => L("文件", "Files"),
                _ => null
            };
            if (heading != null) rows.Children.Add(Txt(heading, 13, "Text", true).Pad(0, 12, 0, 6));
            var button = Btn("", () => { listening = listening == id ? null : id; Refresh(); });
            AutomationProperties.SetName(button, binding.Name);
            button.Width = 162;
            buttons[id] = button;
            var clear = Btn(Glyph("\uE8BB", 10, "Dim"), () =>
            {
                listening = null;
                draft[id.ToString()] = "";
                Refresh();
            }).Tip(L("清除", "Clear") + " · " + binding.Name);
            clear.Width = 26;
            clear.Padding = new(0);
            AutomationProperties.SetName(clear, (string)clear.ToolTip);
            rows.Children.Add(Pair(Txt(binding.Name), Row(button, clear.Pad(4, 0, 0, 0))).Pad(0, 2, 6, 2));
        }
        rows.Children.Add(Note(L("Ctrl + 滚轮缩放时间轴，Shift + 滚轮平移。录制控制快捷键保持不变。",
            "Ctrl + wheel zooms and Shift + wheel pans. Recording shortcuts are separate.")).Pad(0, 12, 8, 8));
        dialog.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape)
            {
                e.Handled = true;
                if (listening == null) dialog.Close();
                else { listening = null; Refresh(); }
                return;
            }
            if (listening is not { } id) return;
            e.Handled = true;
            if (e.IsRepeat) return;
            string chord = EditorKeys.Gesture(key, Keyboard.Modifiers);
            if (chord.Length == 0) return;
            if (EditorKeys.Resolve(chord, draft) is { } other && other != id)
            {
                string conflict = EditorKeys.All[other].Name;
                Refresh(L($"{chord} 已用于「{conflict}」，请先清除或改用其他按键。",
                    $"{chord} is assigned to {conflict}. Clear it or choose another key."));
                return;
            }
            if (chord == EditorKeys.All[id].Default) draft.Remove(id.ToString());
            else draft[id.ToString()] = chord;
            listening = null;
            Refresh();
        };
        var reset = Btn(L("全部恢复默认", "Reset all"), () => { draft.Clear(); listening = null; Refresh(); }, "Field");
        var apply = Btn(L("保存", "Save"), () =>
        {
            Prefs.EditorShortcuts = draft;
            SavePrefs();
            UpdateKeyHints();
            dialog.Close();
        }, "Text", "Base");
        content.Children.Add(Separator());
        content.Children.Add(Pair(Row(reset), Row(Btn(L("取消", "Cancel"), dialog.Close, "Field").Pad(0, 0, 8, 0), apply)));
        Refresh();
        return dialog;
    }

    TextBlock? timelineTips;
    void UpdateKeyHints()
    {
        if (timelineTips == null) return;
        string PairHint(EditKey a, EditKey b, string name)
        {
            var left = EditorKeys.Get(a);
            var right = EditorKeys.Get(b);
            return left.Length > 0 && right.Length > 0 ? $"{left} / {right}  {name}" : "";
        }
        timelineTips.Text = string.Join("     ", new[] {
            PairHint(EditKey.TrimLeft, EditKey.TrimRight, L("裁剪", "Trim")),
            PairHint(EditKey.MarkIn, EditKey.MarkOut, L("选区", "Range"))
        }.Where(s => s.Length > 0));
    }

    static Button KeyTool(string icon, string label, EditKey id, Action run, double width = 31)
    {
        var button = Tool(icon, label, run, width: width);
        button.ToolTipOpening += (_, _) => button.ToolTip = EditorKeys.Hint(id, label);
        return button;
    }
}
