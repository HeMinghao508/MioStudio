using SkiaSharp;
using static System.MathF;
using static MioStudio.Rendering.SceneGeometry;

sealed class Studio : IDisposable
{
    public const int W = 1920, H = 1200;
    const string Ink = "#24252B", Gray = "#6C707D", Hint = "#92959F", Rule = "#DDDFE3", Field = "#F3F4F6", Purple = "#6850F4", White = "#FFFFFF";
    readonly SKImage ice = Ribbon.Render(false), fire = Ribbon.Render(true);
    readonly SKPaint brush = new() { IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
    readonly Dictionary<string, SKPath> paths = [];
    readonly SKTypeface[] faces = [
        SKTypeface.FromFamilyName("Segoe UI",SKFontStyle.Normal),
        SKTypeface.FromFamilyName("Segoe UI Semibold"),
        SKTypeface.FromFamilyName("Arial",SKFontStyle.Bold),
        SKTypeface.FromFamilyName("Consolas"),
        SKTypeface.FromFamilyName("Arial")
    ];
    readonly SKFont type = new() { Subpixel = true, LinearMetrics = true, Hinting = SKFontHinting.None };
    SKCanvas c = null!;
    void Paint(string color, float stroke = 0)
    {
        brush.Style = stroke > 0 ? SKPaintStyle.Stroke : SKPaintStyle.Fill;
        brush.StrokeWidth = stroke;
        brush.Color = SKColor.Parse(color);
    }
    void Label(string text, float x, float y, float size = 18, string color = Ink, int font = 0, float tracking = 0)
    {
        type.Typeface = faces[font]; type.Size = size;
        Paint(color);
        if (tracking == 0) c.DrawText(text, x, y, SKTextAlign.Left, type, brush);
        else foreach (char ch in text)
        {
            string s = ch.ToString();
            c.DrawText(s, x, y, SKTextAlign.Left, type, brush);
            x += type.MeasureText(s) + tracking;
        }
    }
    void Line(float x1, float y1, float x2, float y2, string color = Rule, float stroke = 1.3f)
    {
        Paint(color, stroke); c.DrawLine(x1, y1, x2, y2, brush);
    }
    void Rect(float x, float y, float w, float h, string color = White, float r = 0, float stroke = 0)
    {
        Paint(color, stroke);
        if (r == 0) c.DrawRect(x, y, w, h, brush);
        else c.DrawRoundRect(SKRect.Create(x, y, w, h), r, r, brush);
    }
    void Dot(float x, float y, float r, string color, float stroke = 0)
    {
        Paint(color, stroke); c.DrawCircle(x, y, r, brush);
    }
    void Icon(float x, float y, string svg, string color = Ink, float stroke = 1.9f, float scale = 1)
    {
        if (!paths.TryGetValue(svg, out var path)) paths[svg] = path = SKPath.ParseSvgPathData(svg);
        Paint(color, stroke);
        c.Save(); c.Translate(x, y); c.Scale(scale); c.DrawPath(path, brush); c.Restore();
    }
    void Star(float x, float y, float r, string color)
    {
        c.Save(); c.Translate(x, y);
        for (int i = 0; i < 6; i++) { Line(-r, 0, r, 0, color, r * .26f); c.RotateDegrees(30); }
        c.Restore();
    }
    const string Down = "M-5 -2 L0 3 L5 -2", plus = "M-7 0 H7 M0 -7 V7", hash = "M-9 -4 H9 M-9 4 H9 M-4 -9 V9 M4 -9 V9";
    const string cursor = "M-9 -10 L10 -2 L2 1 L-3 10 Z", pen = "M-10 -10 L6 -5 L6 4 L4 6 L-5 6 Z M-10 -10 L-1 -1 M0 1 A1 1 0 1 1 1 0 M1 9 L9 1",
      box = "M-8 -8 H8 V8 H-8 Z",
      txt = "M-8 -6 V-9 H8 V-6 M0 -9 V9 M-4 9 H4", picture = "M-9 -8 H9 V8 H-9 Z M-9 6 L-3 -1 L1 3 L4 0 L9 6 M3 -4 A1 1 0 1 0 5 -4",
      hand = "M-6 0 V-6 Q-4 -9 -3 -6 V-1 V-9 Q-1 -12 1 -9 V-1 V-7 Q3 -10 5 -7 V0 V-4 Q7 -6 8 -4 V3 Q8 11 1 11 Q-4 11 -6 7 L-11 0 Q-11 -4 -6 0 Z",
      eye = "M-10 0 Q0 -12 10 0 Q0 12 -10 0Z M-2.5 0 A2.5 2.5 0 1 0 2.5 0 A2.5 2.5 0 1 0 -2.5 0Z",
      group = "M-9 0 L0 -6 L9 0 L0 6Z M-9 4 L0 10 L9 4";
    void Toolbar()
    {
        Rect(0, 0, W, 84);
        Line(0, 84, W, 84);
        Star(43, 42, 16, Purple);
        Label("Forma", 72, 51, 27, Ink, 2, -1.25f);
        Line(180, 27, 180, 57);
        Label("Workspace", 204, 48, 19, Gray);
        Label("/", 317, 48, 19, Hint);
        Label("Flow 01", 343, 48, 19, Ink, 1);
        Icon(437, 42, Down, Gray);
        string[] tools = [cursor, hand, hash, box, pen, txt, picture];
        for (int i = 0; i < tools.Length; i++)
        {
            float x = 745 + i * 64;
            if (i == 0) Rect(x - 23, 19, 46, 46, Purple, 12);
            Icon(x, 42, tools[i], i == 0 ? White : Ink, i == 0 ? 0 : 1.65f, 1.18f);
        }
        Line(1532, 26, 1532, 58);
        Label("72%", 1559, 49, 18, Ink, 1);
        Icon(1619, 42, Down, Gray);
        Dot(1698, 42, 20, "#DBD4FF");
        Label("M", 1689, 49, 18, "#6249CF", 2);
        Rect(1742, 18, 150, 48, Ink, 12);
        Icon(1775, 42, "M0 3 V-9 M-5 -4 L0 -9 L5 -4 M-8 1 V8 H8 V1", White, 1.9f);
        Label("Share", 1800, 49, 19, White, 1);
    }
    void Left(bool selected)
    {
        Rect(0, 85, 268, H - 85);
        Line(268, 84, 268, H);
        Label("Layers", 26, 133, 19, Ink, 1);
        Label("Assets", 115, 133, 19, Gray);
        Icon(232, 126, plus, Gray);
        Line(0, 160, 268, 160);
        Line(26, 159, 81, 159, Ink, 3);
        Rect(17, 183, 232, 42, Field, 9);
        Dot(39, 202, 6.5f, Hint, 1.6f); Line(44, 207, 49, 212, Hint, 1.8f);
        Label("Search", 61, 210, 17, Hint);
        Icon(27, 266, Down, Gray, 1.6f, .84f);
        Icon(57, 266, hash, Ink, 1.8f, .97f);
        Label("Poster  01", 81, 272, 18, Ink, 1);
        string[] icons = [txt, group, picture, txt, box];
        string[] names = ["Flow", "Details", "Ribbon", "Credits", "Background"];
        Line(38, 296, 38, 503, Rule, 1.2f);
        for (int i = 0; i < icons.Length; i++)
        {
            int y = 320 + i * 50;
            bool active = selected && i == 2;
            if (active) Rect(15, y - 20, 238, 41, "#EFECFF", 8);
            if (i == 2)
            {
                Rect(57, y - 10, 20, 20, "#252236", 4);
                c.DrawImage(ice, SKRect.Create(55, y - 12, 24, 24), Linear);
            }
            else Icon(67, y, icons[i], Gray, 1.65f, .85f);
            Label(names[i], 91, y + 6, 17, active ? Purple : Ink, active ? 1 : 0);
            if (active) Icon(229, y, eye, Purple, 1.6f, .85f);
        }
        Line(16, 569, 252, 569);
        Label("Pages", 26, 612, 19, Ink, 1);
        Icon(232, 606, plus, Gray);
        Rect(17, 639, 233, 47, Field, 9);
        Icon(42, 662, "M-8 -8 H8 V8 H-8 Z M-3 -8 V8", Gray, 1.6f, .9f);
        Label("Artwork", 67, 668, 17, Ink, 1);
        Icon(225, 662, "M-6 0 L-2 4 L6 -5", Purple);
        Icon(42, 713, "M-8 -8 H8 V8 H-8 Z M-3 -8 V8", Hint, 1.6f, .9f);
        Label("References", 67, 719, 17, Gray);
        Line(0, 1126, 267, 1126);
        Icon(34, 1162, "M-8 0 A8 8 0 1 0 8 0 A8 8 0 1 0 -8 0 M-3 0 L-1 3 L4 -3", Gray);
        Label("All changes saved", 56, 1168, 16, Gray);
    }
    void Swatch(float x, float y, float w, float h, int palette, float radius)
    {
        string[][] colors = [["#4538F5", "#A786FF", "#5EE7FF"], ["#CF1146", "#FF6833", "#FFE08A"], ["#137063", "#62E4A6", "#EBFE80"], ["#5136C7", "#F074E6", "#FFBDAC"], ["#222126", "#7A7881", "#DCDEDE"]];
        var list = colors[palette].Select(SKColor.Parse).ToArray();
        using var grad = SKShader.CreateLinearGradient(new SKPoint(x, y), new SKPoint(x + w, y + h), list, SKShaderTileMode.Clamp);
        Paint(White);
        brush.Shader = grad; c.DrawRoundRect(SKRect.Create(x, y, w, h), radius, radius, brush); brush.Shader = null;
    }
    void Inspector(bool warm, float spin)
    {
        Rect(1620, 85, 300, H - 85); Line(1620, 84, 1620, H);
        Label("Design", 1646, 133, 19, Ink, 1);
        Label("Prototype", 1740, 133, 19, Gray);
        Icon(1880, 125, "M-9 -7 H9 V7 H-9 Z M2 -7 V7", Gray, 1.6f);
        Line(1620, 160, W, 160); Line(1645, 159, 1707, 159, Ink, 3);
        Label("Layout", 1646, 202, 19, Ink, 1);
        Icon(1882, 195, Down, Gray);
        for (int i = 0; i < 6; i++)
        {
            float x = 1661 + 43 * i;
            c.Save(); c.Translate(x, 246);
            if (i > 2) c.RotateDegrees(90);
            int align = i % 3;
            if (align == 2) c.Scale(-1, 1);
            if (align == 1)
            {
                Line(0, -11, 0, 11, Hint);
                Rect(-8, -7, 16, 5, Gray, 1); Rect(-5, 2, 10, 5, Gray, 1);
            }
            else
            {
                Line(-9, -11, -9, 11, Hint);
                Rect(-5, -7, 16, 5, Gray, 1); Rect(-5, 2, 10, 5, Gray, 1);
            }
            c.Restore();
        }
        for (int i = 0; i < 4; i++)
        {
            int x = 1646 + (i % 2) * 130, y = 282 + (i / 2) * 55;
            Rect(x, y, 119, 43, Field, 8);
            Label(new[] { "X", "Y", "W", "H" }[i], x + 13, y + 28, 16, Gray, 1);
            Label(new[] { "386", "86", "888", "780" }[i], x + 50, y + 28, 17, Ink);
        }
        Line(1620, 407, W, 407);
        Label("Appearance", 1646, 449, 19, Ink, 1);
        Icon(1882, 443, eye, Gray, 1.7f);
        Rect(1646, 477, 249, 43, Field, 8);
        Label("Normal", 1661, 504, 17, Ink);
        Icon(1779, 499, Down, Gray, 1.6f);
        Line(1804, 485, 1804, 511, "#D4D6DA");
        Label("100%", 1828, 505, 17, Ink);
        Label("Material", 1646, 575, 19, Ink, 1); Icon(1881, 568, plus, Gray);
        Swatch(1647, 600, 248, 75, warm ? 1 : 0, 9);
        for (int i = 0; i < 5; i++)
        {
            float x = 1667 + i * 52;
            Swatch(x - 17, 698, 34, 34, i, 17);
            if (i == (warm ? 1 : 0)) Dot(x, 715, 21, Purple, 2.5f);
        }
        Label("Rotation", 1646, 799, 17, Gray);
        Rect(1826, 771, 68, 40, Field, 8);
        Label($"{(int)(spin * 38)}°", 1845, 797, 17, Ink);
        Line(1651, 844, 1890, 844, "#E1E1E7", 6);
        float knob = 1714 + spin * 106;
        Line(1651, 844, knob, 844, Purple, 6);
        Dot(knob, 845, 11, "#DBDAE0");
        Dot(knob, 844, 9, White); Dot(knob, 844, 9, Purple, 2);
        Line(1620, 896, W, 896);
        Label("Effects", 1646, 940, 19, Ink, 1);
        Icon(1881, 932, plus, Gray);
        Line(1620, 974, W, 974);
        Label("Export", 1646, 1018, 19, Ink, 1);
        Icon(1881, 1010, plus, Gray);
    }
    void Poster(float thermal, float spin, bool selected)
    {
        c.Save();
        c.Translate(338, 166);
        using (var mask = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 18))
        {
            brush.MaskFilter = mask;
            Rect(0, 10, 1212, 904, "#40211D35");
            brush.MaskFilter = null;
        }
        c.ClipRect(SKRect.Create(1212, 904));
        Rect(0, 0, 1212, 904, "#101015");
        using (var grad = SKShader.CreateRadialGradient(new(830, 450), 735, [new SKColor(43, 38, 64), new SKColor(16, 16, 21)], SKShaderTileMode.Clamp))
        {
            brush.Shader = grad;
            Rect(0, 0, 1212, 904);
            brush.Shader = null;
        }
        c.Save(); c.Translate(839, 430); c.RotateDegrees(spin * 38 - 16);
        var dest = SKRect.Create(-610, -610, 1220, 1220);
        c.DrawImage(ice, dest, Linear);
        if (thermal > 0)
        {
            Paint(White); brush.Color = SKColors.White.WithAlpha((byte)(255 * thermal));
            c.DrawImage(fire, dest, Linear, brush);
        }
        c.Restore();
        Star(75, 78, 20, White);
        Label("MATERIAL STUDIES", 117, 85, 19, White, 2, 2.5f);
        Label("Flow", 35, 421, 224, White, 2, -18);
        Label("Digital sculpture", 56, 503, 30, White, 4, -.6f);
        Label("Light in motion", 56, 542, 30, White, 4, -.6f);
        for (int i = 0; i < 22; i++) { float x = 56 + i * 4.8f; Rect(x, 778, i % 5 == 0 ? 4 : 1.8f, 43, White); }
        Label("01 / 03", 55, 850, 18, White, 3, 2);
        Label("FORM", 246, 804, 19, White, 2, 1.7f);
        Label("SERIES", 246, 833, 19, White, 2, 1.7f);
        Icon(1128, 817, "M-24 24 L24 -24 H-16 M24 -24 V16", White, 4);
        c.Restore();
        Label("Poster 01", 338, 150, 16, Gray, 1);
        if (selected)
        {
            Rect(745, 203, 805, 824, "#7582FF", 0, 1.8f);
            foreach (float x in new[] { 745f, 1550f }) foreach (float y in new[] { 203f, 1027f })
            {
                Rect(x - 5, y - 5, 10, 10, White); Rect(x - 5, y - 5, 10, 10, Purple, 0, 2);
            }
        }
    }
    static float Ease(double v) { float t = (float)Math.Clamp(v, 0, 1); return t * t * (3 - 2 * t); }
    public void Draw(SKCanvas canvas, double t)
    {
        c = canvas;
        float thermal = Ease((t - 2.8) / .26) * (1 - Ease((t - 7.55) / .26));
        float spin = Ease((t - 4.65) / .96);
        bool selected = t >= 1.34 && t < 8.7;
        c.Clear(SKColor.Parse("#EDEEF2"));
        for (int y = 104; y < H; y += 24) for (int x = 280; x < 1620; x += 24) Dot(x, y, .95f, "#D2D3DA");
        Toolbar();
        Left(selected);
        Inspector(t >= 2.8 && t < 7.55, spin);
        Poster(thermal, spin, selected);
        Rect(849, 1112, 191, 52, White, 14);
        Icon(882, 1138, "M-6 0 H6", Gray);
        Label("72%", 926, 1144, 18, Ink, 1);
        Icon(1007, 1138, plus, Gray);
    }
    public void Dispose()
    {
        brush.Dispose(); type.Dispose();
        foreach (var face in faces) face.Dispose();
        foreach (var path in paths.Values) path.Dispose();
        ice.Dispose(); fire.Dispose();
    }
}
