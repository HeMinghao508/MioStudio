using MioStudio.Core;
using SkiaSharp;
using static MioStudio.Rendering.SceneGeometry;

namespace MioStudio.Rendering;

internal sealed partial class MarkPainter
{
    // Lighting is local to the ink. Position, timing, animation and camera
    // transforms never enter the key. Each preview/export worker owns its cache.
    private readonly record struct Outline(string Kind, float Width, float Height, float Size,
        bool Rounded, bool ReverseX, bool ReverseY, TypePainter.Block? Text);
    private readonly record struct LightKey(Outline Shape, SKColor Glow, byte Shadow, float Softness, float Distance);
    private sealed class Tile(SKImage image, float density)
    {
        internal readonly SKImage Image = image;
        internal readonly float Width = image.Width / density, Height = image.Height / density;
        internal int Bytes => Image.Width * Image.Height * 4;
        internal long Used;
    }

    private const int MaxTileBytes = 24 * 1024 * 1024;
    private static float Spread(float size) => Math.Clamp(size * .65f, 6, 18);
    // Preserve the original light direction (1 px across per 6 px of drop).
    private static SKPoint ShadowOffset(float distance) => new(distance / 6, distance);
    private readonly Dictionary<LightKey, Tile> _lights = [];
    private readonly SKPaint _tint = new();
    private int _bytes;
    private long _lightingFrame;
    private Masks? _editing;

    // Keep only the last outline's masks for live lighting adjustments.
    // Simultaneous identical outlines with different colors retain separate tiles.
    private sealed class Masks : IDisposable
    {
        internal readonly Outline Shape;
        private readonly SKBitmap _alpha;
        private readonly float _density, _nearSigma, _farSigma;
        private SKImage? _near, _far, _custom;
        private float _customSigma;

        internal Masks(MarkPainter painter, Outline shape, Annotation mark, TypePainter text)
        {
            Shape = shape;
            float pad = shape.Kind switch
            {
                "text" => 4 + shape.Size * .15f,
                "arrow" => 3.2f * shape.Size + 3,
                _ => shape.Size + 3
            };
            float w = shape.Width + 2 * pad, h = shape.Height + 2 * pad;
            _density = Math.Min(shape.Text == null ? .75f : .625f, Math.Min(768 / w, 432 / h));
            _alpha = new SKBitmap((int)Math.Ceiling(w * _density), (int)Math.Ceiling(h * _density),
                SKColorType.Alpha8, SKAlphaType.Premul);
            using (var c = new SKCanvas(_alpha))
            {
                c.Clear(SKColors.Transparent);
                c.Scale(_density);
                var box = SKRect.Create((_alpha.Width / _density - shape.Width) / 2,
                    (_alpha.Height / _density - shape.Height) / 2, shape.Width, shape.Height);
                painter.DrawInk(c, box, mark, shape.Text, text);
            }
            _alpha.SetImmutable();
            _farSigma = Spread(shape.Size);
            _nearSigma = shape.Text == null ? _farSigma * .35f : 6;
        }

        private SKImage Soften(float sigma)
        {
            if (sigma == 0) return SKImage.FromBitmap(_alpha);
            using var mask = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, sigma * _density);
            using var paint = new SKPaint { MaskFilter = mask };
            using var pixels = new SKBitmap();
            if (!_alpha.ExtractAlpha(pixels, paint)) throw new InvalidOperationException("Cannot prepare annotation lighting.");
            pixels.SetImmutable();
            return SKImage.FromBitmap(pixels);
        }

        private SKImage Mask(float sigma)
        {
            // Reuse either glow mask when possible. Only softness changes need
            // another blur; dragging distance just repositions the current mask.
            if (sigma == _farSigma) return _far ??= Soften(sigma);
            if (sigma == _nearSigma) return _near ??= Soften(sigma);
            if (_custom == null || sigma != _customSigma)
            {
                var next = Soften(sigma);
                _custom?.Dispose();
                _custom = next;
                _customSigma = sigma;
            }
            return _custom;
        }

