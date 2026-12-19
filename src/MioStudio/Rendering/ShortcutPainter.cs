using MioStudio.Core;
using SkiaSharp;

namespace MioStudio.Rendering;

// Every pose is a function of edit time. The same run can be scrubbed backwards
// or drawn at a different frame rate without advancing any animation state.
internal sealed partial class TypePainter
{
    private readonly record struct Chord(double Time, int Run, string Text, int Count, double Began);
    private Chord[] _chords = [];
    private VideoClip[]? _clips;
    private KeyEvent[]? _keys;
    private double[] _cuts = [];
    private float _hold;

    private void Prepare(Project p)
    {
        if (_clips == p.Clips && _keys == p.DisplayedKeys && _hold == p.Shortcuts.Hold) return;
        _clips = p.Clips;
        _keys = p.DisplayedKeys;
        _hold = p.Shortcuts.Hold;
        List<double> cuts = [0];
        double start = 0;
        for (int i = 0; i < _clips.Length; i++)
        {
            if (i > 0 && Math.Abs(_clips[i - 1].Out - _clips[i].In) > 1e-6) cuts.Add(start);
            start += _clips[i].Duration;
        }
        _cuts = [.. cuts];
        List<Chord> keys = [];
        int run = 0;
        foreach (var (time, index, _) in p.Events(_keys, static k => k.Time))
        {
            while (run + 1 < _cuts.Length && _cuts[run + 1] <= time) run++;
            var k = _keys[index];
            var prev = keys.Count != 0 ? keys[^1] : default;
            bool linked = keys.Count > 0 && prev.Run == run && time - prev.Time <= _hold;
            bool repeat = linked && k.Text == prev.Text;
            if (repeat && time - prev.Time < .1 && _keys != p.Pointer.DisplayKeys) continue;
            keys.Add(new(time, run, k.Text, repeat ? prev.Count + 1 : 1, linked ? prev.Began : time));
        }
        _chords = [.. keys];
    }

    private static float Unit(double t) => (float)Math.Clamp(t, 0, 1);
    private static float Smooth(double t)
    {
        float x = Unit(t);
        return x * x * (3 - 2 * x);
    }

    private void Shortcuts(SKCanvas canvas, Project p, double time, float width, float height, float safeY)
    {
        Prepare(p);
        int i = PointerMotion.LastAt(_chords, time, static k => k.Time);
        if (i < 0 || time - _chords[i].Time >= _hold + 1 ||
            _chords[i].Run != PointerMotion.LastAt(_cuts, time, static t => t)) return;
        var style = p.Shortcuts;
        bool island = style.Animation == "island";
        string position = style.Position == "auto" ? (island ? "top" : "left") : style.Position;
        float scale = Math.Min(width / 1920, height / 900) * style.Size;
        float margin = 38 * scale;
        float y = position == "top" ? 94 * scale : height - 59 * scale;
        if (position == "center") y = Math.Min(y, safeY);
        if (island)
        {
            DrawIsland(canvas, i, time, position, y, scale, width, style);
            return;
        }

        float next = 0;
        for (int n = i; n >= 0 && i - n < 4 && _chords[n].Run == _chords[i].Run; n--)
        {
            var key = _chords[n];
            double elapsed = time - key.Time;
            bool plain = style.Animation is "fade" or "elastic", slide = style.Animation == "slide";
            double enter = plain ? .14 : slide ? .375 : 0;
            double lifetime = enter + _hold + (plain ? .22 : .5);
            if (elapsed >= lifetime) break;
            float fade = plain ? 0 : Unit((elapsed - enter - _hold) / .5);
            float alpha = plain ? Smooth(elapsed / enter) * (1 - Smooth((elapsed - enter - _hold) / .22))
                : Unit(elapsed / .07);
            float sx = 1, sy = 1;
            float travel = 1 - Unit(elapsed / lifetime);
            float rise = plain ? 0 : 200 * (1 - travel * travel);
            if (slide)
            {
                float t = 1 - Unit(elapsed / .375);
                sx = sy = 1 - .72f * t * t * t;
                rise -= 110 * t * t * t;
                alpha = Smooth(alpha);
            }
            alpha *= 1 - fade;
            // Leave room between rapid chords without shifting an older label
            // before the new stroke actually arrives.
            if (plain && n < i)
            {
                alpha *= 1 - Smooth((time - _chords[n + 1].Time) / enter);
                if (alpha <= .001 || n < i - 1) break;
            }
            else if (n < i) rise = float.Lerp(rise, Math.Max(rise, next + 70), Smooth((time - _chords[n + 1].Time) / .13));
            next = rise;
            _font.Size = 50;
            float textWidth = Math.Max(1, _font.MeasureText(key.Text));
            float unit = Math.Min(scale, (width - 2 * margin) / (textWidth * 1.20f));
            float half = textWidth * unit * sx * .5f;
            float x = position == "left" ? margin + half : position == "right" ? width - margin - half : width / 2;
            canvas.Save();
            canvas.Translate(x, y + rise * unit * (position == "top" ? 1 : -1));
            canvas.Scale(sx * unit, sy * unit);
            TextPass(canvas, key.Text, 21, SKColors.Black, alpha * .96f, 19 + fade * 40);
            TextPass(canvas, key.Text, 19, SKColors.Black, alpha * .78f, 3.2f + fade * 40);
            TextPass(canvas, key.Text, 17, SKColors.White, alpha, 53 * fade);
            canvas.Restore();
        }
    }

