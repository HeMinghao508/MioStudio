using System.Windows;
using MioStudio.Core;

namespace MioStudio.UI;

internal sealed partial class Timeline
{
    const double Ruler = 30;
    TrackRow[] rows;
    // Boundaries below the pinned video, measured from its bottom edge.
    double[] rowEdges = [];
    int[] rowNumbers = [];
    int videoHeight;
    double offset, scroll, duration, zoom = 1;

    // Expanding the recording changes only its presentation. All channels use
    // the same clip bounds, hit target, trim handles and edit commands.
    const int ChannelHeight = 26;
    int ChannelCount => (project.HasAudio ? 1 : 0) + (project.Microphone != null ? 1 : 0);
    int SoundHeight => AudioExpanded ? ChannelHeight * ChannelCount : 0;
    int PrimaryHeight => videoHeight + SoundHeight;
    Rect AudioButton => new(Gutter > 40 ? Gutter - 29 : 4, Ruler + videoHeight / 2d - 12, 22, 24);
    public bool AudioExpanded
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            Refresh();
            VideoHeightChanged?.Invoke();
        }
    }
    public bool ShowFrames
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            videoHeight = PreferredHeight(0);
            VideoHeightChanged?.Invoke();
            Refresh();
        }
    } = true;

    public double Zoom => zoom;
    public double MaxZoom => Math.Max(2, Math.Ceiling(duration * Fps * 36 / WidthOfView));
    double Fps => project.Fps is >= 1 and <= 240 ? project.Fps : 30;
    double Gutter => ActualWidth < 720 ? 38 : 89;
    double Right => ActualWidth - 13;
    double WidthOfView => Math.Max(1, Right - Gutter);
    double Bottom => ActualHeight - (zoom > 1 ? 12 : 2);
    // Reserve one small scrollable row and the horizontal scrollbar when
    // setting the workspace splitter's lower limit. Never scale a row to fit.
    internal double MinimumViewHeight => Ruler + PrimaryHeight + 30 + 12;
    double PrimaryEnd => Math.Min(Ruler + PrimaryHeight, Bottom);
    double Overflow => Math.Max(0, rowEdges[^1] - Math.Max(0, Bottom - PrimaryEnd));
    double Scale => WidthOfView * zoom / duration;
    double Visible => duration / zoom;
    internal double X(double time) => Gutter + (time - offset) * Scale;
    double T(double x) => Math.Clamp(offset + (x - Gutter) / Scale, 0, duration);
    double Limit(double t) => Math.Clamp(t, 0, Math.Max(0, duration - Visible));
    // Packed lane numbers are stable when another type of layer appears.
    string HeightKey(int index) => index == 0 && !ShowFrames ? "VideoCompact" :
        $"{rows[index].Lane}:{rowNumbers[index]}";
    int DefaultHeight(int index) => rows[index].Lane switch
    {
        Lane.Video => ShowFrames ? 65 : 34,
        Lane.Zoom => 42,
        _ => 30
    };
    static int ClampHeight(int index, double height) => (int)Math.Clamp(Math.Round(height),
        index == 0 ? 34 : 24, index == 0 ? 116 : 144);
    int PreferredHeight(int index)
    {
        var sizes = Kit.Prefs.TrackHeights;
        return sizes.Count > 0 && sizes.TryGetValue(HeightKey(index), out int value)
            ? ClampHeight(index, value) : DefaultHeight(index);
    }

    void MeasureRows()
    {
        if (rowEdges.Length != rows.Length)
        {
            rowEdges = new double[rows.Length];
            rowNumbers = new int[rows.Length];
        }
        rowNumbers[0] = 1;
        videoHeight = PreferredHeight(0);
        for (int i = 1; i < rows.Length; i++)
        {
            rowNumbers[i] = rows[i].Lane == rows[i - 1].Lane ? rowNumbers[i - 1] + 1 : 1;
            rowEdges[i] = rowEdges[i - 1] + PreferredHeight(i);
        }
    }
    double RowHeight(int index) => index == 0 ? PrimaryHeight : rowEdges[index] - rowEdges[index - 1];
    double EditableHeight(int index) => index == 0 ? videoHeight : RowHeight(index);
    double RowY(int index) => index == 0 ? Ruler : PrimaryEnd + rowEdges[index - 1] - scroll;
    int RowAt(double y)
    {
        if (y < Ruler || y > Bottom) return -1;
        if (y < PrimaryEnd) return 0;
        int edge = Array.BinarySearch(rowEdges, y - PrimaryEnd + scroll);
        return edge >= 0 ? edge + 1 : ~edge;
    }
    int DividerAt(Point p)
    {
        const int reach = 5;
        if (p.X < 0 || p.X >= Gutter || p.Y < Ruler || p.Y > Bottom) return -1;
        if (Math.Abs(p.Y - PrimaryEnd) <= reach) return 0;
        int row = RowAt(p.Y - reach);
        if (row <= 0 || row >= rows.Length) return -1;
        double edge = PrimaryEnd + rowEdges[row] - scroll;
        return edge <= Bottom && Math.Abs(edge - p.Y) <= reach ? row : -1;
    }

    void SetHeight(int row, int value)
    {
        double change = value - EditableHeight(row);
        if (change == 0) return;
        if (row == 0) videoHeight = value;
        else for (int i = row; i < rowEdges.Length; i++) rowEdges[i] += change;
        scroll = downScroll;
        Refresh();
    }

    void SaveHeight(int row)
    {
        int height = (int)EditableHeight(row);
        var sizes = Kit.Prefs.TrackHeights;
        if (height == DefaultHeight(row)) sizes.Remove(HeightKey(row));
        else sizes[HeightKey(row)] = height;
        if (row == 0) VideoHeightChanged?.Invoke();
        Kit.SavePrefs();
    }

    Rect HorizontalThumb
    {
        get
        {
            var width = Math.Min(WidthOfView, Math.Max(25, WidthOfView / zoom));
            return new(Gutter + (WidthOfView - width) * offset / Math.Max(.000001, duration - Visible),
                Bottom + 3, width, 5);
        }
    }
    Rect VerticalThumb
    {
        get
        {
            var h = Math.Max(1, Bottom - PrimaryEnd);
            var height = Math.Max(Math.Min(h * .5, 18), h * h / (h + Overflow));
            return new(Right + 5, PrimaryEnd + scroll / Math.Max(.001, Overflow) * (h - height), 4, height);
        }
    }

    double VisibleCenter(double y, double height) =>
        (Math.Max(y, PrimaryEnd) + Math.Min(y + height, Bottom)) / 2;

    void ScrollRows(int steps)
    {
        // A tall row may be larger than the viewport. Keep its lower edge
        // reachable instead of stepping straight over it.
        int i = Array.BinarySearch(rowEdges, scroll);
        if (i < 0) i = ~i - (steps > 0 ? 1 : 0);
        double next = rowEdges[Math.Clamp(i + steps, 0, rowEdges.Length - 1)];
        double page = Math.Max(1, Bottom - PrimaryEnd - 8) * Math.Abs(steps);
        scroll = Math.Clamp(next, scroll - page, scroll + page);
        Refresh();
    }

    public void Fit() => ZoomTo(1);
    public void Magnify(double factor, double? anchor = null) => ChangeZoom(zoom * factor, anchor);
    public void ZoomTo(double value) => ChangeZoom(value, null);

    void ChangeZoom(double value, double? anchor)
    {
        var focus = anchor ?? (playTime >= offset && playTime <= offset + Visible ? playTime : offset + Visible / 2);
        double position = (focus - offset) * zoom;
        zoom = Math.Clamp(double.IsFinite(value) ? value : 1, 1, MaxZoom);
        offset = Limit(focus - position / zoom);
        Refresh();
        ViewChanged?.Invoke();
    }

    public void Reveal(Item id)
    {
        for (int row = 0; row < rows.Length; row++)
        {
            if (rows[row].Lane != id.Lane) continue;
            var span = Array.Find(rows[row].Items, s => s.Id == id);
            if (span.End <= span.Start) continue;
            if (row > 0)
            {
                double y = RowY(row);
                double height = RowHeight(row);
                if (height > Bottom - PrimaryEnd)
                {
                    if (y > PrimaryEnd || y + height < Bottom) scroll += y - PrimaryEnd;
                }
                else if (y < PrimaryEnd) scroll -= PrimaryEnd - y;
                else if (y + height > Bottom) scroll += y + height - Bottom;
            }
            if (X(span.Start) >= Right || X(span.End) <= Gutter)
                offset = Limit(span.Start - .12 * Visible);
            Refresh();
            break;
        }
    }

    // Packed rows never overlap, so both thumbnail and waveform rendering
    // can skip offscreen edits even when zoomed in near the end of a project.
    int FirstVisible(TrackRow row)
    {
        int lo = 0, hi = row.Items.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (row.Items[mid].End < offset) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    // Painted clips may belong to an earlier frame. Always query the current
    // packed row, with exactly the same insets and minimum width as DrawRow.
    Rect ClipBounds(SpanAt span, double y, double height)
    {
        double left = X(span.Start);
        return new(left + .5, y + 2, Math.Max(1.5, X(span.End) - left - 1.6), height - 4);
    }

    static int FirstAfter(SpanAt[] items, double time)
    {
        int lo = 0, hi = items.Length;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (items[mid].Start <= time) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    internal (SpanAt Span, Rect Bounds) Hit(Point at)
    {
        int row = RowAt(at.Y);
        if (row < 0 || row >= rows.Length || at.X < Gutter || at.X > Right) return default;
        var items = rows[row].Items;
        int next = FirstAfter(items, offset + (at.X - Gutter - .5) / Scale);
        // Resolve rounding at the exact left edge in screen coordinates.
        if (next < items.Length && X(items[next].Start) + .5 <= at.X) next++;
        if (next == 0) return default;
        var span = items[next - 1];
        if (span.End < offset) return default;
        var bounds = ClipBounds(span, RowY(row), RowHeight(row));
        return bounds.Contains(at) ? (span, bounds) : default;
    }

    internal (double Start, double End)? ZoomSlot(Point at)
    {
        int row = RowAt(at.Y);
        if (row < 1 || row >= rows.Length || rows[row].Lane != Lane.Zoom || at.X < Gutter || at.X > Right) return null;
        double start = project.FrameTime(T(at.X));
        double end = Math.Min(duration, start + 2.5);
        // Overlapping zooms occupy separate sorted rows. Only the neighbors
        // in each row can contain the pointer or bound the next free slot.
        for (int i = 1; i < rows.Length && rows[i].Lane == Lane.Zoom; i++)
        {
            var items = rows[i].Items;
            int next = FirstAfter(items, start);
            if (next > 0 && start < items[next - 1].End) return null;
            if (next < items.Length) end = Math.Min(end, items[next].Start);
        }
        return end - start >= 1 / Fps - .000001 ? (start, end) : null;
    }
}
