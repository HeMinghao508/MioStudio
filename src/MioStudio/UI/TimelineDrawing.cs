using System.Globalization;
using System.Windows;
using System.Windows.Media;
using MioStudio.Core;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

internal sealed partial class Timeline
{
    readonly List<(SpanAt Span, Rect Bounds)> paintedClips = [];
    DrawingGroup? cache, recordingLevels;
    readonly HashSet<Item> paintedSelection = [];

    static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
    static readonly Typeface Icons = new(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    sealed record LayerStyle(string Symbol, string Accent, Brush Body, Pen Rim,
        string Text = "#FFFFFF", string LightThemeIcon = "Muted")
    {
        public string IconColor => Dark ? Accent : LightThemeIcon;
    }

    // Same order as Lane. The two recording channels live inside the video clip.
    static readonly LayerStyle[] Layers = [
        Shaded("\uE8B2", "#253B59", "#60A5FA"),
        new("\uE8A3", "#AD98FF", Gradient(B("#603FF9").Color, B("#492DE4").Color),
            SoftRim("#A793FF", "#7453FF"), LightThemeIcon: "#4A27D5"),
        new("\uE7F0", "#9FCCFF", Gradient(B("#3774BC").Color, B("#2A62AE").Color),
            SoftRim("#C0DDFE", "#608BD4"), LightThemeIcon: "#184D94"),
        new("\uE70F", "#FF9ABD", Gradient(B("#C24470").Color, B("#AB3061").Color),
            SoftRim("#FFBBD7", "#CE527C"), LightThemeIcon: "#9A2251"),
        new("\uE8D6", "#58D9B0", Gradient(B("#27897B").Color, B("#1B665B").Color),
            SoftRim("#73DBC6", "#339988"), LightThemeIcon: "#136457")
    ];
    static readonly LayerStyle SystemSound = Shaded("\uE767", "#164B61", "#38BDF8");
    static readonly LayerStyle Microphone = Shaded("\uE720", "#403568", "#A78BFA");
    const double ClipRadius = 8.5;
    static readonly Pen RimShade = Stroke(B("#500C0F18"), 2.6);
    static readonly Pen RimLight = Stroke(B("#70FFFFFF"), 1.4);
    static readonly Pen DarkOutline = Stroke(B("#EF19172C"), 2.2);
    static readonly Pen LightOutline = Stroke(Brushes.White, 2.2);

    // Keep the base color at mid-height and tint only the surface, never
    // the waveform, text or icons on top of it.
    static LayerStyle Shaded(string symbol, string fill, string edge)
    {
        static Color Mix(Color a, Color b, double amount)
        {
            byte Blend(byte start, byte end) => (byte)Math.Round(start + (end - start) * amount);
            return Color.FromRgb(Blend(a.R, b.R), Blend(a.G, b.G), Blend(a.B, b.B));
        }

        var body = B(fill).Color;
        var surface = Gradient(Mix(body, B(edge).Color, .24), Mix(body, B("#0B1525").Color, .22), body);
        return new(symbol, edge, surface, SoftRim(edge, edge), LightThemeIcon: fill);
    }

    static Pen SoftRim(string top, string bottom)
    {
        var lower = B(bottom).Color;
        lower.A = 145;
        return Stroke(Gradient(B(top).Color, lower, opacity: .60), 1.1);
    }

    static Pen Stroke(Brush brush, double width)
    {
        var pen = new Pen(brush, width);
        pen.Freeze();
        return pen;
    }
    static readonly double[] Intervals = [1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 14400, 28800, 86400];
    static readonly Geometry Head = Geometry.Parse("M0,14 L-4.4,10.1 A6,6 0 1 1 4.4,10.1 Z");
    const string Blue = "#579BFF";
    double dpi = 1;

    static LinearGradientBrush Gradient(Color top, Color bottom, Color? middle = null, double opacity = 1)
    {
        var brush = new LinearGradientBrush(top, bottom, 90) { Opacity = opacity };
        if (middle is Color center) brush.GradientStops.Insert(1, new(center, .5));
        brush.Freeze();
        return brush;
    }

    void Label(DrawingContext g, string value, double x, double y, string color, double width,
        double size = 11, bool symbol = false)
    {
        if (width < size || string.IsNullOrEmpty(value)) return;
        var text = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            symbol ? Icons : Face, size, B(color), dpi)
        {
            MaxTextWidth = Math.Min(4096, width),
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis
        };
        g.DrawText(text, new(x, y - text.Height / 2));
    }

