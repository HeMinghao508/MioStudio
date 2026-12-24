using System.Windows.Input;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

internal enum EditKey
{
    Play, Back, Forward, Previous, Next, First, Last,
    Undo, Redo, Split, Delete, Duplicate, Copy, Paste, SelectAll, TrimLeft, TrimRight, MarkIn, MarkOut, Clear,
    Fit, ZoomIn, ZoomOut, Zoom, Caption, Text, Arrow, Line, Rectangle, Ellipse, Dashed, Blur, Spotlight,
    Open, Save, SaveAs, Export, Loupe
}

// Preferences contain only overrides, keyed by stable command names. An empty
// override means that the user deliberately cleared a command's shortcut.
internal static class EditorKeys
{
    internal sealed record Binding(string Zh, string En, string Default = "")
    {
        internal string Name => L(Zh, En);
    }

    internal static readonly Dictionary<EditKey, Binding> All = new()
    {
        [EditKey.Play] = new("播放 / 暂停", "Play / pause", "Space"),
        [EditKey.Back] = new("上一帧", "Previous frame", "Left"),
        [EditKey.Forward] = new("下一帧", "Next frame", "Right"),
        [EditKey.Previous] = new("上一个剪辑点", "Previous cut", "Up"),
        [EditKey.Next] = new("下一个剪辑点", "Next cut", "Down"),
        [EditKey.First] = new("跳到开头", "Go to start", "Home"),
        [EditKey.Last] = new("跳到结尾", "Go to end", "End"),
        [EditKey.Undo] = new("撤销", "Undo", "Ctrl+Z"),
        [EditKey.Redo] = new("重做", "Redo", "Ctrl+Y"),
        [EditKey.Split] = new("分割", "Split", "Ctrl+B"),
        [EditKey.Delete] = new("删除 / 波纹删除", "Delete / ripple delete", "Delete"),
        [EditKey.Duplicate] = new("创建副本", "Duplicate", "Ctrl+D"),
        [EditKey.Copy] = new("复制", "Copy", "Ctrl+C"),
        [EditKey.Paste] = new("粘贴", "Paste", "Ctrl+V"),
        [EditKey.SelectAll] = new("全选同轨", "Select all in track", "Ctrl+A"),
        [EditKey.TrimLeft] = new("裁掉左侧", "Trim start", "Q"),
        [EditKey.TrimRight] = new("裁掉右侧", "Trim end", "W"),
        [EditKey.MarkIn] = new("设置入点", "Mark in", "I"),
        [EditKey.MarkOut] = new("设置出点", "Mark out", "O"),
        [EditKey.Clear] = new("清除选区", "Clear range", "Esc"),
        [EditKey.Fit] = new("适应时间轴", "Fit timeline", "F"),
        [EditKey.ZoomIn] = new("放大时间轴", "Zoom timeline in", "="),
        [EditKey.ZoomOut] = new("缩小时间轴", "Zoom timeline out", "-"),
        [EditKey.Zoom] = new("添加镜头", "Add zoom", "Z"),
        [EditKey.Caption] = new("添加字幕", "Add caption"),
        [EditKey.Text] = new("文字", "Text"),
        [EditKey.Arrow] = new("箭头", "Arrow", "A"),
        [EditKey.Line] = new("线条", "Line"),
        [EditKey.Rectangle] = new("矩形", "Rectangle"),
        [EditKey.Ellipse] = new("椭圆", "Ellipse"),
        [EditKey.Dashed] = new("虚线框", "Dashed box"),
        [EditKey.Blur] = new("区域模糊", "Blur region"),
        [EditKey.Spotlight] = new("聚光灯", "Spotlight"),
        [EditKey.Loupe] = new("玻璃放大", "Glass Loupe"),
        [EditKey.Open] = new("打开", "Open", "Ctrl+O"),
        [EditKey.Save] = new("保存", "Save", "Ctrl+S"),
        [EditKey.SaveAs] = new("另存为", "Save as", "Ctrl+Shift+S"),
        [EditKey.Export] = new("导出", "Export", "Ctrl+E")
    };

    internal static string Get(EditKey id, Dictionary<string, string>? map = null) =>
        (map ?? Prefs.EditorShortcuts).GetValueOrDefault(id.ToString()) ?? All[id].Default;

    internal static string Hint(EditKey id, string name, string spacer = "  ") =>
        Get(id) is { Length: > 0 } shortcut ? name + spacer + shortcut : name;

    internal static string Gesture(Key key, ModifierKeys mods)
    {
        if (mods.HasFlag(ModifierKeys.Windows) || key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or
            Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System or Key.ImeProcessed or
            Key.DeadCharProcessed or Key.Tab or Key.Apps or Key.CapsLock || (mods, key) is (ModifierKeys.Alt, Key.F4)
            or (ModifierKeys.Alt, Key.Space) or (ModifierKeys.Shift, Key.F10)) return "";
        var name = key switch
        {
            Key.OemPlus => "=", Key.OemMinus => "-", Key.OemComma => ",", Key.OemPeriod => ".",
            Key.OemOpenBrackets => "[", Key.OemCloseBrackets => "]", Key.OemQuestion => "/",
            Key.OemSemicolon => ";", Key.OemQuotes => "'", Key.OemTilde => "`", Key.OemPipe => "\\",
            Key.Return => "Enter", Key.Escape => "Esc", Key.Back => "Backspace",
            >= Key.D0 and <= Key.D9 => (key - Key.D0).ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => key.ToString()
        };
        return (mods.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") + (mods.HasFlag(ModifierKeys.Alt) ? "Alt+" : "") +
            (mods.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") + name;
    }

    internal static EditKey? Resolve(string gesture, Dictionary<string, string>? map = null)
    {
        if (gesture.Length == 0) return null;
        foreach (var id in All.Keys)
            if (Get(id, map) == gesture) return id;
        // Keep familiar aliases unless explicitly reassigned or cleared.
        return gesture switch
        {
            "Ctrl+Shift+Z" when Get(EditKey.Redo, map) == "Ctrl+Y" => EditKey.Redo,
            "Shift+=" when Get(EditKey.ZoomIn, map) == "=" => EditKey.ZoomIn,
            _ => null
        };
    }
}
