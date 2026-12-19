using System.Text;
using MioStudio.Core;
using SkiaSharp;
using static MioStudio.Rendering.SceneGeometry;

namespace MioStudio.Rendering;

internal sealed partial class TypePainter
{
    private WordSlidePainter? _slide;

    // This is a screen-space subtitle. Only the moving text gets a directional
    // blur. The backing, its rim and the adjacent word have separate motion.
    private sealed class WordSlidePainter : IDisposable
    {
        private readonly SKTypeface _latin = SKFontManager.Default.MatchFamily("Times New Roman", SKFontStyle.Normal)
            ?? SKTypeface.FromFamilyName("Georgia");
        private readonly SKTypeface _east = SKFontManager.Default.MatchFamily("SimSun", SKFontStyle.Normal)
            ?? SKFontManager.Default.MatchCharacter('中') ?? SKTypeface.FromFamilyName("Microsoft YaHei UI");
        private readonly SKFont _font = new() { Subpixel = true, LinearMetrics = true, Hinting = SKFontHinting.None };
        private readonly SKPaint _ink = new() { IsAntialias = true };
        private Caption[]? _cues;
        private CaptionSequence.Word[] _words = [];
        private const float LineStep = 1.16f;
        private readonly record struct Label(string[] Lines, bool East, float ScaleX, float Width, float Size)
        {
            public float Height => (1.57f + (Lines.Length - 1) * LineStep) * Size;
        }
        private readonly Dictionary<string, Label> _labels = [];
        private float _size, _available, _maxHeight;
        private bool _byWord;

        private Label Measure(string text)
        {
            if (_labels.TryGetValue(text, out var cached)) return cached;
            bool east = false;
            foreach (var rune in text.EnumerateRunes())
                if (CaptionSequence.IsEastAsian(rune.Value)) { east = true; break; }
            _font.Typeface = east ? _east : _latin;
            _font.Size = _size;
            float scale = east ? .94f : .74f;
            // Whole cues can span several lines. Wrap at a stable logical width
            // and reduce the entire block proportionally if it is too tall.
            (string[] lines, float advance) = _byWord
                ? ([text], _font.MeasureText(text))
                : Wrap(_font, text, (_available - _size) / scale);
            float size = Math.Min(_size, _maxHeight / (1.57f + LineStep * (lines.Length - 1)));
            scale = Math.Min(scale, (_available - _size) / Math.Max(1, advance));
            float minimum = text.Length == 1 ? 1.46f : 1.73f;
            float width = Math.Min(_available, Math.Max(minimum * size, advance * (size / _size) * scale + .96f * size));
            if (_labels.Count >= 128) _labels.Clear();
            return _labels[text] = new(lines, east, scale, width, size);
        }

        public float Draw(SKCanvas c, Project p, double time, float width, float height, float hotkeyY)
        {
            bool byWord = p.CaptionStyle.WordSlide;
            if (_cues != p.Captions || _byWord != byWord)
            {
                _words = CaptionSequence.Build(p.Captions, byWord);
                _cues = p.Captions;
                _byWord = byWord;
                _labels.Clear();
            }
            int i = PointerMotion.LastAt(_words, time, static x => x.Start);
            if (i < 0) return hotkeyY;
            var word = _words[i];
            bool next = i + 1 < _words.Length && _words[i + 1].Linked;
            double end = next ? _words[i + 1].Start : word.End;
            if (time >= end) return hotkeyY;

            var style = p.CaptionStyle.Card;
            float size = Math.Clamp(style.Size, 20, 100);
            if (_size != size || _available != width * .87f || _maxHeight != height * .75f)
            {
                _size = size;
                _available = width * .87f;
                _maxHeight = height * .75f;
                _labels.Clear();
            }
            var label = Measure(word.Text);
            double elapsed = time - word.Start, remaining = Math.Min(end, word.End) - time;
            double duration = Math.Min(end, word.End) - word.Start;
            double enter = Math.Min(.125, duration * .54);
            double leave = Math.Min(next ? .085 : .115, duration * .36);
            float reveal = word.Linked ? 1 : Smooth(elapsed / enter);
            float hide = next ? 1 : Smooth(remaining / leave);
            float h = label.Height;
            size = label.Size;
            float x = width / 2, w = label.Width;
            float sweep = 0;
            Label previous = default;
            if (word.Linked && elapsed < .35)
            {
                previous = Measure(_words[i - 1].Text);
                // The leading edge changes width in about two frames at 60 Hz.
                // The other edge catches up over a longer, damped recentering.
                float blend = Smooth(elapsed / .026);
                float diff = label.Width - previous.Width;
                w = previous.Width + diff * blend;
                float vertical = Smooth(elapsed / .10);
                h = previous.Height + (h - previous.Height) * vertical;
                size = previous.Size + (size - previous.Size) * vertical;
                float u = (float)elapsed * 28;
                x += .5f * diff * blend * (1 + u) * MathF.Exp(-u);
                x = Math.Clamp(x, w / 2 + size * .2f, width - w / 2 - size * .2f);
                sweep = Math.Min(.1f * size, Math.Abs(diff) * blend * (1 - blend) * .38f);
            }
            float y = Math.Clamp(height * style.Y, h * .6f, height - h * .6f);
            var box = SKRect.Create(x - w / 2, y - h / 2, w, h);
            var color = Color(style.Color, SKColors.Black);
            Plate(c, box, size, reveal * hide * Math.Clamp(style.Background, 0, 1), sweep, style);
            // Finish the old word even when the backing is already resizing.
            // A short gap between cues consumes this tail without holding ink.
            const float handoff = .57f;
            const double tail = .064;
            if (word.Linked && elapsed < tail)
            {
                double since = time - Math.Min(word.Start, _words[i - 1].End);
                PaintWord(c, previous, width / 2, y, color, 1, handoff + (1 - handoff) * Unit(since / tail));
            }
            float exit = remaining < 0 ? handoff + (1 - handoff) * Unit(-remaining / tail)
                : (next ? handoff : 1) * (1 - Unit(remaining / leave));
            PaintWord(c, label, width / 2, y, color, (float)(elapsed / enter), exit);
            if (box.Bottom > hotkeyY - 75 && box.Top < hotkeyY + 75) hotkeyY = Math.Max(75, box.Top - 102);
            return hotkeyY;
        }