    static void Line(DrawingContext g, string color, double x, double y, double bottom, double width = 1) =>
        g.DrawLine(new Pen(B(color), width), new(x, y), new(x, bottom));

    protected override void OnRender(DrawingContext g)
    {
        if (WidthOfView < 24 || ActualHeight < Ruler + 10 || duration <= 0 || rows.Length == 0) return;
        if (cache == null)
        {
            dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            cache = new();
            using (var strip = cache.Open()) DrawStrip(strip);
            if (waveScales.Count > 0) ApplyWaveGains();
            else if (cache.CanFreeze) cache.Freeze();
        }
        g.DrawDrawing(cache);
        if (ChannelCount > 0)
        {
            if (recordingLevels == null)
            {
                recordingLevels = new();
                using (var levels = recordingLevels.Open()) DrawRecordingLevels(levels);
                recordingLevels.Freeze();
            }
            g.DrawDrawing(recordingLevels);
            var button = AudioButton;
            bool over = hovered && button.Contains(pointer);
            if (over) g.DrawRoundedRectangle(B("Field"), null, button, 6, 6);
            Label(g, AudioExpanded ? "\uE70E" : "\uE70D", button.X + 5.5, button.Y + 12,
                over ? "Text" : "Muted", 14, 11, true);
        }
        int divider = mode == Mode.ResizeRow ? resizeRow : hovered && mode == Mode.None ? DividerAt(pointer) : -1;
        if (divider >= 0)
        {
            DrawDivider(g, Math.Min(Bottom, RowY(divider) + RowHeight(divider)), true);
            if (mode == Mode.ResizeRow) Hint(g, 0, $"{EditableHeight(divider):0} px");
        }
        if (mode == Mode.Marquee && dragging)
            g.DrawRectangle(B("#284886FF"), new Pen(B(Blue), 1), Marquee);
        if (markIn != null || markOut != null) DrawRange(g);
        if (hovered && mode == Mode.None && pointer.X >= Gutter && pointer.X <= Right && pointer.Y < Bottom)
        {
            var hit = Hit(pointer);
            if (hit.Bounds.Width > 0)
            {
                var lane = hit.Span.Id.Lane;
                double top = lane == Lane.Video ? Ruler : PrimaryEnd;
                g.PushClip(new RectangleGeometry(new(Gutter - 1, top, WidthOfView + 2, Math.Max(0, Bottom - top))));
                var shape = Surface.Contour(VisibleClip(hit.Bounds), ClipRadius);
                if (!selected.Contains(hit.Span.Id)) g.DrawGeometry(B("#12FFFFFF"), RimLight, shape);
                var edge = Handle(hit.Bounds, pointer);
                if (edge != Grip.Body)
                {
                    g.PushClip(shape);
                    DrawTrimTab(g, hit.Bounds, edge, true, true);
                    g.Pop();
                }
                g.Pop();
            }
            if (hit.Bounds.Width == 0 && ZoomSlot(pointer) is { } slot)
            {
                int row = RowAt(pointer.Y);
                double y = RowY(row), height = RowHeight(row), left = Math.Max(Gutter, X(slot.Start));
                double right = Math.Min(Right, X(slot.End));
                g.PushClip(new RectangleGeometry(new(Gutter, PrimaryEnd, WidthOfView, Bottom - PrimaryEnd)));
                var zoomStyle = Layers[(int)Lane.Zoom];
                g.DrawRoundedRectangle(B("#375F3CFF"), new Pen(B(zoomStyle.IconColor), 1),
                    new(left, y + 2, Math.Max(1, right - left), height - 4), ClipRadius, ClipRadius);
                if (right - left >= 18)
                    Label(g, "\uE710", (left + right) / 2 - 7, VisibleCenter(y, height),
                        zoomStyle.IconColor, 16, 14, true);
                g.Pop();
            }
            Line(g, Dark ? "#55FFFFFF" : "#58000000", pointer.X, Ruler - 8, Bottom);
        }
        var x = X(playTime);
        if (x >= Gutter - .01 && x <= Right + .01)
        {
            Line(g, "#42000000", x + 1, 11, Bottom, 2.5);
            Line(g, Blue, x, 10, Bottom, 1.55);
            g.PushTransform(new TranslateTransform(x, 1));
            g.DrawGeometry(B(Blue), new Pen(B("#58FFFFFF"), .75), Head);
            g.Pop();
        }
        if (mode == Mode.Clip && dragging && !SlidingHead) DrawDrag(g);
        else if ((mode == Mode.Scrub || mode == Mode.Range || SlidingHead && dragging || hovered && mode == Mode.None && pointer.Y < Ruler)
            && pointer.X >= Gutter && pointer.X <= Right)
            Hint(g, pointer.X, FrameLabel(T(pointer.X)));
    }

