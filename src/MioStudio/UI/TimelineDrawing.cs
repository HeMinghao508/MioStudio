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
        string Text = "#FFFFFF", Pen? DarkSelection = null, string LightThemeIcon = "Muted")
    {
        public string IconColor => Dark ? Accent : LightThemeIcon;
    }

    // Same order as Lane. The two recording channels live inside the video clip.
    static readonly LayerStyle[] Layers = [
        Shaded("\uE8B2", "#253B59", "#60A5FA"),
        new("\uE8A3", "#7BB4FF", Gradient(B("#447FDA").Color, B("#305CA9").Color),
            SoftRim("#92C5FF", "#5587D6")),
        new("\uE7F0", "#B5C4D9", Gradient(B("#BCCADE").Color, B("#A6B7D0").Color),
            SoftRim("#E1ECFC", "#8198BC"), "#182638", Stroke(B("#DC216AD2"), 2)),
        new("\uE70F", "#B3C7B3", Gradient(B("#C1D3C1").Color, B("#A1B6A1").Color, B("#B3C7B3").Color),
            SoftRim("#DCEADC", "#849F86"), "#182D20", Stroke(B("#DC2D5B41"), 2)),
        new("\uE8D6", "#58D9B0", Gradient(B("#27897B").Color, B("#1B665B").Color),
            SoftRim("#73DBC6", "#339988"))
    ];
    static readonly LayerStyle SystemSound = Shaded("\uE767", "#164B61", "#38BDF8");
    static readonly LayerStyle Microphone = Shaded("\uE720", "#403568", "#A78BFA");
    const double ClipRadius = 5.5;
    static readonly Pen RimShade = Stroke(B("#500C0F18"), 2.6);
    static readonly Pen RimLight = Stroke(B("#70FFFFFF"), 1.4);
    static readonly Pen SelectionRim = Stroke(B("#DCFFFFFF"), 2);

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
    static readonly Brush ThumbnailShade = Gradient(B("#900B1525").Color, B("#1E071222").Color);
    static readonly double[] Intervals = [1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 14400, 28800, 86400];
    static readonly Geometry Head = Geometry.Parse("M-5.8,0 L5.8,0 Q7,0 7,1.5 L7,6 Q7,7 6,8 L0,13 L-6,8 Q-7,7 -7,6 L-7,1.5 Q-7,0 -5.8,0 Z");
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
        double size = 11, bool symbol = false, bool backdrop = false)
    {
        if (width < size || string.IsNullOrEmpty(value)) return;
        var text = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            symbol ? Icons : Face, size, B(color), dpi)
        {
            MaxTextWidth = Math.Min(4096, width),
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis
        };
        if (backdrop)
            g.DrawRoundedRectangle(B("#B30C1727"), null, new(x - 5, y - 8.8, text.Width + 10, 17.6), 4, 4);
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
            if (hit.Bounds.Width > 0 && !selected.Contains(hit.Span.Id))
            {
                var lane = hit.Span.Id.Lane;
                double top = lane == Lane.Video ? Ruler : PrimaryEnd;
                g.PushClip(new RectangleGeometry(new(Gutter - 1, top, WidthOfView + 2, Math.Max(0, Bottom - top))));
                var shape = Surface.Contour(VisibleClip(hit.Bounds), ClipRadius);
                g.DrawGeometry(B("#14FFFFFF"), RimLight, shape);
                g.Pop();
            }
            if (hit.Bounds.Width == 0 && ZoomSlot(pointer) is { } slot)
            {
                int row = RowAt(pointer.Y);
                double y = RowY(row), height = RowHeight(row), left = Math.Max(Gutter, X(slot.Start));
                double right = Math.Min(Right, X(slot.End));
                g.PushClip(new RectangleGeometry(new(Gutter, PrimaryEnd, WidthOfView, Bottom - PrimaryEnd)));
                g.DrawRoundedRectangle(B("#453D8CFF"), new Pen(B(Blue), 1),
                    new(left, y + 3, Math.Max(1, right - left), Math.Max(1, height - 6)), 5, 5);
                var center = new Point(Math.Clamp(left + 13, Gutter + 10, Right - 10), VisibleCenter(y, height));
                g.DrawEllipse(B("Accent"), null, center, 8, 8);
                var ink = new Pen(Brushes.White, 1.4);
                g.DrawLine(ink, new(center.X - 4, center.Y), new(center.X + 4, center.Y));
                g.DrawLine(ink, new(center.X, center.Y - 4), new(center.X, center.Y + 4));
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
        g.DrawLine(new Pen(B("Line"), 1), new(Gutter - 7, Ruler + 6), new(Gutter - 7, Bottom - 6));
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
            if (x >= Gutter - 1 && Right - x > (frames ? 68 : 39))
                Label(g, frames ? FrameLabel(t) : Clock(t), x + 2, 10.5, "Muted", Math.Max(44, step * Scale - 4), 10.5);
            Line(g, "Dim", x, 18, Ruler - 4);
            Line(g, Dark ? "#0DFFFFFF" : "#0E000000", x, Ruler + 1, Bottom - 1);
            for (int j = 1; j < parts; j++)
                Line(g, tick, X(t + j * step / parts), 22, Ruler - 4);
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
            Lane.Zoom => L("缩放", "Zoom"),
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
        g.DrawRoundedRectangle(B(Dark ? "#17FFFFFF" : "#0F000000"), null,
            new(Gutter, y + 2, WidthOfView, height - 4), 4, 4);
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

    string NameOf(SpanAt s)
    {
        int i = s.Id.Index;
        return s.Id.Lane switch
        {
            Lane.Video => L($"片段 {i + 1:00}", $"Clip {i + 1:00}") +
                (project.Clips[i].Speed == 1 ? "" : $"  ·  {project.Clips[i].Speed:0.##}×"),
            Lane.Zoom => $"Zoom {i + 1}   ·   {project.Zooms[i].Scale:0.##}×",
            Lane.Caption => project.Captions[i].Text.Replace('\n', ' '),
            Lane.Mark => project.Annotations[i].Kind switch
            {
                "text" => project.Annotations[i].Text.Replace('\n', ' '),
                var kind => MarkName(kind)
            },
            _ => Path.GetFileName(project.Audio[i].Path)
        };
    }

    string ZoomLabel(SpanAt span, double space) => space switch
    {
        >= 93 => NameOf(span),
        >= 69 => $"Zoom {project.Zooms[span.Id.Index].Scale:0.##}×",
        _ => "Zoom"
    };

    Rect VisibleClip(Rect bounds)
    {
        double x = Math.Max(bounds.Left, Gutter - 10);
        return new(x, bounds.Y, Math.Min(bounds.Right, Right + 10) - x, bounds.Height);
    }

    void DrawClip(DrawingContext g, SpanAt span, Rect bounds)
    {
        var style = Layers[(int)span.Id.Lane];
        double left = Math.Max(bounds.Left, Gutter), right = Math.Min(bounds.Right, Right);
        if (right <= left) return;
        bool video = span.Id.Lane == Lane.Video;
        var visible = VisibleClip(bounds);
        var shape = Surface.Contour(visible, ClipRadius);
        g.DrawGeometry(style.Body, RimShade, shape);
        g.PushClip(shape);
        double center = video ? bounds.Y + (bounds.Height - SoundHeight) / 2 : VisibleCenter(bounds.Y, bounds.Height);
        if (video)
        {
            var clip = project.Clips[span.Id.Index];
            bool film = ShowFrames && Frames.Length > 0;
            if (film)
            {
                double imageHeight = bounds.Height - SoundHeight - 4;
                double tile = Math.Max(16, imageHeight * Frames[0].PixelWidth / Frames[0].PixelHeight);
                for (double x = bounds.Left + Math.Floor((left - bounds.Left) / tile) * tile; x < right; x += tile)
                {
                    double t = clip.In + (x - bounds.Left) / Scale * clip.Speed;
                    int frame = Math.Clamp((int)(t / project.SourceDuration * Frames.Length), 0, Frames.Length - 1);
                    g.DrawImage(Frames[frame], new(x, bounds.Y + 2, tile + .25, imageHeight));
                }
                g.DrawRectangle(ThumbnailShade, null, visible);
                center = bounds.Top + 13;
            }
            if (ChannelCount > 0)
            {
                DrawClipAudio(g, clip, bounds, visible);
                if (!film && !AudioExpanded) center -= VideoWaveHeight(bounds.Height) / 2;
            }
        }
        else if (span.Id.Lane == Lane.Sound)
        {
            var audio = project.Audio[span.Id.Index];
            if (audioPeaks.TryGetValue(audio.Path, out var wave))
                DrawWave(g, bounds, left, right, audio.In - wave.Start, audio.Speed, wave.End - wave.Start,
                    wave.Peaks, "#70C1FFE5", WaveChannel.Music, span.Id.Index);
        }
        bool zoomClip = span.Id.Lane == Lane.Zoom;
        double margin = zoomClip && right - left < 53 ? 4 : 10;
        double space = right - left - 2 * margin;
        string text = zoomClip ? ZoomLabel(span, space) : NameOf(span);
        if (video && right - left > 170) text += $"   ·   {span.End - span.Start:0.##}s";
        Label(g, text, left + margin, center, style.Text, space, 11.5,
            backdrop: video && ShowFrames && Frames.Length > 0);
        bool focus = selected.Contains(span.Id);
        if (focus)
        {
            foreach (double x in new[] { bounds.Left + 2, bounds.Right - 5 })
                if (x > Gutter - 5 && x < Right) g.DrawRoundedRectangle(style.DarkSelection?.Brush ?? Brushes.White, null,
                    new(x, bounds.Y + bounds.Height * .26, 2.4, bounds.Height * .48), 1.2, 1.2);
        }
        g.Pop();
        if (focus)
        {
            g.DrawGeometry(null, style.DarkSelection ?? SelectionRim, shape);
            if (visible.Width > 9 && visible.Height > 9)
                g.DrawGeometry(null, style.DarkSelection == null ? RimShade : RimLight,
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
        g.PushClip(new RectangleGeometry(new(Gutter - 1, Ruler, WidthOfView + 2, Bottom - Ruler)));
        g.PushOpacity(.82);
        foreach (var (span, rect) in paintedClips)
        {
            if (!selected.Contains(span.Id)) continue;
            g.DrawRoundedRectangle(B("#9F101012"), null, rect, 4, 4);
            var a = X(span.Start + (grip == Grip.Right ? 0 : delta));
            var b = X(span.End + (grip == Grip.Left ? 0 : delta));
            var ghost = new Rect(a, rect.Y, Math.Max(2, b - a - 1), rect.Height);
            var style = Layers[(int)span.Id.Lane];
            g.DrawRoundedRectangle(style.Body, style.Rim, ghost, 4, 4);
            Label(g, NameOf(span), Math.Max(a, Gutter) + 8, rect.Top + rect.Height / 2, style.Text,
                Math.Min(b, Right) - Math.Max(a, Gutter) - 16);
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