        private void Plate(SKCanvas c, SKRect box, float size, float opacity, float sweep, CaptionLook style)
        {
            if (opacity <= 0) return;
            int saved = c.Save();
            using var motion = sweep < .15f ? null : SKImageFilter.CreateBlur(sweep, 0, SKShaderTileMode.Decal);
            if (motion != null)
            {
                c.ClipRect(SKRect.Inflate(box, size * .55f, size * .25f));
                _ink.ImageFilter = motion;
                _ink.Color = SKColors.White;
                c.SaveLayer(_ink);
                _ink.ImageFilter = null;
            }
            float rim = .137f * size, radius = .16f * size;
            _ink.Color = SKColors.Black.WithAlpha((byte)(26 * opacity));
            // A stroke keeps the rim out of the translucent fill. Preserve the
            // original compositing for automatic word cards in older projects.
            bool legacy = _byWord && style.BackgroundColor == null;
            if (legacy)
                c.DrawRoundRect(SKRect.Inflate(box, rim, rim), radius + rim, radius + rim, _ink);
            else
            {
                _ink.Style = SKPaintStyle.Stroke;
                _ink.StrokeWidth = rim;
                c.DrawRoundRect(SKRect.Inflate(box, rim / 2, rim / 2), radius + rim / 2, radius + rim / 2, _ink);
                _ink.Style = SKPaintStyle.Fill;
            }
            _ink.Color = SlideBackground(style).WithAlpha((byte)MathF.Round((legacy ? 254 : 255) * opacity));
            c.DrawRoundRect(box, radius, radius, _ink);
            c.RestoreToCount(saved);
        }

        private void PaintWord(SKCanvas c, Label label, float x, float y, SKColor color, float enter, float exit)
        {
            // Incoming motion decelerates past the opacity ramp. The outgoing
            // word crosses the left edge while the next one is still blurred.
            float alpha = Smooth(enter) * (1 - Smooth(exit));
            if (alpha < .004f) return;
            float approach = 1 - Unit(enter);
            // Translation continues for several frames after reaching full
            // opacity. A short word rolls directly into its outgoing motion.
            float arrival = enter < 3 ? .65f * MathF.Exp(-2.45f * enter) : 0;
            float travel = _byWord ? label.Width : Math.Min(label.Width, label.Size * 5);
            float offset = travel * (arrival - .65f * Smooth(exit));
            float blur = label.Size * Math.Max(approach, Math.Min(1, exit * 1.8f));
            _ink.Color = color.WithAlpha((byte)MathF.Round(255 * alpha));
            _font.Typeface = label.East ? _east : _latin;
            _font.Size = label.Size;
            int saved = c.Save();
            c.Translate(x + offset, y);
            using var filter = blur < 1 ? null : SKImageFilter.CreateBlur(blur * .118f, blur * .042f, SKShaderTileMode.Decal);
            if (filter != null)
            {
                float half = label.Width / 2 + label.Size * .25f;
                float halfHeight = label.Height / 2 + label.Size * .215f;
                c.ClipRect(new SKRect(-half, -halfHeight, half, halfHeight));
                _ink.ImageFilter = filter;
                c.SaveLayer(_ink);
                _ink.ImageFilter = null;
                _ink.Color = color;
            }
            c.Scale(label.ScaleX, 1);
            float baseline = label.Size * ((label.East ? .34f : .23f) - (label.Lines.Length - 1) * LineStep / 2);
            foreach (var line in label.Lines)
            {
                c.DrawText(line, 0, baseline, SKTextAlign.Center, _font, _ink);
                baseline += label.Size * LineStep;
            }
            c.RestoreToCount(saved);
        }

        public void Dispose()
        {
            _ink.Dispose();
            _font.Dispose();
            _east.Dispose();
            _latin.Dispose();
        }
    }
}
