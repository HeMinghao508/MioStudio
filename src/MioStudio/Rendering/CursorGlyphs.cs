using SkiaSharp;

namespace MioStudio.Rendering;

// Glyphs are drawn in logical pixels around the interaction point (0,0).
// All families share the same coordinate system. Shadows are added by the atlas.
internal static class CursorGlyphs
{
    private static readonly SKColor Ink = new(9, 10, 12);
    private static readonly SKColor Paper = SKColors.White;
    private static readonly SKColor Navy = new(19, 28, 45);
    private static readonly SKColor Blue = new(48, 126, 254);

    private readonly record struct Theme(string Name)
    {
        public bool Round => Name is "tahoe" or "tahoe-inverted" or "dot";
        public bool Dot => Name == "dot";
        public bool Figma => Name == "figma";
        public bool Inverted => Name == "tahoe-inverted";
        public SKColor Fill => Dot || Inverted ? Paper : Name == "blue" ? Blue : Ink;
        public SKColor Edge => Dot ? Navy : Inverted ? Ink : Paper;
        public float Border => Dot ? 1.8f : Figma ? 1.65f : 1.45f;
    }

    internal static CursorSprite Create(CursorIcon icon, int density)
    {
        var theme = new Theme(CursorCatalog.Family(icon.Style));
        SKRect rect = icon.Shape switch
        {
            "arrow" when theme.Figma => new(-5, -6, 29, 31),
            "arrow" when !theme.Dot => new(-4, -5, 19, 29),
            "arrow" => new(-11, -11, 11, 11),
            "hand" => new(-13, -5, 20, 29),
            "up" => new(-15, -6, 15, 31),
            _ => new(-19, -19, 19, 19)
        };
        using var surface = SKSurface.Create(new SKImageInfo((int)rect.Width * density, (int)rect.Height * density));
        var c = surface.Canvas;
        c.Clear(SKColors.Transparent);
        c.Scale(density);
        c.Translate(-rect.Left, -rect.Top);
        using var paint = new SKPaint
        {
            IsAntialias = true,
            StrokeJoin = theme.Round ? SKStrokeJoin.Round : SKStrokeJoin.Miter,
            StrokeCap = theme.Round ? SKStrokeCap.Round : SKStrokeCap.Butt,
            StrokeMiter = 2.9f
        };
        switch (icon.Shape)
        {
            case "hand":
                Hand(c, paint, theme);
                break;
            case "text":
                Text(c, paint, theme);
                break;
            case "cross":
            case "sizeall":
            case "sizens":
            case "sizewe":
            case "sizenesw":
            case "sizenwse":
                Axes(c, paint, theme, icon.Shape);
                break;
            case "up":
                Silhouette(c, paint, theme.Round
                    ? "M0 0 Q.6 0 1.1 .7 L9 10.3 Q10 11.8 8 11.8 H3 V22 Q3 24 1 24 H-1 Q-3 24 -3 22 V11.8 H-8 Q-10 11.8 -9 10.3 L-1.1 .7 Q-.6 0 0 0 Z"
                    : theme.Figma ? "M0 0 L10 24 L0 19 L-10 24 Z" : "M0 0 L9 12 H2.8 V24 H-2.8 V12 H-9 Z", theme);
                break;
            default:
                var tip = Arrow(c, paint, theme);
                rect.Offset(-tip.X, -tip.Y);
                break;
        }
        return new(surface.Snapshot(), rect);
    }

    static SKPoint Silhouette(SKCanvas c, SKPaint paint, string data, Theme theme, bool palm = false, bool anchorTip = false)
    {
        using var path = SKPath.ParseSvgPathData(data);
        paint.Style = SKPaintStyle.StrokeAndFill;
        paint.StrokeWidth = theme.Border * 2;
        SKPoint tip = default;
        if (anchorTip)
        {
            // The classic arrow's outer miter is both the leftmost and the
            // topmost point. Measure it once, before shadow or magnification.
            using var outline = paint.GetFillPath(path);
            tip = outline.TightBounds.Location;
        }
        paint.Color = palm ? theme.Fill : theme.Edge;
        c.DrawPath(path, paint);
        paint.Color = palm ? theme.Edge : theme.Fill;
        paint.Style = SKPaintStyle.Fill;
        c.DrawPath(path, paint);
        return tip;
    }

