using MioStudio.Core;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

internal sealed partial class Timeline
{
    (Project Project, Item[] Items)? clipboard;

    void NotifySelection()
    {
        RefreshSelection();
        SelectionChanged?.Invoke();
    }

    void SetSelection(IEnumerable<Item> items)
    {
        selected.Clear();
        selected.UnionWith(items);
        NotifySelection();
    }

    bool Apply(Project next, Item[] items, double? position = null)
    {
        if (next == project) return false;
        selected.Clear();
        selected.UnionWith(items);
        markIn = markOut = null;
        Edited?.Invoke(next);
        if (project != next) SetProject(next);
        if (items.Length > 0) Reveal(items[^1]);
        if (position is double t) Seek?.Invoke(Math.Clamp(t, 0, duration));
        NotifySelection();
        return true;
    }

    public void SelectAll()
    {
        var lane = selected.Count == 0 ? Lane.Video : selected.Last().Lane;
        SetSelection(rows.Where(r => r.Lane == lane).SelectMany(r => r.Items).Select(s => s.Id));
    }

    public void SplitAtHead()
    {
        var next = Editing.SplitAt(project, selected, project.FrameTime(playTime), out var right);
        Apply(next, right);
    }

    public void CopySelection()
    {
        if (selected.Count != 0) clipboard = (project, [.. selected]);
    }

    public void PasteAtHead()
    {
        if (clipboard is not { } data) return;
        var next = Editing.Paste(project, data.Project, data.Items, project.FrameTime(playTime), out var added);
        ApplyPaste(next, added);
    }

    public void DuplicateSelection()
    {
        if (selected.Count == 0) return;
        if (selected.Count == 1)
        {
            var id = selected.First();
            ApplyPaste(Editing.Duplicate(project, id), [new(id.Lane, id.Index + 1)]);
            return;
        }
        var spans = project.Spans().Where(s => selected.Contains(s.Id)).ToArray();
        double at = spans.Max(s => s.End);
        if (at >= duration && spans[0].Id.Lane != Lane.Video)
            at = Math.Max(0, 2 * spans.Min(s => s.Start) - at);
        var next = Editing.Paste(project, project, selected, at, out var added);
        ApplyPaste(next, added);
    }

    void ApplyPaste(Project next, Item[] added)
    {
        if (added.Length == 0) return;
        var set = added.ToHashSet();
        Apply(next, added, next.Spans().Where(s => set.Contains(s.Id)).Min(s => s.Start));
    }

    public void RemoveSelection()
    {
        if (HasRange)
        {
            double start = markIn!.Value;
            Apply(Editing.RemoveRange(project, start, markOut!.Value), [], start);
            return;
        }
        if (selected.Count == 0) return;
        Apply(Editing.Delete(project, selected), []);
    }

    public void MarkIn()
    {
        markIn = project.FrameTime(playTime);
        if (markOut <= markIn) markOut = null;
        InvalidateVisual();
    }

    public void MarkOut()
    {
        markOut = project.FrameTime(playTime);
        if (markIn >= markOut) markIn = null;
        InvalidateVisual();
    }

    public void ClearRange()
    {
        // A height adjustment is independent of the editing range.
        if (mode == Mode.ResizeRow) { CancelGesture(); return; }
        bool wasDragging = mode != Mode.None;
        CancelGesture();
        if (!wasDragging && markIn == null && markOut == null) SetSelection([]);
        markIn = markOut = null;
        InvalidateVisual();
    }

    public void TrimToHead(bool left)
    {
        var t = project.FrameTime(playTime);
        var target = selected.Count > 0 ? selected.Last() : new Item(Lane.Video, project.Locate(t).Index);
        if (target.Lane == Lane.Video) target = new(Lane.Video, project.Locate(t).Index);
        var span = project.Spans().FirstOrDefault(s => s.Id == target);
        if (t <= span.Start || t >= span.End) return;
        var next = Editing.Drag(project, [target], left ? Grip.Left : Grip.Right, t - (left ? span.Start : span.End));
        Apply(next, [target], left && target.Lane == Lane.Video ? span.Start : t);
    }

    public void JumpBoundary(int direction)
    {
        var lane = selected.Count == 0 ? Lane.Video : selected.Last().Lane;
        double destination = direction < 0 ? 0 : duration;
        foreach (var row in rows.Where(r => r.Lane == lane))
            foreach (var span in row.Items)
            {
                Consider(span.Start);
                Consider(span.End);
            }
        void Consider(double time)
        {
            if (direction < 0 && time < playTime - 1e-6) destination = Math.Max(destination, time);
            if (direction > 0 && time > playTime + 1e-6) destination = Math.Min(destination, time);
        }
        if (X(destination) < Gutter || X(destination) > Right)
        {
            offset = Limit(destination - Visible * .4);
            Refresh();
        }
        Seek?.Invoke(destination);
    }

    void ShowMenu(bool onClip)
    {
        var entries = new List<PressMenu.Item>();
        void Command(string name, EditKey key, Action action, bool divider = false) =>
            entries.Add(new(EditorKeys.Hint(key, name, "\t"), action, divider));
        if (onClip)
        {
            Command(L("在此分割", "Split here"), EditKey.Split, SplitAtHead);
            Command(L("开头裁到此处", "Trim start"), EditKey.TrimLeft, () => TrimToHead(true));
            Command(L("结尾裁到此处", "Trim end"), EditKey.TrimRight, () => TrimToHead(false));
            Command(L("复制", "Copy"), EditKey.Copy, CopySelection, true);
            Command(L("创建副本", "Duplicate"), EditKey.Duplicate, DuplicateSelection);
        }
        if (clipboard != null) Command(L("在此粘贴", "Paste here"), EditKey.Paste, PasteAtHead);
        if (onClip || HasRange)
            Command(HasRange ? L("删除选区并衔接", "Ripple delete") : L("删除片段", "Delete clip"), EditKey.Delete, RemoveSelection);
        Command(L("设置入点", "Mark in"), EditKey.MarkIn, MarkIn, entries.Count > 0);
        Command(L("设置出点", "Mark out"), EditKey.MarkOut, MarkOut);
        if (markIn != null || markOut != null) Command(L("清除入点和出点", "Clear marks"), EditKey.Clear, ClearRange);
        Command(L("适应时间轴", "Fit timeline"), EditKey.Fit, Fit);
        PressMenu.Context(this, down, [.. entries]);
    }
}