    void DrawStrip(DrawingContext g)
    {
        paintedClips.Clear();
        paintedSelection.Clear();
        paintedSelection.UnionWith(selected);
        g.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        g.DrawRoundedRectangle(B("Timeline"), null, new(1, Ruler - 1, ActualWidth - 2, Bottom - Ruler + 2), 8, 8);
        Label(g, Gutter > 40 ? $"{Fps:0.##} fps" : $"{Fps:0}", 9, 13, "Dim", Gutter - 11, 10.5);
        DrawRuler(g);
        g.PushClip(new RectangleGeometry(new(0, Ruler, ActualWidth, Math.Max(0, Bottom - Ruler))));
        DrawRow(g, 0, Ruler, PrimaryHeight);
        if (review != null) DrawSpeechCuts(g, review);
        g.Pop();
        if (Bottom > PrimaryEnd)
        {
            g.PushClip(new RectangleGeometry(new(0, PrimaryEnd, ActualWidth, Bottom - PrimaryEnd)));
            for (int i = RowAt(PrimaryEnd); i < rows.Length; i++)
            {
                var y = RowY(i);
                if (y >= Bottom) break;
                double height = RowHeight(i);
                if (y + height > PrimaryEnd) DrawRow(g, i, y, height);
            }
            g.Pop();
        }
        if (zoom > 1) g.DrawRoundedRectangle(B("Dim"), null, HorizontalThumb, 3, 3);
        if (Overflow > .1) g.DrawRoundedRectangle(B("Dim"), null, VerticalThumb, 2, 2);
    }

    SpeechReview? review;
    internal void ShowSpeechCuts(SpeechReview? plan)
    {
        review = plan;
        Refresh();
    }