    static SKPoint Arrow(SKCanvas c, SKPaint paint, Theme theme)
    {
        if (theme.Dot)
        {
            paint.Color = theme.Edge;
            c.DrawCircle(0, 0, 8.8f, paint);
            paint.Color = theme.Fill;
            c.DrawCircle(0, 0, 6.15f, paint);
            return default;
        }
        // The classic pointer has a straight leading edge and a mitred notch.
        // Tahoe has a taller, narrower shoulder with round terminals.
        var path = theme.Figma ? "M0 0 L20.2 14.2 L9.4 15.5 L4.5 22.5 Z" :
            theme.Round ? "M-.45 .95 Q-.45 -.8 .83 .44 L13.15 12.95 C14.17 13.98 13.67 15.09 12.35 15.09 H8.1 L10.99 21.5 Q11.61 22.93 10.22 23.57 L9.39 23.93 Q8.03 24.53 7.46 23.07 L4.65 16.75 L1.88 19.36 C.89 20.33 -.45 19.78 -.45 18.44 Z" :
            "M0 0 V18.9 L4.65 14.38 L8.73 24 L12.06 22.6 L8.11 12.98 H13.36 Z";
        return Silhouette(c, paint, path, theme, anchorTip: theme.Name == "macos");
    }

    static void Hand(SKCanvas c, SKPaint paint, Theme theme)
    {
        paint.StrokeJoin = SKStrokeJoin.Round;
        paint.StrokeCap = SKStrokeCap.Round;
        if (theme.Name is "macos" or "tahoe")
        {
            // The outside of the index fingertip touches (0,0). The three open
            // subpaths continue the outline into the gaps between fingers.
            using var hand = SKPath.ParseSvgPathData(
                "M-1.8 15.2 V2.55 C-1.8 .12 1.8 .12 1.8 2.55 V8.8 " +
                "C1.8 6.52 5.05 6.52 5.05 8.8 V10.1 " +
                "C5.05 7.86 8.32 7.86 8.32 10.1 V11.95 " +
                "C8.32 9.3 11.55 9.42 11.55 13.25 V16 " +
                "C11.55 21.62 8.5 24.85 4.2 24.85 C.25 24.85 -2.5 22.86 -4.02 19.13 " +
                "L-6.55 12.5 C-7.42 10.19 -4.35 9.04 -3.43 11.16 Z " +
                "M1.8 8.8 V11.25 M5.05 10.1 V11.8 M8.32 11.95 V12.4");
            paint.Color = Paper;
            c.DrawPath(hand, paint);
            paint.Style = SKPaintStyle.Stroke;
            paint.StrokeWidth = theme.Border;
            paint.Color = Ink;
            c.DrawPath(hand, paint);
            return;
        }
        var path = theme.Figma
            ? "M-2.1 14 V2 Q-2.1 -1.8 2.1 .35 L2.1 8 L5.9 8.2 L6.6 9.6 L10.3 9.9 L11 11.2 L14.6 11.8 V19 L12 24 H-.8 L-9.3 13 Q-8.9 9 -5.8 10.8 Z"
            : "M-2.15 14.25 L-5.5 11.25 C-8.02 9.23 -10.58 11.63 -8.77 14.27 L-4.67 20.32 Q-3 22.45 -.47 24 H10.88 C11.26 22.15 14.05 20.08 14.05 15.52 V12.15 Q13.73 9.23 10.28 10.26 Q9.31 7.05 6.11 8.52 Q4.65 6.21 2.08 7.53 V1.82 C2.08 -1.05 -2.15 -1.05 -2.15 1.82 Z";
        Silhouette(c, paint, path, theme, theme.Inverted);
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = theme.Round ? 1.06f : 1.25f;
        paint.Color = theme.Inverted ? theme.Fill : theme.Edge;
        using var fingers = SKPath.ParseSvgPathData(theme.Figma
            ? "M2.1 8 V12 M6.4 9.1 V12.4 M10.7 10.8 V13.7"
            : "M2.08 7.12 V10.45 M6.14 8.05 V11.45 M10.19 9.84 V12.58");
        c.DrawPath(fingers, paint);
        if (theme.Dot) c.DrawCircle(5, 17.8f, 2.7f, paint);
    }

