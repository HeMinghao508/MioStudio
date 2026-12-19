using MioStudio.Core;
using SkiaSharp;
using static MioStudio.Rendering.SceneGeometry;

namespace MioStudio.Rendering;

/// <summary>Measure at a canonical short edge of 1080 so the preview and export wrap identically.</summary>
internal sealed partial class TypePainter : IDisposable
{
    private readonly SKTypeface _face = SKFontManager.Default.MatchFamily("Microsoft YaHei UI", SKFontStyle.Bold)
        ?? SKFontManager.Default.MatchCharacter('中') ?? SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
    private readonly SKFont _font;
    private readonly SKPaint _paint = new() { IsAntialias = true };
    private readonly record struct Key(string Text, int Width, int Height, float Size);
    internal sealed record Block(string[] Lines, float Size, float Width, float Height, float Step, float Baseline);
    private readonly Dictionary<Key, Block> _cache = [];
    private readonly LayerIndex<Caption> _captions = new(static c => c.Start, static c => c.End);

    internal TypePainter()
    {
        _font = new SKFont(_face, 42) { Subpixel = true, LinearMetrics = true, Hinting = SKFontHinting.None };
    }

    private static (string[] Lines, float Width) Wrap(SKFont font, string text, float maxWidth)
    {
        var lines = new List<string>();
        float width = 0;
        foreach (var paragraph in text.Replace("\r", "").Split('\n'))
        {
            var rest = paragraph.AsSpan();
            if (rest.Length == 0) lines.Add("");
            while (rest.Length > 0)
            {
                int count = Math.Clamp(font.BreakText(rest, maxWidth), 1, rest.Length);
                if (count < rest.Length)
                {
                    if (char.IsHighSurrogate(rest[count - 1])) count = count == 1 ? 2 : count - 1;
                    int word = rest[..count].LastIndexOf(' ');
                    if (word > count / 2) count = word;
                }
                var line = rest[..count].TrimEnd();
                lines.Add(line.ToString());
                width = Math.Max(width, font.MeasureText(line));
                rest = rest[count..].TrimStart();
            }
        }
        return ([.. lines], width);
    }

    private Block Layout(Key key)
    {
        if (_cache.TryGetValue(key, out var found)) return found;
        _font.Size = key.Size;
        var (lines, width) = Wrap(_font, key.Text, key.Width);
        var metrics = _font.Metrics;
        float lineHeight = metrics.Descent - metrics.Ascent;
        float step = lineHeight + key.Size * .06f;
        float height = lineHeight + (lines.Length - 1) * step;
        float fit = Math.Min(1, Math.Min(key.Height / Math.Max(1, height), key.Width / Math.Max(1, width)));
        if (_cache.Count >= 24) _cache.Clear();
        return _cache[key] = new(lines, key.Size * fit, width * fit, height * fit, step * fit, -metrics.Ascent * fit);
    }

    // Place first so a label near the edges scales about its actual center
    // and uses the same bounds for its filter, clipping and glyphs.
    internal (Block Block, SKRect Box) Measure(string text, float size, SKRect bounds, float width, float height)
    {
        size = Math.Clamp(size, 4, 320);
        float maxWidth = bounds.Width, maxHeight = bounds.Height;
        var block = Layout(new(text, Math.Max(4, (int)maxWidth), Math.Max(4, (int)maxHeight), size));
        float w = Math.Min(width, block.Width + block.Size * 1.15f);
        float h = Math.Min(height, block.Height + block.Size * .48f);
        float x = Math.Clamp(bounds.MidX, w * .5f, width - w * .5f);
        float y = Math.Clamp(bounds.MidY, h * .5f, height - h * .5f);
        return (block, SKRect.Create(x - w / 2, y - h / 2, w, h));
    }

    internal void Draw(SKCanvas canvas, Block block, SKRect box, SKColor color, float background = 0, bool shadow = false)
    {
        float x = box.MidX, y = box.MidY;
        _paint.Style = SKPaintStyle.Fill;
        if (background > 0)
        {
            _paint.Color = new SKColor(8, 8, 10, (byte)(255 * Math.Min(1, background)));
            using var path = Contour(box, block.Size * .35f);
            canvas.DrawPath(path, _paint);
        }
        float baseline = y - block.Height / 2 + block.Baseline;
        _font.Size = block.Size;
        foreach (var line in block.Lines)
        {
            if (shadow)
            {
                _paint.Color = new SKColor(0, 0, 0, 126);
                canvas.DrawText(line, x, baseline + block.Size * .046f, SKTextAlign.Center, _font, _paint);
            }
            _paint.Color = color.WithAlpha(255);
            canvas.DrawText(line, x, baseline, SKTextAlign.Center, _font, _paint);
            baseline += block.Step;
        }
    }

    internal void Subtitles(SKCanvas canvas, Project project, double time,
        float width, float height, float unit)
    {
        var style = project.CaptionStyle;
        if (style.IsSliding) _captions.Clear();
        else if (_slide != null)
        {
            _slide.Dispose();
            _slide = null;
        }
        int saved = canvas.Save();
        try
        {
            canvas.Scale(unit);
            width /= unit;
            height /= unit;
            float hotkeyY = height * .84f;
            if (style.IsSliding)
                hotkeyY = (_slide ??= new()).Draw(canvas, project, time, width, height, hotkeyY);
            else foreach (var caption in _captions.Candidates(project.Captions, time))
            {
                if (time < caption.Start || time >= caption.End) continue;
                if (string.IsNullOrWhiteSpace(caption.Text)) continue;
                var bounds = SKRect.Create(width * .065f, height * (style.Y - .375f), width * .87f, height * .75f);
                var (block, box) = Measure(caption.Text, style.Size, bounds, width, height);
                Draw(canvas, block, box, Color(style.Color, SKColors.White), style.Background, shadow: true);
                if (box.Bottom > hotkeyY - 75 && box.Top < hotkeyY + 75) hotkeyY = Math.Max(75, box.Top - 92);
            }
            if (project.Cursor.ShowKeys)
                Shortcuts(canvas, project, time, width, height, hotkeyY);
        }
        finally { canvas.RestoreToCount(saved); }
    }

    public void Dispose()
    {
        _captions.Clear();
        _cache.Clear();
        _slide?.Dispose();
        _islandMix.Dispose();
        _islandSurface?.Dispose();
        _paint.Dispose();
        _font.Dispose();
        _face.Dispose();
    }
}