        internal Tile Colorize(LightKey key, SKPaint tint)
        {
            var glow = key.Glow.Alpha > 0 ? Mask(_farSigma) : null;
            var shadow = key.Shadow > 0 ? Mask(key.Softness) : null;
            var offset = ShadowOffset(key.Distance * _density);
            // Both effects are centered on the ink. Keep the displaced penumbra
            // inside the tile even when it extends well past the glow.
            int w = Math.Max(glow?.Width ?? 0, (shadow?.Width ?? 0) + 2 * (int)MathF.Ceiling(offset.X)) + 2;
            int h = Math.Max(glow?.Height ?? 0, (shadow?.Height ?? 0) + 2 * (int)MathF.Ceiling(offset.Y)) + 2;
            using var tile = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
            tile.Canvas.Clear(SKColors.Transparent);
            void Stamp(SKImage mask, SKColor color, float x = 0, float y = 0)
            {
                tint.Color = color;
                tile.Canvas.DrawImage(mask, (w - mask.Width) * .5f + x, (h - mask.Height) * .5f + y, Linear, tint);
            }
            if (shadow != null) Stamp(shadow, SKColors.Black.WithAlpha(key.Shadow), offset.X, offset.Y);
            if (glow != null) { Stamp(glow, key.Glow); Stamp(Mask(_nearSigma), key.Glow); }
            return new(tile.Snapshot(), _density);
        }

        public void Dispose()
        {
            _custom?.Dispose();
            _near?.Dispose();
            _far?.Dispose();
            _alpha.Dispose();
        }
    }

    private bool Retain(LightKey key, Tile tile)
    {
        while (_bytes + tile.Bytes > MaxTileBytes || _lights.Count >= 128)
        {
            var oldest = _lights.MinBy(entry => entry.Value.Used);
            // A large group can exceed the budget. Keep the tiles still in use
            // instead of cycling the entire group through the cache each frame.
            if (oldest.Value.Used >= _lightingFrame - 1) return false;
            _lights.Remove(oldest.Key);
            _bytes -= oldest.Value.Bytes;
            oldest.Value.Image.Dispose();
        }
        _lights.Add(key, tile);
        _bytes += tile.Bytes;
        return true;
    }

    private void DrawLighting(SKCanvas canvas, SKRect box, Annotation mark, TypePainter.Block? label, TypePainter text)
    {
        // Round away subpixel cancellation when computing width from a translated box.
        static float Dimension(float value) => Math.Max(.0001f, MathF.Round(value * 64) / 64);
        var shape = new Outline(mark.Kind, label?.Width ?? Dimension(box.Width), label?.Height ?? Dimension(box.Height),
            label?.Size ?? _pen.StrokeWidth, mark.Rounded, mark.ReverseX, mark.ReverseY, label);
        byte glow = (byte)(255 * Math.Clamp(mark.Glow, 0, 1));
        byte shadow = (byte)(235 * Math.Clamp(mark.Shadow, 0, 1));
        if (glow == 0 && shadow == 0) return;
        var key = new LightKey(shape, glow == 0 ? SKColors.Transparent : _pen.Color.WithAlpha(glow),
            shadow, shadow == 0 ? 0 : mark.ShadowSoftness, shadow == 0 ? 0 : mark.ShadowDistance);
        bool retained = _lights.TryGetValue(key, out var tile);
        if (tile == null)
        {
            if (_editing?.Shape != shape)
            {
                var next = new Masks(this, shape, mark, text);
                _editing?.Dispose();
                _editing = next;
            }
            tile = _editing.Colorize(key, _tint);
            retained = Retain(key, tile);
        }
        tile.Used = _lightingFrame;
        using var transient = retained ? null : tile.Image;
        canvas.DrawImage(tile.Image, SKRect.Create(box.MidX - tile.Width / 2, box.MidY - tile.Height / 2,
            tile.Width, tile.Height), Linear);
    }

    private void DisposeLighting()
    {
        _editing?.Dispose();
        foreach (var light in _lights.Values) light.Image.Dispose();
        _lights.Clear();
        _tint.Dispose();
    }
}