    void DrawSpeechCuts(DrawingContext g, SpeechReview plan)
    {
        // Cache the bands with the strip, outside the playback repaint path.
        double top = Ruler + 2, height = Math.Max(1, PrimaryEnd - top - 2);
        var focus = new Pen(B("Text"), 1.5);
        double first = T(Gutter);
        int lo = 0, hi = plan.Cuts.Length;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (plan.Cuts[mid].End <= first) lo = mid + 1;
            else hi = mid;
        }
        for (int i = lo; i < plan.Cuts.Length; i++)
        {
            var (start, end) = plan.Cuts[i];
            double x = Math.Max(Gutter, X(start));
            if (x >= Right) break;
            double w = Math.Max(1, Math.Min(Right, X(end)) - x);
            bool cut = plan.Trims(i);
            g.DrawRectangle(B(cut ? "#66E04856" : "#342CB68C"), null, new(x, top, w, height));
            g.DrawRectangle(B(cut ? "#FF7A7A" : "#4DDEAD"), null, new(x, top, w, 3));
            if (i == plan.Selected) g.DrawRectangle(null, focus, new(x, top, w, height));
        }
    }

    string FrameLabel(double time)
    {
        long frames = (long)Math.Round(time * Fps);
        long whole = (long)Math.Floor(frames / Fps + 1e-7);
        long frame = frames - (long)Math.Ceiling(whole * Fps - 1e-7);
        return $"{Clock(whole)}:{frame:00}";
    }

    void DrawRuler(DrawingContext g)
    {
        bool frames = Scale > 164;
        double step = frames
            ? new[] { 1d, 2, 5, 10, 15, 20, 30, 60, 120, 240 }.FirstOrDefault(n => n * Scale / Fps >= 82, Fps) / Fps
            : Intervals.FirstOrDefault(n => n * Scale >= 72, Math.Max(1, Math.Ceiling(80 / Scale)));
        int parts = frames ? Math.Clamp((int)Math.Round(step * Fps), 1, 10) : step * Scale >= 145 ? 10 : 5;
        if (frames && parts > 1)
        {
            int count = (int)Math.Round(step * Fps);
            while (parts > 1 && (count % parts != 0 || step * Scale / parts < 6)) parts--;
        }
        g.PushClip(new RectangleGeometry(new(Gutter - 1, 0, WidthOfView + 3, Bottom)));
        var first = (long)Math.Floor(offset / step);
        var last = (long)Math.Ceiling((offset + Visible) / step);
        string tick = Dark ? "#4B4B51" : "#B2B2BA";
        for (long n = first; n <= last; n++)
        {
            double t = n * step, x = X(t);
            if (x >= Gutter && x < Right)
            {
                var label = new FormattedText(frames ? FrameLabel(t) : Clock(t), CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, Face, 10.5, B("Muted"), dpi);
                var left = Math.Max(Gutter + 4, x - label.Width / 2);
                if (left + label.Width <= Right) g.DrawText(label, new(left, 11 - label.Height / 2));
            }
            g.DrawEllipse(B("Dim"), null, new(x, 23), 1.8, 1.8);
            Line(g, Dark ? "#12FFFFFF" : "#11000000", x, Ruler + 1, Bottom - 1);
            for (int j = 1; j < parts; j++)
                g.DrawEllipse(B(tick), null, new(X(t + j * step / parts), 23), .95, .95);
        }
        g.Pop();
    }

    void DrawDivider(DrawingContext g, double y, bool active)
    {
        double width = active ? 26 : 16;
        g.DrawRoundedRectangle(B(active ? Blue : "Track"), null,
            new((Gutter - 7 - width) / 2, y - 2, width, 2), 1, 1);
    }

    void DrawRow(DrawingContext g, int index, double y, double height)
    {
        var row = rows[index];
        var style = Layers[(int)row.Lane];
        double center = index == 0 ? y + videoHeight * .5 : VisibleCenter(y, height);
        var label = row.Lane switch
        {
            Lane.Video => L("视频", "Video"),
            Lane.Zoom => L("镜头", "Zoom"),
            Lane.Caption => L("字幕", "CC"),
            Lane.Mark => L("标注", "Mark"),
            _ => L("音频", "Audio")
        };
        if (rowNumbers[index] > 1) label += " " + rowNumbers[index];
        bool expandable = index == 0 && ChannelCount > 0;
        if (!expandable || Gutter > 40)
            Label(g, style.Symbol, 10, center, style.IconColor, 18, 14, true);
        if (Gutter > 40) Label(g, label, expandable ? 29 : 32, center, "Muted", expandable ? 32 : Gutter - 42, 11.5);
        DrawDivider(g, y + height, false);
        g.PushClip(new RectangleGeometry(new(Gutter - 2, y, WidthOfView + 4, height)));
        g.DrawRoundedRectangle(B(Dark ? "#08FFFFFF" : "#07000000"), null,
            new(Gutter, y + 2, WidthOfView, height - 4), ClipRadius, ClipRadius);
        for (int n = FirstVisible(row); n < row.Items.Length; n++)
        {
            var span = row.Items[n];
            if (span.Start > offset + Visible) break;
            var bounds = ClipBounds(span, y, height);
            paintedClips.Add((span, bounds));
            DrawClip(g, span, bounds);
        }
        g.Pop();
    }

    Rect VisibleClip(Rect bounds)
    {
        // Extend beyond the continuous corners when the real trim edge is off screen.
        double x = Math.Max(bounds.Left, Gutter - 16);
        return new(x, bounds.Y, Math.Min(bounds.Right, Right + 16) - x, bounds.Height);
    }

    void DrawClip(DrawingContext g, SpanAt span, Rect bounds, bool draggingClip = false)
    {
        var style = Layers[(int)span.Id.Lane];
        double left = Math.Max(bounds.Left, Gutter), right = Math.Min(bounds.Right, Right);
        if (right <= left) return;
        bool video = span.Id.Lane == Lane.Video;
        var visible = VisibleClip(bounds);
        var shape = Surface.Contour(visible, ClipRadius);
        g.DrawGeometry(style.Body, RimShade, shape);
        g.PushClip(shape);
        var content = new Rect(left, bounds.Top, right - left, bounds.Height);
        bool backing = false;
        if (video && !draggingClip)
        {
            var clip = project.Clips[span.Id.Index];
            if (ChannelCount > 0)
            {
                content.Height -= AudioExpanded ? SoundHeight : VideoWaveHeight(bounds.Height);
                DrawClipAudio(g, clip, bounds, visible);
            }
            if (ShowFrames && Frames.Length > 0)
            {
                DrawFilm(g, clip, bounds, content);
                backing = true;
            }
        }
        else if (span.Id.Lane == Lane.Sound && !draggingClip)
        {
            var audio = project.Audio[span.Id.Index];
            if (audioPeaks.TryGetValue(audio.Path, out var wave) && wave.Peaks.Length > 0)
            {
                DrawWave(g, bounds, left, right, audio.In - wave.Start, audio.Speed, wave.End - wave.Start,
                    wave.Peaks, "#70C1FFE5", WaveChannel.Music, span.Id.Index);
                backing = true;
            }
        }
        double top = video ? Ruler : PrimaryEnd;
        content.Intersect(new Rect(Gutter, top, WidthOfView, Math.Max(0, Bottom - top)));
        if (!content.IsEmpty) DrawClipInfo(g, span, content, backing);
        bool focus = selected.Contains(span.Id);
        DrawTrimTab(g, bounds, Grip.Left, focus);
        DrawTrimTab(g, bounds, Grip.Right, focus);
        g.Pop();
        if (focus)
        {
            g.DrawGeometry(null, Dark ? LightOutline : DarkOutline, shape);
            if (visible.Width > 9 && visible.Height > 9)
                g.DrawGeometry(null, Dark ? RimShade : RimLight,
                    Surface.Contour(Rect.Inflate(visible, -1.65, -1.65), ClipRadius - 1.65));
        }
        else g.DrawGeometry(null, style.Rim, shape);
    }

    void DrawRange(DrawingContext g)
    {
        g.PushClip(new RectangleGeometry(new(Gutter - 3, 0, WidthOfView + 6, Bottom)));
        if (HasRange)
        {
            var x = X(markIn!.Value);
            var w = X(markOut!.Value) - x;
            g.DrawRectangle(B("#1E579BFF"), null, new(x, 0, w, Bottom));
            g.DrawRectangle(B("#A2579BFF"), null, new(x, Ruler - 5, w, 3));
        }
        foreach (var value in new[] { markIn, markOut })
        {
            if (value == null) continue;
            double x = X(value.Value);
            Line(g, Blue, x, 17, Bottom, 1);
            g.DrawRoundedRectangle(B(Blue), null, new(x - 2, 16, 4, 13), 1, 1);
        }
        g.Pop();
    }

    void DrawDrag(DrawingContext g)
    {
        // Scrolled layers stay behind the pinned video, including during drag.
        double top = grabbed.Id.Lane == Lane.Video ? Ruler : PrimaryEnd;
        g.PushClip(new RectangleGeometry(new(Gutter - 1, top, WidthOfView + 2, Math.Max(0, Bottom - top))));
        g.PushOpacity(.82);
        foreach (var (span, rect) in paintedClips)
        {
            if (!selected.Contains(span.Id)) continue;
            g.DrawGeometry(B("#9F101012"), null, Surface.Contour(VisibleClip(rect), ClipRadius));
            var preview = span with
            {
                Start = grip == Grip.Right ? span.Start : span.Start + delta,
                End = grip == Grip.Left ? span.End : span.End + delta
            };
            DrawClip(g, preview, ClipBounds(preview, rect.Top - 2, rect.Height + 4), draggingClip: true);
        }
        g.Pop();
        g.Pop();
        if (guide is double t && X(t) >= Gutter && X(t) <= Right)
            Line(g, "#FFD084", X(t), 14, Bottom, Reordering ? 3 : 1.5);
        var at = grip == Grip.Right ? grabbed.End : grabbed.Start;
        Hint(g, pointer.X, Reordering ? L($"插入位置 {slot + 1}", $"Insert at {slot + 1}") : FrameLabel(Math.Max(0, at + delta)));
    }

    void Hint(DrawingContext g, double x, string text)
    {
        double width = Math.Max(74, 14 + 7.9 * text.Length);
        double left = Math.Clamp(x + 10, 2, Math.Max(2, ActualWidth - width - 2));
        g.DrawRoundedRectangle(B("#EC292A2E"), new Pen(B("#47FFFFFF"), 1), new(left, 2, width, 21), 5, 5);
        Label(g, text, left + 8, 12, "#FFFFFF", width - 11, 11);
    }
}
