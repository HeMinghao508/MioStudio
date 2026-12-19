using System.Numerics;
using SkiaSharp;
using static System.MathF;
using V = System.Numerics.Vector3;

// Orthographic sweep of a metallic ribbon along a trefoil knot. Gouraud shading,
// a shallow elliptical cross section and a depth buffer give each fold a clear edge.
static class Ribbon
{
    const int Size = 1800;
    const int Steps = 1250;
    const int Sides = 220;
    const float R = Size / 8.6f;

    static V Center(float t) => new((Sin(t) + 2 * Sin(2 * t)), (Cos(t) - 2 * Cos(2 * t)) * .94f, -1.45f * Sin(3 * t));
    static V Position(float t, float a)
    {
        V p = Center(t);
        V tangent = V.Normalize(Center(t + .005f) - Center(t - .005f));
        V side = V.Normalize(V.Cross(tangent, V.UnitZ));
        V up = V.Cross(tangent, side);
        float roll = .6f + .72f * Sin(3 * t + .52f) + .35f * Sin(2 * t + 1.8f);
        V width = side * Cos(roll) + up * Sin(roll);
        V height = V.Cross(tangent, width);
        float thickness = .83f + .29f * Cos(t * 3 + .15f);
        V point = p + width * Cos(a) * thickness + height * Sin(a) * .27f;
        return V.Transform(point, Quaternion.CreateFromYawPitchRoll(.17f, .28f, .54f));
    }
    static V Col(string text)
    {
        var color = SKColor.Parse(text);
        return new V(color.Red, color.Green, color.Blue);
    }
    record struct Vertex(V P, V Color);
    static readonly V[] Cool = new string[] { "#200372", "#5227FF", "#7485FF", "#61DEFF", "#F3EAFF", "#FF9BE5", "#BE44FF", "#4012FE", "#0A1145" }.Select(Col).ToArray();
    static readonly V[] Warm = new string[] { "#4A0013", "#E0073A", "#FF5231", "#FFA538", "#FFFAAB", "#FF8B75", "#FB2C97", "#BD0839", "#4D0615" }.Select(Col).ToArray();
    static V Tone(V[] ramp, float u)
    {
        float index = Math.Clamp(u, 0, 1) * (ramp.Length - 1);
        int i = Math.Min(ramp.Length - 2, (int)index);
        return V.Lerp(ramp[i], ramp[i + 1], index - i);
    }
    static Vertex Sample(int i, int j, V[] ramp)
    {
        float t = i * Tau / Steps, a = j * Tau / Sides;
        var p = Position(t, a);
        var along = Position(t + .002f, a) - Position(t - .002f, a);
        var normal = V.Normalize(V.Cross(along, Position(t, a + .004f) - Position(t, a - .004f)));
        if (normal.Z < 0) normal = -normal;
        var q = V.Reflect(-V.UnitZ, normal);
        float u = .35f + .23f * Sin(1.86f * p.X + .3f * p.Y + .5f) - .1f * p.Z - q.Y * .13f + q.X * .19f;
        float d = .71f + .22f * normal.Z + .07f * normal.X - .09f * normal.Y;
        float light = .86f + .12f * p.Z;
        V color = Tone(ramp, u) * d * Math.Clamp(light, .25f, 1);
        color += new V(98, 99, 115) * Pow(Abs(Cos(q.X * 4.6f + q.Y * 2.2f + .25f)), 22) * (.45f + .55f * normal.Z);
        color += new V(148, 145, 164) * Pow(1 - normal.Z, 3);
        color += new V(110, 114, 125) * Pow(Abs(Sin(.75f * q.X + 1.7f * q.Y - .37f)), 72);
        color *= .96f + .04f * Cos(69 * a + 2 * t) + .015f * Sin(22 * a - 8 * t);
        return new(new V(Size * .5f + R * p.X, Size * .5f + R * p.Y, p.Z), color);
    }
    public static SKImage Render(bool warm)
    {
        var data = new Vertex[Steps * Sides];
        var colors = new SKColor[Size * Size];
        var depth = new float[Size * Size];
        Array.Fill(depth, float.MinValue);
        Parallel.For(0, Steps, i =>
        {
            for (int j = 0; j < Sides; j++) data[i * Sides + j] = Sample(i, j, warm ? Warm : Cool);
        });
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void Triangle(in Vertex a, in Vertex b, in Vertex c)
        {
            V x = b.P - a.P, y = c.P - a.P;
            float det = x.X * y.Y - y.X * x.Y;
            if (Abs(det) < 1e-7f) return;
            float inv = 1 / det;
            int xmin = Math.Max(0, (int)Min(a.P.X, Min(b.P.X, c.P.X)));
            int ymin = Math.Max(0, (int)Min(a.P.Y, Min(b.P.Y, c.P.Y)));
            int xmax = Math.Min(Size - 1, (int)Max(a.P.X, Max(b.P.X, c.P.X)));
            int ymax = Math.Min(Size - 1, (int)Max(a.P.Y, Max(b.P.Y, c.P.Y)));
            for (int py = ymin; py <= ymax; py++)
                for (int px = xmin; px <= xmax; px++)
                {
                    float u = px - a.P.X, v = py - a.P.Y;
                    float s = (y.Y * u - y.X * v) * inv;
                    float t = (x.X * v - x.Y * u) * inv;
                    if (s < -.00005f || t < -.00005f || s + t > 1.00005f) continue;
                    float z = a.P.Z + x.Z * s + y.Z * t;
                    int idx = py * Size + px;
                    if (z <= depth[idx]) continue;
                    depth[idx] = z;
                    V color = V.Clamp(a.Color * (1 - s - t) + b.Color * s + c.Color * t, V.Zero, new V(255));
                    colors[idx] = new SKColor((byte)color.X, (byte)color.Y, (byte)color.Z);
                }
        }
        for (int i = 0; i < Steps; i++) for (int j = 0; j < Sides; j++)
        {
            int k = (i + 1) % Steps, l = (j + 1) % Sides;
            var a = data[i * Sides + j]; var b = data[i * Sides + l]; var c = data[k * Sides + j]; var d = data[k * Sides + l];
            Triangle(a, b, c); Triangle(b, c, d);
        }
        using var bitmap = new SKBitmap(Size, Size, SKColorType.Bgra8888, SKAlphaType.Premul);
        colors.AsSpan().CopyTo(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, SKColor>(bitmap.GetPixelSpan()));
        bitmap.SetImmutable();
        return SKImage.FromBitmap(bitmap);
    }
}