    static void Text(SKCanvas c, SKPaint paint, Theme theme)
    {
        string beam = theme.Name switch
        {
            "dot" => "M0 -10 V10 M-4 -10 H4 M-4 10 H4",
            "figma" => "M-5 -11.5 H5 M0 -11.5 V11.5 M-5 11.5 H5",
            _ when theme.Round => "M-3.5 -11.2 Q0 -10.8 0 -7.4 Q0 -10.8 3.5 -11.2 M0 -7.4 V7.4 M-3.5 11.2 Q0 10.8 0 7.4 Q0 10.8 3.5 11.2",
            _ => "M-4.5 -11.7 H-3.3 Q0 -11.7 0 -8.2 Q0 -11.7 3.3 -11.7 H4.5 M0 -8.2 V8.2 M-4.5 11.7 H-3.3 Q0 11.7 0 8.2 Q0 11.7 3.3 11.7 H4.5"
        };
        Stroke(c, paint, beam, theme, theme.Round ? 1.95f : 2.2f);
        if (theme.Dot) Center(c, paint, theme);
    }

    static void Stroke(SKCanvas c, SKPaint paint, string data, Theme theme, float width)
    {
        using var path = SKPath.ParseSvgPathData(data);
        paint.Style = SKPaintStyle.Stroke;
        paint.Color = theme.Edge;
        paint.StrokeWidth = width + 2 * theme.Border;
        c.DrawPath(path, paint);
        paint.Color = theme.Fill;
        paint.StrokeWidth = width;
        c.DrawPath(path, paint);
    }

    static void Center(SKCanvas c, SKPaint paint, Theme theme)
    {
        paint.Style = SKPaintStyle.Fill;
        paint.Color = theme.Edge;
        c.DrawCircle(0, 0, 4.25f, paint);
        paint.Color = theme.Fill;
        c.DrawCircle(0, 0, 2.55f, paint);
    }

    static void Axes(SKCanvas c, SKPaint paint, Theme theme, string shape)
    {
        c.RotateDegrees(shape switch { "sizens" => 90, "sizenesw" => -45, "sizenwse" => 45, _ => 0 });
        if (shape == "cross")
            Stroke(c, paint, "M-12 0 H12 M0 -12 V12", theme, theme.Figma ? 1.65f : 2.1f);
        else if (shape == "sizeall")
            Stroke(c, paint, "M-11.4 0 H11.4 M0 -11.4 V11.4 M-8 -4 L-12 0 L-8 4 M8 -4 L12 0 L8 4 M-4 -8 L0 -12 L4 -8 M-4 8 L0 12 L4 8", theme, 2.2f);
        else if (theme.Round || theme.Figma)
            Stroke(c, paint, theme.Figma
                ? "M-11.4 0 H11.4 M-6 -6 L-12 0 L-6 6 M6 -6 L12 0 L6 6"
                : "M-11.6 0 H11.6 M-6.9 -4.7 L-11.6 0 L-6.9 4.7 M6.9 -4.7 L11.6 0 L6.9 4.7", theme, 2.65f);
        else Silhouette(c, paint, "M-12 0 L-6 -5.3 V-1.4 H6 V-5.3 L12 0 L6 5.3 V1.4 H-6 V5.3 Z", theme);
        if (theme.Dot) Center(c, paint, theme);
    }
}