    private void TextPass(SKCanvas canvas, string text, float baseline, SKColor color, float opacity, float blur)
    {
        if (opacity <= .001) return;
        using var mask = blur > .15f ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, blur) : null;
        _paint.MaskFilter = mask;
        _paint.Color = color.WithAlpha((byte)(255 * Unit(opacity)));
        _paint.Style = SKPaintStyle.Fill;
        canvas.DrawText(text, 0, baseline, SKTextAlign.Center, _font, _paint);
        _paint.MaskFilter = null;
    }

    private static float Spring(double seconds)
    {
        const double decay = 8 / .710, frequency = 13.37;
        double phase = frequency * seconds;
        return (float)(1 - Math.Exp(-decay * seconds) * (Math.Cos(phase) + decay / frequency * Math.Sin(phase)));
    }

    private readonly record struct IslandPose(float X, float Y, float ScaleX, float ScaleY, float Size, float Alpha)
    {
        public SKRect Bounds(float margin = 0) => new(
            X - (Size / 2 + margin) * ScaleX, Y - (34 + margin) * ScaleY,
            X + (Size / 2 + margin) * ScaleX, Y + (34 + margin) * ScaleY);
    }

    private static string Label(Chord k) => k.Count > 1 ? $"{k.Text}  ×{k.Count}" : k.Text;

    private IslandPose IslandAt(int i, double time, string position, float y, float scale, float width, ShortcutStyle style)
    {
        var key = _chords[i];
        double age = time - key.Time;
        float exit = Smooth((age - _hold) / .5);
        float reveal = Spring(time - key.Began) * (1 - exit);
        float Width(Chord k) => Math.Max(160, 103 + _font.MeasureText(Label(k)));
        // Superpose responses so a new chord can interrupt an expansion.
        float size = Width(key);
        double press = 0;
        for (int n = i; n >= 0 && _chords[n].Time >= key.Began && time - _chords[n].Time < 1.2; n--)
        {
            double t = time - _chords[n].Time;
            float last = n > 0 && _chords[n - 1].Time >= key.Began ? Width(_chords[n - 1]) : 160;
            size -= (Width(_chords[n]) - last) * (1 - Spring(t));
            press += 1.96 * Math.Exp(-7.04 * t) * Math.Sin(16.14 * t);
        }
        size = Math.Max(160, size);
        float squash = .257f * (float)Math.Tanh(press);
        scale = Math.Min(scale * 1.35f, width * .78f / size);
        float x = position switch { "left" => (38 + size / 2) * scale, "right" => width - (38 + size / 2) * scale, _ => width / 2 };
        float vertical = scale * reveal * (1 + squash);
        float lift = 12 * scale * (1 - reveal);
        if (position == "top" && style.IslandTopMargin is float top)
        {
            // Measure from the settled outer edge after fitting the label to the canvas.
            // Retain the spring motion, limiting overshoot only at the top of the frame.
            float halfHeight = style.IslandStroke ? 34.8f : 34;
            y = Math.Max(top + halfHeight * scale - lift, halfHeight * vertical);
        }
        else y -= lift;
        return new(x, y, scale * reveal * (1 - squash * .55f), vertical, size, Unit(reveal));
    }

    private SKSurface? _islandSurface;
    private readonly SKPaint _islandMix = new() { BlendMode = SKBlendMode.Plus };
    private static readonly SKSamplingOptions FastSampling = new(SKFilterMode.Nearest);

    private void DrawIsland(SKCanvas c, int i, double time, string position, float y, float scale, float width, ShortcutStyle style)
    {
        const double exposure = .030;
        var key = _chords[i];
        if (time >= key.Time + _hold + .5 + exposure) return;
        _font.Size = 36;
        IslandPose Pose(int index, double at) => IslandAt(index, at, position, y, scale, width, style);
        var current = Pose(i, time);
        double start = Math.Max(time - exposure, key.Began);
        int first = Math.Max(0, PointerMotion.LastAt(_chords, start, static k => k.Time));
        var past = Pose(first, start);
        var a = past.Bounds();
        var b = current.Bounds();
        float distance = Math.Max(Math.Max(Math.Abs(a.Left - b.Left), Math.Abs(a.Right - b.Right)),
            Math.Max(Math.Abs(a.Top - b.Top), Math.Abs(a.Bottom - b.Bottom)));
        if (style.SuppressMotionBlur || distance < .45f)
        {
            PaintIsland(c, i, time, current, style);
            return;
        }

        // Rasterize text, outline and shadow just once at the shutter midpoint.
        // Reproject that small surface along the exact edge trajectories.
        const float pad = 28;
        double mid = (start + time) / 2;
        int middle = PointerMotion.LastAt(_chords, mid, static k => k.Time);
        var center = Pose(middle, mid);
        bool fast = distance >= 8;
        float density = Math.Clamp(Math.Max(center.ScaleX, center.ScaleY) * c.TotalMatrix.ScaleX * (fast ? 1.25f : 1), .3f, 3f);
        density = Math.Min(density, 3072 / (center.Size + 2 * pad));
        float w = (center.Size + 2 * pad) * density, h = (68 + 2 * pad) * density;
        if (_islandSurface == null || _islandSurface.Canvas.DeviceClipBounds.Width < w ||
            _islandSurface.Canvas.DeviceClipBounds.Height < h)
        {
            _islandSurface?.Dispose();
            _islandSurface = SKSurface.Create(new SKImageInfo((int)Math.Ceiling(w / 256) * 256,
                (int)Math.Ceiling(h / 64) * 64, SKColorType.Bgra8888, SKAlphaType.Premul));
        }
        var raster = _islandSurface.Canvas;
        raster.Clear(SKColors.Transparent);
        PaintIsland(raster, middle, mid, new(w / 2, h / 2, density, density, center.Size, 1), style);
        using var texture = _islandSurface.Snapshot();
        var src = SKRect.Create(w, h);
        int count = Math.Clamp((int)MathF.Ceiling(distance * .7f), 3, 16);
        int saved = c.Save();
        c.ClipRect(SKRect.Union(past.Bounds(42), current.Bounds(42)));
        var layer = new SKCanvasSaveLayerRec { Flags = SKCanvasSaveLayerRecFlags.F16ColorType };
        c.SaveLayer(in layer);
        for (int n = 0, index = first; n < count; n++)
        {
            double at = start + (n + .5) / count * (time - start);
            while (index < i && _chords[index + 1].Time <= at) index++;
            var sample = Pose(index, at);
            _islandMix.ColorF = new SKColorF(1, 1, 1, sample.Alpha / count);
            var dst = sample.Bounds();
            dst.Inflate(pad * sample.ScaleX * sample.Size / center.Size, pad * sample.ScaleY);
            c.DrawImage(texture, src, dst, fast ? FastSampling : SceneGeometry.Linear, _islandMix);
        }
        c.RestoreToCount(saved);
    }

    private void PaintIsland(SKCanvas c, int i, double time, IslandPose pose, ShortcutStyle style)
    {
        if (pose.Alpha < .002f) return;
        var key = _chords[i];
        double age = time - key.Time;
        float size = pose.Size, alpha = pose.Alpha;
        c.Save();
        c.Translate(pose.X, pose.Y);
        c.Scale(pose.ScaleX, pose.ScaleY);
        var box = SKRect.Create(-size / 2, -34, size, 68);
        _paint.Style = SKPaintStyle.Fill;
        using var shadow = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 9);
        _paint.MaskFilter = shadow;
        _paint.Color = SKColors.Black.WithAlpha((byte)(86 * alpha));
        c.DrawRoundRect(box.Left, -28, size, 68, 34, 34, _paint);
        _paint.MaskFilter = null;
        _paint.Color = SKColors.Black.WithAlpha((byte)Math.Round(255 * alpha));
        c.DrawRoundRect(box, 34, 34, _paint);
        _paint.Style = SKPaintStyle.Stroke;
        if (style.IslandStroke)
        {
            _paint.Color = SceneGeometry.Color(style.IslandColor, new SKColor(57, 57, 60)).WithAlpha((byte)(255 * alpha));
            _paint.StrokeWidth = 1.6f;
            c.DrawRoundRect(box, 34, 34, _paint);
        }
        _paint.Color = SKColors.White.WithAlpha((byte)(209 * alpha));
        c.Save();
        c.Translate(box.Left + 26, -11);
        _paint.StrokeWidth = 2;
        c.DrawRoundRect(0, 0, 34, 22, 4, 4, _paint);
        _paint.Style = SKPaintStyle.Fill;
        for (int n = 0; n < 10; n++) c.DrawCircle(6 + n % 5 * 5.5f, 6 + n / 5 * 5, 1.4f, _paint);
        c.DrawRoundRect(9, 15, 16, 2.3f, 1, 1, _paint);
        c.Restore();
        c.ClipRect(new(box.Left + 66, -33, box.Right - 12, 33));
        c.Translate(20, 0);
        float blend = Smooth(age / .21);
        if (age < .21 && key.Began < key.Time)
            TextPass(c, Label(_chords[i - 1]), 12 - blend * 14, SKColors.White, (1 - blend) * alpha, blend * 9);
        TextPass(c, Label(key), 12 + (1 - blend) * 14, SKColors.White, blend * alpha, (1 - blend) * 9);
        c.Restore();
    }
}
