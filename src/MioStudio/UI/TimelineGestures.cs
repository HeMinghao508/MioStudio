using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using MioStudio.Core;

namespace MioStudio.UI;

internal sealed partial class Timeline
{
    enum Mode { None, Scrub, Pan, Range, Marquee, Clip, Horizontal, Vertical, ResizeRow }
    readonly DispatcherTimer autoPan = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(24) };
    int resizeRow, downHeight;
    Mode mode;
    Grip grip;
    SpanAt grabbed;
    SpanAt[] moving = [];
    double[] targets = [], edges = [];
    Item[] before = [];
    Point down, pointer;
    bool dragging, hovered, additive, rangeSelect, grabbedThumb;
    double downTime, downOffset, downScroll, downHead, delta;
    int slot;
    double? guide, markIn, markOut;
    public bool Snap { get; set; } = true;
    bool Reordering => mode == Mode.Clip && grip == Grip.Body && grabbed.Id.Lane == Lane.Video;
    bool SlidingHead => Reordering && project.Clips.Length == 1;
    bool HasRange => markIn != null && markOut != null && markOut - markIn > 1e-7;

    void AutoPan(object? sender, EventArgs e)
    {
        var distance = pointer.X < Gutter ? pointer.X - Gutter : pointer.X > Right ? pointer.X - Right : 0;
        if (distance == 0) { autoPan.Stop(); return; }
        var next = Limit(offset + Math.Clamp(distance, -42, 42) / Scale);
        if (next == offset) { autoPan.Stop(); return; }
        offset = next;
        UpdateGesture();
        Refresh();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (mode != Mode.None) return;
        var modifiers = Keyboard.Modifiers;
        var steps = e.Delta / 120d;
        if (modifiers.HasFlag(ModifierKeys.Control))
            Magnify(Math.Pow(1.33, steps), T(e.GetPosition(this).X));
        else if (Overflow > .1 && !modifiers.HasFlag(ModifierKeys.Shift))
        {
            ScrollRows(-Math.Sign(steps) * Math.Max(1, (int)Math.Round(Math.Abs(steps))));
            e.Handled = true;
            return;
        }
        else offset = Limit(offset - steps * Visible * .105);
        Refresh();
        e.Handled = true;
    }

    // A narrow edit still needs at least half its width for moving the body.
    // The renderer uses these same endpoints to paint the two trim tabs.
    static double TrimTab(Rect rect) => Math.Min(8, rect.Width / 4);

    static Grip Handle(Rect rect, Point at)
    {
        double grip = TrimTab(rect);
        return at.X - rect.X < grip ? Grip.Left : rect.Right - at.X < grip ? Grip.Right : Grip.Body;
    }

    bool OnHead(Point at, Rect bounds) => Math.Abs(X(playTime) - at.X) <= 3 &&
        (bounds.Width <= 0 || Handle(bounds, at) == Grip.Body);

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus();
        PointerDown(e.GetPosition(this), e.ChangedButton, Keyboard.Modifiers, e.ClickCount);
        if (mode != Mode.None && !CaptureMouse()) CancelGesture();
        e.Handled = true;
    }

    // Keep gesture calculations independent of the global cursor and capture.
    internal void PointerDown(Point position, MouseButton button, ModifierKeys modifiers, int clicks = 1)
    {
        if (mode != Mode.None || ActualWidth <= Gutter || ActualHeight <= Ruler) return;
        pointer = down = position;
        downScroll = scroll;
        dragging = false;
        if (button == MouseButton.Left && ChannelCount > 0 && AudioButton.Contains(down))
        {
            AudioExpanded = !AudioExpanded;
            ToolTip = null;
            return;
        }
        if (button == MouseButton.Left && (resizeRow = DividerAt(down)) >= 0)
        {
            Cursor = Cursors.SizeNS;
            ToolTip = null;
            downHeight = (int)EditableHeight(resizeRow);
            if (clicks == 2)
            {
                SetHeight(resizeRow, DefaultHeight(resizeRow));
                SaveHeight(resizeRow);
            }
            else mode = Mode.ResizeRow;
            return;
        }
        Started?.Invoke();
        downTime = T(down.X);
        downHead = playTime;
        downOffset = offset;
        before = [.. selected];
        additive = modifiers.HasFlag(ModifierKeys.Control);
        rangeSelect = modifiers.HasFlag(ModifierKeys.Shift);
        var (span, bounds) = Hit(down);
        bool clip = bounds.Width > 0;

        if (button == MouseButton.Right)
        {
            if (clip && !selected.Contains(span.Id)) SetSelection([span.Id]);
            if (down.X >= Gutter) Seek?.Invoke(project.FrameTime(downTime));
            ShowMenu(clip);
            return;
        }
        if (button == MouseButton.Middle) mode = Mode.Pan;
        else if (button != MouseButton.Left) return;
        else if (zoom > 1 && down.Y >= Bottom)
        {
            mode = Mode.Horizontal;
            var thumb = HorizontalThumb;
            grabbedThumb = down.X >= thumb.Left && down.X <= thumb.Right;
        }
        else if (Overflow > 0 && down.X > Right && down.Y > PrimaryEnd)
        {
            mode = Mode.Vertical;
            var thumb = VerticalThumb;
            grabbedThumb = down.Y >= thumb.Top && down.Y <= thumb.Bottom;
        }
        else if (down.X < Gutter)
        {
            var row = RowAt(down.Y);
            if (row == -1) Fit();
            else if (row < rows.Length) SetSelection(rows[row].Items.Select(s => s.Id));
            return;
        }
        else if (down.Y <= Ruler)
        {
            if (clicks == 2) { Fit(); return; }
            if (!rangeSelect && HasRange && Math.Abs(X(markIn!.Value) - down.X) < 5)
            {
                mode = Mode.Range;
                downTime = markOut!.Value;
            }
            else if (!rangeSelect && HasRange && Math.Abs(X(markOut!.Value) - down.X) < 5)
            {
                mode = Mode.Range;
                downTime = markIn!.Value;
            }
            else mode = rangeSelect ? Mode.Range : Mode.Scrub;
        }
        else if (!additive && !rangeSelect && OnHead(down, bounds)) mode = Mode.Scrub;
        else if (clip)
        {
            var id = span.Id;
            if (additive && selected.Remove(id)) { NotifySelection(); return; }
            if (rangeSelect && before.Length > 0 && before[^1].Lane == id.Lane)
            {
                var origin = rows.SelectMany(r => r.Items).FirstOrDefault(s => s.Id == before[^1]);
                double a = Math.Min(origin.Start, span.Start), b = Math.Max(origin.Start, span.Start);
                selected.UnionWith(rows.Where(r => r.Lane == id.Lane).SelectMany(r => r.Items)
                    .Where(s => s.Start >= a && s.Start <= b).Select(s => s.Id));
            }
            else if ((!additive && !selected.Contains(id)) || selected.Any(s => (s.Lane == Lane.Video) != (id.Lane == Lane.Video)))
                selected.Clear();
            selected.Add(id);
            if (HasRange) markIn = markOut = null;
            grabbed = span;
            grip = Handle(bounds, down);
            mode = Mode.Clip;
            if (!selected.SetEquals(before)) Refresh();
        }
        else
        {
            mode = Mode.Marquee;
            if (!additive) selected.Clear();
            if (HasRange) markIn = markOut = null;
            if (!selected.SetEquals(before)) Refresh();
        }

        UpdateGesture();
    }

    protected override void OnMouseMove(MouseEventArgs e) => PointerMove(e.GetPosition(this));

    internal void PointerMove(Point position)
    {
        pointer = position;
        hovered = true;
        if (mode != Mode.None)
        {
            if ((pointer - down).Length > 3) dragging = true;
            UpdateGesture();
            return;
        }
        var hit = Hit(pointer);
        bool resize = DividerAt(pointer) >= 0;
        bool audioButton = ChannelCount > 0 && AudioButton.Contains(pointer);
        ToolTip = audioButton ? (AudioExpanded ? Kit.L("收起录音波形", "Collapse recorded audio") : Kit.L("展开录音波形", "Expand recorded audio"))
            : resize ? Kit.L("拖动调整轨道高度，双击恢复默认", "Drag to resize track · Double-click to reset") : null;
        Cursor = resize ? Cursors.SizeNS :
            hit.Bounds.Width <= 0 && ZoomSlot(pointer) != null ? Cursors.Hand :
            audioButton ? Cursors.Hand :
            OnHead(pointer, hit.Bounds) ? Cursors.SizeWE :
            hit.Bounds.Width > 0 ? (Handle(hit.Bounds, pointer) == Grip.Body ? Cursors.Hand : Cursors.SizeWE)
            : pointer.Y < Ruler || pointer.X < Gutter ? Cursors.Hand : Cursors.Arrow;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        hovered = false;
        ToolTip = null;
        InvalidateVisual();
    }

    void UpdateGesture()
    {
        switch (mode)
        {
            case Mode.ResizeRow:
                if (dragging) SetHeight(resizeRow, ClampHeight(resizeRow, downHeight + pointer.Y - down.Y));
                return;
            case Mode.Pan:
                offset = Limit(downOffset - (pointer.X - down.X) / Scale);
                scroll = downScroll - (pointer.Y - down.Y);
                Refresh();
                return;
            case Mode.Horizontal:
                var bar = HorizontalThumb;
                var center = grabbedThumb ? downOffset + (pointer.X - down.X) / Math.Max(.000001, WidthOfView - bar.Width) * (duration - Visible)
                    : (pointer.X - Gutter) / WidthOfView * duration - Visible / 2;
                offset = Limit(center);
                Refresh();
                return;
            case Mode.Vertical:
                var height = VerticalThumb.Height;
                scroll = grabbedThumb
                    ? downScroll + (pointer.Y - down.Y) * Overflow / Math.Max(1, Bottom - PrimaryEnd - height)
                    : (pointer.Y - PrimaryEnd - height / 2) * Overflow / Math.Max(1, Bottom - PrimaryEnd - height);
                Refresh();
                return;
            case Mode.Range:
                markIn = project.FrameTime(Math.Min(downTime, T(pointer.X)));
                markOut = project.FrameTime(Math.Max(downTime, T(pointer.X)));
                goto case Mode.Scrub;
            case Mode.Scrub:
                ScrubTo(T(pointer.X));
                break;
            case Mode.Clip when dragging:
                if (SlidingHead) goto case Mode.Scrub;
                var raw = (pointer.X - down.X) / Scale + offset - downOffset;
                if (Reordering)
                {
                    var at = T(pointer.X);
                    slot = project.Locate(at).Index;
                    if (at >= project.StartOf(slot) + project.Clips[slot].Duration / 2) slot++;
                    guide = project.StartOf(slot);
                    delta = raw;
                }
                else
                {
                    if (moving.Length == 0) PrepareDrag();
                    var snapped = SnapDelta(raw);
                    delta = Editing.Constrain(project, moving, grip, snapped);
                    if (Math.Abs(snapped - delta) > 1e-7) guide = null;
                    if (grip != Grip.Body)
                    {
                        double at = (grip == Grip.Left ? grabbed.Start : grabbed.End) + delta;
                        if (grabbed.Id.Lane == Lane.Video)
                            at = Math.Clamp(at, grabbed.Start, Math.Max(grabbed.Start, grabbed.End - 1 / Fps));
                        ScrubTo(at);
                    }
                }
                break;
        }
        if (zoom > 1 && (pointer.X < Gutter || pointer.X > Right)) autoPan.Start();
        InvalidateVisual();
    }

    void ScrubTo(double time)
    {
        var at = project.FrameTime(time);
        if (Math.Abs(playTime - at) > 1e-7) Seek?.Invoke(at);
    }

    void PrepareDrag()
    {
        // Most presses are selection or seeking. Build a snap index only when
        // crossing the drag threshold, and reuse it for every pointer sample.
        List<SpanAt> group = [];
        HashSet<double> anchors = [downHead, 0, duration], points = [];
        foreach (var item in project.Spans())
        {
            if (selected.Contains(item.Id))
            {
                group.Add(item);
                if (grip != Grip.Right) points.Add(item.Start);
                if (grip != Grip.Left) points.Add(item.End);
            }
            else
            {
                anchors.Add(item.Start);
                anchors.Add(item.End);
            }
        }
        moving = [.. group];
        targets = anchors.Order().ToArray();
        edges = [.. points];
    }

    double SnapDelta(double raw)
    {
        double adjustment = 7 / Scale;
        guide = null;
        if (Snap && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            foreach (double edge in edges)
            {
                double candidate = edge + raw;
                int ix = Array.BinarySearch(targets, candidate);
                if (ix < 0) ix = ~ix;
                for (int i = Math.Max(ix - 1, 0); i <= ix && i < targets.Length; i++)
                {
                    var d = targets[i] - candidate;
                    if (Math.Abs(d) > Math.Abs(adjustment)) continue;
                    adjustment = d;
                    guide = targets[i];
                }
            }
        }
        if (guide != null) return raw + adjustment;
        var basis = grip == Grip.Right ? grabbed.End : grabbed.Start;
        return Math.Round((basis + raw) * Fps, MidpointRounding.AwayFromZero) / Fps - basis;
    }

    Rect Marquee => new(new Point(X(downTime), down.Y), pointer);

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        PointerUp(e.GetPosition(this), e.ChangedButton);
        e.Handled = true;
    }

    internal void PointerUp(Point position, MouseButton button)
    {
        if (mode == Mode.None || button != (mode == Mode.Pan ? MouseButton.Middle : MouseButton.Left)) return;
        pointer = position;
        if ((pointer - down).Length > 3) dragging = true;
        UpdateGesture();
        bool reorder = Reordering;
        bool scrubClip = SlidingHead;
        var action = mode;
        var amount = delta;
        FinishGesture();
        if (action == Mode.ResizeRow)
        {
            if (EditableHeight(resizeRow) != downHeight) SaveHeight(resizeRow);
            Cursor = DividerAt(pointer) >= 0 ? Cursors.SizeNS : Cursors.Arrow;
            return;
        }
        // A click through the playhead selects the clip underneath. A drag
        // still scrubs without changing selection or opening the inspector.
        if (action == Mode.Scrub && !dragging && Hit(down) is { Bounds.Width: > 0 } hit)
            SetSelection([hit.Span.Id]);
        else if (action is Mode.Marquee or Mode.Scrub && !dragging && !additive && !rangeSelect &&
                 ZoomRequested != null && Hit(down).Bounds.Width == 0 && ZoomSlot(down) is { } slotTime)
            ZoomRequested(slotTime.Start, slotTime.End);
        else if (action == Mode.Marquee && dragging)
        {
            var box = Marquee;
            bool video = down.Y >= Ruler && down.Y < PrimaryEnd;
            if (additive && selected.Any(s => (s.Lane == Lane.Video) != video)) selected.Clear();
            var low = Math.Min(downTime, T(pointer.X));
            var high = Math.Max(downTime, T(pointer.X));
            for (int i = 0; i < rows.Length; i++)
            {
                if ((i == 0) != video) continue;
                double top = Math.Max(RowY(i), i == 0 ? Ruler : PrimaryEnd);
                double bottom = Math.Min(RowY(i) + RowHeight(i), Bottom);
                if (bottom <= top || bottom < box.Top || top > box.Bottom) continue;
                var items = rows[i].Items;
                for (int n = Math.Max(0, FirstAfter(items, low) - 1); n < items.Length && items[n].Start < high; n++)
                    if (items[n].End > low) selected.Add(items[n].Id);
            }
            if (!selected.SetEquals(before)) NotifySelection();
        }
        else if (action == Mode.Clip && dragging)
        {
            if (scrubClip)
            {
                if (!selected.SetEquals(before)) NotifySelection();
            }
            else if (reorder)
            {
                var next = Editing.Reorder(project, selected, slot, out var moved);
                if (!Apply(next, moved, moved.Length == 0 ? null : next.StartOf(moved[0].Index))
                    && !selected.SetEquals(before)) NotifySelection();
            }
            else
            {
                var next = Editing.Drag(project, selected, grip, amount);
                var span = next.Spans().First(s => s.Id == grabbed.Id);
                double at = grip switch
                {
                    Grip.Left => span.Start,
                    Grip.Right => Math.Max(span.Start, span.End - 1 / Fps),
                    _ => next.FrameTime(downTime + amount)
                };
                if (!Apply(next, [.. selected], at) && !selected.SetEquals(before)) NotifySelection();
            }
        }
        else if (action is Mode.Clip or Mode.Marquee && !dragging)
        {
            if (action == Mode.Clip && !additive && !rangeSelect && selected.Count > 1)
            {
                selected.Clear();
                selected.Add(grabbed.Id);
            }
            if (!additive) Seek?.Invoke(project.FrameTime(T(pointer.X)));
            if (action == Mode.Clip || !selected.SetEquals(before)) NotifySelection();
        }
    }

    void FinishGesture()
    {
        autoPan.Stop();
        mode = Mode.None;
        guide = null;
        moving = [];
        targets = edges = [];
        delta = 0;
        if (IsMouseCaptured) ReleaseMouseCapture();
        RefreshSelection();
    }

    void CancelGesture()
    {
        if (mode == Mode.None) return;
        if (mode == Mode.ResizeRow)
        {
            SetHeight(resizeRow, downHeight);
            FinishGesture();
            return;
        }
        selected.Clear();
        selected.UnionWith(before);
        FinishGesture();
        if (IsLoaded && playTime != downHead) Seek?.Invoke(downHead);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        CancelGesture();
    }
}
