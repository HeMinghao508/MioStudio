using System.Globalization;
using System.Windows;
using System.Windows.Media;
using MioStudio.Core;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

internal sealed partial class Timeline
{
    static readonly Geometry PointerTip = Geometry.Parse("M3,2.2 L3.7,8.1 5.1,6.5 6.65,9 7.9,8.25 6.4,5.8 8.7,5.45 Z");

    void DrawFilm(DrawingContext g, VideoClip clip, Rect bounds, Rect content)
    {
        // Reserve the waveform before fitting the film. Keep the source time
        // anchored to the actual clip when only part of it is in the viewport.
        double height = content.Height - 4;
        double tile = Math.Max(16, height * Frames[0].PixelWidth / Frames[0].PixelHeight);
        double first = bounds.Left + Math.Floor((content.Left - bounds.Left) / tile) * tile;
        double inset = TrimTab(bounds);
        var left = Math.Max(content.Left, bounds.Left + inset);
        var right = Math.Min(content.Right, bounds.Right - inset);
        if (right <= left) return;
        g.PushClip(new RectangleGeometry(new(left, bounds.Y + 2, right - left, height)));
        for (double x = first; x < content.Right; x += tile)
        {
            double t = clip.In + (x - bounds.Left) / Scale * clip.Speed;
            int index = Math.Clamp((int)(t / project.SourceDuration * Frames.Length), 0, Frames.Length - 1);
            g.DrawImage(Frames[index], new(x, bounds.Top + 2, tile + .25, height));
        }
        g.Pop();
    }

    void DrawTrimTab(DrawingContext g, Rect bounds, Grip side, bool selected, bool hot = false)
    {
        double width = TrimTab(bounds);
        double x = side == Grip.Left ? bounds.Left : bounds.Right - width;
        if (width < 2 || x >= Right || x + width <= Gutter) return;
        g.DrawRectangle(B(hot ? "#CBFFFFFF" : selected ? "#80FFFFFF" : "#32FFFFFF"), null,
            new(x, bounds.Y, width, bounds.Height));
        if (!selected || width < 4) return;
        double half = Math.Min(9, bounds.Height * .24);
        g.DrawRoundedRectangle(B("#BF211D34"), null,
            new(x + width / 2 - 1, bounds.Top + bounds.Height / 2 - half, 2, 2 * half), 1, 1);
    }

    void DrawClipInfo(DrawingContext g, SpanAt span, Rect area, bool backing)
    {
        double width = area.Width - (backing ? 30 : 20);
        if (area.Height < 16 || width < 11) return;
        var lane = span.Id.Lane;
        var style = Layers[(int)lane];
        int index = span.Id.Index;
        double cx = area.Left + area.Width / 2, cy = area.Top + area.Height / 2;
        var color = B(style.Text);
        FormattedText Text(string words, double size = 12) =>
            new(words, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, size, color, dpi);
        FormattedText Metadata(string words, double size = 11.5)
        {
            var text = Text(words, size);
            // Only built-in clip labels contain these Fluent icon characters.
            for (int i = 0; i < words.Length; ++i)
            {
                if (words[i] is < '\uE000' or > '\uF8FF') continue;
                text.SetFontFamily(Icons.FontFamily, i, 1);
                text.SetFontWeight(FontWeights.Normal, i, 1);
            }
            return text;
        }
        void Place(FormattedText text, double y, bool pointerBadge = false)
        {
            var start = cx - (text.Width + (pointerBadge ? 16 : 0)) * .5;
            if (pointerBadge)
            {
                var ink = B("#DBD6FF");
                g.PushTransform(new TranslateTransform(Math.Round(start), Math.Round(y) - 5.5));
                g.DrawRoundedRectangle(null, new Pen(ink, 1.1), new(0, 0, 11, 11), 2, 2);
                g.DrawGeometry(ink, null, PointerTip);
                g.Pop();
                start += 16;
            }
            if (backing)
            {
                // Keep all thumbnails at full contrast outside the small label.
                var fill = lane == Lane.Video ? B("#B30C1727") : B("#E211483F");
                g.DrawRoundedRectangle(fill, null, new(start - 5, y - 9, text.Width + 10, 18), 5, 5);
            }
            g.DrawText(text, new(start, y - text.Height * .5));
        }

        if (lane is not (Lane.Video or Lane.Zoom))
        {
            var cue = lane switch
            {
                Lane.Caption => project.Captions[index].Text,
                Lane.Mark => project.Annotations[index] is { Kind: "text" } mark
                    ? mark.Text : MarkName(project.Annotations[index].Kind),
                _ => Path.GetFileName(project.Audio[index].Path)
            };
            var label = Text(cue.ReplaceLineEndings(" "));
            label.MaxLineCount = 1;
            label.MaxTextWidth = Math.Min(4096, width);
            label.Trimming = TextTrimming.CharacterEllipsis;
            Place(label, cy);
            return;
        }

        string name, value, detail, illustrated;
        if (lane == Lane.Zoom)
        {
            var z = project.Zooms[index];
            name = L($"镜头 {index + 1}", $"Zoom {index + 1}");
            value = $"{z.Scale:0.##}×";
            detail = z.Follow ? L("自动", "Auto") : L("手动", "Manual");
            illustrated = "\uE721 " + value + (z.Follow ? "   \uE962 " : "   \uE70F ") + detail;
        }
        else
        {
            name = L($"片段 {index + 1}", $"Clip {index + 1}");
            value = $"{project.Clips[index].Speed:0.##}×";
            var duration = span.End - span.Start;
            detail = duration >= 60 ? Clock(duration) : $"{duration:0.##}s";
            illustrated = $"{detail}   \uEC49 {value}";
        }

        // Fit the most useful values first. A label never straddles a trim
        // target or leaves an orphan line on a collapsed track.
        var info = lane == Lane.Zoom ? $"{value}   ·   {detail}" : $"{detail}   ·   {value}";
        var primary = Metadata(illustrated, 12);
        if (primary.Width > width) primary = Text(info);
        if (primary.Width > width) primary = Text(value);
        if (primary.Width > width) return;
        if (!backing && area.Height >= 35)
        {
            bool pointerBadge = lane == Lane.Zoom;
            var title = pointerBadge ? Text(name, 11.5) : Metadata($"{style.Symbol}  {name}");
            if (title.Width + (pointerBadge ? 16 : 0) <= width)
            {
                if (pointerBadge) title.SetForegroundBrush(B("#DBD6FF"));
                Place(title, cy - 8, pointerBadge);
                Place(primary, cy + 8);
                return;
            }
        }
        var line = Metadata($"{style.Symbol}  {name}    {info}");
        Place(line.Width <= width ? line : primary, cy);
    }
}
