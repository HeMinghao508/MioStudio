using System.Runtime.InteropServices;
using MioStudio.Core;
using SkiaSharp;

namespace MioStudio.Rendering;

// The base is the resolved scene. Sampling raw video here would uncover blur
// regions, omit annotations and move the background outside the lens.
internal sealed class GlassLoupe(bool parallel = true) : IDisposable
{
    private readonly LoupeTrack track = new();
    private readonly LoupeExposure exposure = new();
    private readonly RowWorkers workers = new();
    private const int StripsPerBand = 12;
    private readonly SKRectI[] spans = new SKRectI[VideoRaster.MaxBands * StripsPerBand];
    private readonly List<(LoupePose Lens, SKPoint Motion, float Expansion)> visible = [];
    private SKBitmap? buffer;
    private SKCanvas? layer;
    private SKRuntimeEffect? glass, moving, cursor;
    private readonly SKPaint ink = new() { IsAntialias = true };

    // The flat field keeps text straight through the center. The last
    // quarter bends lines outward and turns the image slightly back on itself
    // at grazing incidence. Use the same inverse map on the cursor layer.
    private const string Optics = """
        uniform shader scene;
        uniform float2 center;
        uniform float radius;
        uniform float power;
        uniform float bend;
        uniform float2 lag;
        half4 main(float2 xy) {
            float2 d = xy - center;
            float r = length(d) / radius;
            float edge = clamp((r - 0.76) / 0.24, 0.0, 1.0);
            float r4 = r * r * r * r;
            float r10 = r4 * r4 * r * r;
            float curve = smoothstep(0.76, 0.88, r) * r10 * r10 * bend;
            float2 ray = d * power;
            float2 q = center + ray * (1.0 - 0.201 * curve) - lag;
            half4 color = scene.eval(q);
        """;
    private const string Dispersion = """
            float2 dispersion = ray * (0.021 * curve);
            color.r = scene.eval(q + dispersion).r;
            color.b = scene.eval(q - dispersion).b;
        """;
    private const string Finish = """
            float2 normal = d / radius;
            float light = 0.5 - dot(normal, float2(0.354, 0.354));
            float bevel = edge * edge * edge;
            float fresnel = bevel * bevel;
            float rim = smoothstep(0.994, 1.0, r);
            float specular = light * light * light * light;
            float warm = (1.0 - light) * (1.0 - light);
            float reflection = (0.11 * fresnel + 0.43 * rim) * specular;
            color.rgb *= 1.0 - (0.095 * bevel + 0.17 * fresnel) * amount;
            color.rgb += half3((reflection + 0.04 * rim
                         + float3(1.0, 0.79, 0.63) * warm * (0.07 * bevel + 0.29 * rim)) * amount);
            return color;
        }
        """;
    private const string Exposure = """
            float2 sweep = drift + d * expansion;
            // Accumulate light rather than averaging encoded black and white.
            float3 energy = color.rgb * color.rgb;
            for (int i = 1; i <= 6; ++i) {
                float2 tap = sweep * (float(i) / 6.0);
                float3 a = scene.eval(q - tap).rgb;
                float3 b = scene.eval(q + tap).rgb;
                energy += a * a + b * b;
            }
            color.rgb = half3(sqrt(energy / 13.0));
        """;

    private static SKRuntimeEffect Compile(string source) =>
        SKRuntimeEffect.CreateShader(source, out string errors) ?? throw new InvalidOperationException(errors);

    internal void Draw(SKCanvas canvas, SKBitmap output, SKBitmap? detail, Project p, ReadOnlySpan<Annotation> candidates,
        double time, EditedPointer pointer, CameraPose pose)
    {
        visible.Clear();
        int w = output.Width, h = output.Height;
        foreach (var a in candidates)
        {
            if (a.Kind != "loupe" || time < a.Start || time >= a.End) continue;
            LoupePose At(double t) => track.At(a, p, t, pointer, pose, w, h);
            var lens = At(time);
            if (lens.Amount <= 0 || lens.Radius < .5f || lens.Center.X + lens.Radius < 0 ||
                lens.Center.X - lens.Radius > w || lens.Center.Y + lens.Radius < 0 || lens.Center.Y - lens.Radius > h)
                continue;
            // Estimate a local exposure on the edit clock. Camera blur is
            // already baked into the input, so hold the camera pose fixed.
            double shutter = Math.Clamp(p.Camera.Blur, 0, CameraStyle.MaxBlur) / 120d;
            var before = shutter == 0 ? lens : At(time - shutter);
            float expansion = .5f / lens.Zoom - .5f / before.Zoom;
            float scale = .5f * (1 - 1 / before.Zoom);
            var delta = lens.Center - before.Center;
            // Half a shutter of lag keeps the image behind the moving glass.
            // The rim itself stays sharp and on the exact timeline position.
            visible.Add((lens, new(delta.X * scale, delta.Y * scale), expansion));
        }
        if (visible.Count == 0) return;

        if (buffer == null || buffer.Width != w || buffer.Height != h)
        {
            layer?.Dispose();
            buffer?.Dispose();
            buffer = new(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
            layer = new(buffer);
        }
        // A single worker-owned surface, reused for the isolated cursor below.
        // No external frame survives this synchronous copy.
        using (var source = SKImage.FromPixels(output.Info, output.GetPixels(), output.RowBytes))
            layer!.DrawImage(source, 0, 0);
        Paint(canvas, output);
        GC.KeepAlive(output);
        if (detail != null && visible.Count == 1)
            DrawDetail(canvas, detail, pose, w, h, p.Scene, candidates, time);
    }

    // When the preview downscales the source, avoid enlarging already
    // downsampled pixels a second time. Only the unwarped center is eligible.
    // Keep the actual composited layer for exposure, overlapping artwork,
    // protected areas, borders, and the refracting perimeter.
    private void DrawDetail(SKCanvas canvas, SKBitmap source, CameraPose pose, int w, int h,
        SceneStyle scene, ReadOnlySpan<Annotation> marks, double time)
    {
        var (lens, drift, expansion) = visible[0];
        var frame = pose.Frame;
        if (lens.Zoom <= 1 || drift.Length + Math.Abs(expansion) * lens.Radius > .25f ||
            source.Width * pose.Crop.Width <= frame.Width * w * pose.Scale) return;
        foreach (var a in marks)
            if (time >= a.Start && time < a.End && a.Kind is not ("loupe" or "spotlight" or "blur")) return;

        int save = canvas.Save();
        try
        {
            // Clip in output coordinates first and feather before the bevel.
            canvas.ClipRect(SKRect.Create(lens.Center.X - lens.Radius, lens.Center.Y - lens.Radius,
                lens.Radius * 2, lens.Radius * 2));
            canvas.Scale(lens.Zoom, lens.Zoom, lens.Center.X, lens.Center.Y);
            pose.Apply(canvas, w, h);
            float unit = Math.Min(w, h) / 1080f;
            float margin = 2 + unit * Math.Max(scene.Radius * SceneGeometry.CornerExtent,
                                                scene.Border ? scene.BorderWidth : 0);
            var bounds = new SKRect(frame.Left * w, frame.Top * h, frame.Right * w, frame.Bottom * h);
            var safe = SKRect.Inflate(bounds, -margin, -margin);
            if (safe.IsEmpty) return;
            canvas.ClipRect(safe);
            foreach (var mark in marks)
            {
                if (mark.Kind != "blur" || time < mark.Start || time >= mark.End) continue;
                var region = SKRect.Create((mark.X - mark.Width * .5f) * w, (mark.Y - mark.Height * .5f) * h,
                    mark.Width * w, mark.Height * h);
                canvas.ClipRect(SKRect.Inflate(region, 2, 2), SKClipOperation.Difference);
            }

            using var image = SKImage.FromPixels(source.Info, source.GetPixels(), source.RowBytes);
            var crop = pose.Crop.Pixels(image);
            float sx = bounds.Width / crop.Width, sy = bounds.Height / crop.Height;
            var placement = SKMatrix.CreateScaleTranslation(sx, sy, bounds.Left - crop.Left * sx, bounds.Top - crop.Top * sy);
            using var native = image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, SceneGeometry.Linear, placement);
            var center = pose.ToScene(new(lens.Center.X / w, lens.Center.Y / h));
            using var alpha = SKShader.CreateRadialGradient(new(center.X * w, center.Y * h),
                lens.Radius * .72f / (pose.Scale * lens.Zoom),
                [SKColors.Black.WithAlpha((byte)(255 * lens.Amount)), SKColors.Transparent], [.82f, 1], SKShaderTileMode.Clamp);
            using var patch = SKShader.CreateBlend(SKBlendMode.DstIn, native, alpha);
            using var paint = new SKPaint { Shader = patch };
            canvas.DrawPaint(paint);
        }
        finally { canvas.RestoreToCount(save); GC.KeepAlive(source); }
    }

    internal SKCanvas CursorLayer(SKCanvas output)
    {
        if (visible.Count == 0) return output;
        layer!.Clear(SKColors.Transparent);
        return layer;
    }

    internal void FinishCursor(SKCanvas canvas, SKBitmap output)
    {
        if (visible.Count == 0) return;
        if (!parallel || visible.Count != 1 || visible[0].Lens.Radius < 128)
        {
            Paint(canvas, output, SKRectI.Create(output.Width, output.Height));
            return;
        }
        // Measure the isolated layer, including click rings, shadows and trails.
        // Transparent pixels outside this rectangle contribute nothing.
        var pixels = MemoryMarshal.Cast<byte, uint>(buffer!.GetPixelSpan());
        int w = buffer.Width, h = buffer.Height, left = w, top = h, right = 0, bottom = 0;
        for (int y = 0; y < h; y++)
        {
            var row = pixels.Slice(y * (buffer.RowBytes / 4), w);
            int x = row.IndexOfAnyExcept(0u);
            if (x < 0) continue;
            left = Math.Min(left, x);
            right = Math.Max(right, row.LastIndexOfAnyExcept(0u) + 1);
            top = Math.Min(top, y);
            bottom = y + 1;
        }
        if (bottom > top) Paint(canvas, output, new SKRectI(left, top, right, bottom));
    }

    private bool DrawCursorPatch(SKCanvas canvas, SKRectI bounds, LoupePose lens, SKPoint lag, float power)
    {
        // Keep the full sampler when clamping can extend an edge texel.
        if (bounds.Left < 3 || bounds.Top < 3 ||
            bounds.Right > buffer!.Width - 3 || bounds.Bottom > buffer.Height - 3) return false;
        var origin = lens.Center - lag;
        float dx = Math.Max(origin.X - bounds.Left, bounds.Right - origin.X) + 2;
        float dy = Math.Max(origin.Y - bounds.Top, bounds.Bottom - origin.Y) + 2;
        // In the refracting annulus, r * (1 - .201 * curve) is above .65
        // even with 3 px of coverage beyond a 128 px radius. If all ink lies
        // inside .60, only the linear center can possibly see the cursor.
        float limit = .60f * lens.Radius * power;
        if (dx * dx + dy * dy > limit * limit) return false;
        var c = lens.Center;
        float x = dx / power, y = dy / power;
        canvas.DrawRect(new SKRect(MathF.Floor(c.X - x), MathF.Floor(c.Y - y),
            MathF.Ceiling(c.X + x), MathF.Ceiling(c.Y + y)), ink);
        return true;
    }

    private void DrawCircle(SKCanvas canvas, VideoRaster.Views? views, SKPoint center, float radius, SKPaint paint)
    {
        if (views == null || radius < 64)
        {
            canvas.DrawCircle(center, radius, paint);
            return;
        }
        var output = views.Target;
        int w = output.Width, h = output.Height;
        int top = Math.Clamp((int)MathF.Floor(center.Y - radius), 0, h);
        int bottom = Math.Clamp((int)MathF.Ceiling(center.Y + radius), 0, h);
        int count = Math.Min(Math.Min(Environment.ProcessorCount / 2, VideoRaster.MaxBands), (bottom - top) / 40);
        ThreadPool.GetAvailableThreads(out int available, out _);
        if (count < 2 || available < count)
        {
            canvas.DrawCircle(center, radius, paint);
            return;
        }
        // Clipping an antialiased circle into bands changes edge coverage.
        // Shade only inscribed, integer-aligned spans in parallel and leave
        // the entire outline to the original rasterizer in one pass.
        int strips = count * StripsPerBand;
        Array.Clear(spans, 0, strips);
        int Cut(int i) => top + (bottom - top) * i / strips;
        double inner = radius - 3;
        for (int i = 0; i < strips; i++)
        {
            int y = Cut(i), end = Cut(i + 1);
            double dy = Math.Max(center.Y - y, end - center.Y);
            if (dy >= inner) continue;
            double r = Math.Sqrt((inner - dy) * (inner + dy));
            int left = Math.Max(1, (int)Math.Ceiling(center.X - r));
            int right = Math.Min(w - 1, (int)Math.Floor(center.X + r));
            if (left < right) spans[i] = new(left, Math.Max(1, y), right, Math.Min(h - 1, end));
        }
        workers.Run(count, i =>
        {
            var band = views.Get(i).Canvas;
            for (int j = i; j < strips; j += count)
                if (!spans[j].IsEmpty) band.DrawRect(spans[j], paint);
        });
        output.NotifyPixelsChanged();
        using var interior = new SKRegion();
        interior.SetRects(spans.AsSpan(0, strips));
        int state = canvas.Save();
        try
        {
            canvas.ClipRegion(interior, SKClipOperation.Difference);
            canvas.DrawCircle(center, radius, paint);
        }
        finally { canvas.RestoreToCount(state); }
    }

    private void Paint(SKCanvas canvas, SKBitmap output, SKRectI? cursorBounds = null)
    {
        bool pointer = cursorBounds.HasValue;
        bool simple = parallel && visible.Count == 1 && !output.IsImmutable && canvas.TotalMatrix.IsIdentity &&
            canvas.IsClipRect && canvas.DeviceClipBounds == SKRectI.Create(output.Width, output.Height);
        using var views = simple ? new VideoRaster.Views(output) : null;
        using var image = SKImage.FromPixels(buffer!.Info, buffer.GetPixels(), buffer.RowBytes);
        using var source = image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, SceneGeometry.Linear);
        int save = canvas.Save();
        try
        {
            // Later layers win where circles overlap. Cutting out the lens
            // before drawing the unmagnified pointer prevents a second arrow.
            for (int i = visible.Count - 1; i >= 0; --i)
            {
                var (lens, drift, expansion) = visible[i];
                float travel = pointer ? 0 : drift.Length + Math.Abs(expansion) * lens.Radius;
                using var dense = travel > 6 ? exposure.Integrate(buffer, lens, drift, expansion) : null;
                bool blur = travel > .25f && dense == null;
                var program = pointer ? cursor ??= Compile(Optics + "return color; }")
                    : blur ? moving ??= Compile("uniform float amount; uniform float2 drift; uniform float expansion;" +
                        Optics + Dispersion + Exposure + Finish)
                    : glass ??= Compile("uniform float amount;" + Optics + Dispersion + Finish);
                var parameters = new SKRuntimeEffectUniforms(program)
                {
                    ["center"] = lens.Center, ["radius"] = lens.Radius,
                    ["power"] = 1 / lens.Zoom - expansion, ["bend"] = lens.Bend,
                    ["lag"] = drift
                };
                if (!pointer) parameters["amount"] = lens.Amount;
                if (blur)
                {
                    parameters["drift"] = drift;
                    parameters["expansion"] = expansion;
                }
                if (!pointer && lens.Shadow > 0) Shadow(canvas, views, lens, Math.Min(buffer.Width, buffer.Height));
                var children = new SKRuntimeEffectChildren(program) { ["scene"] = dense ?? source };
                using var shader = program.ToShader(parameters, children);
                ink.Shader = shader;
                if (!simple || cursorBounds is not { } bounds ||
                    !DrawCursorPatch(canvas, bounds, lens, drift, 1 / lens.Zoom - expansion))
                    DrawCircle(canvas, views, lens.Center, lens.Radius, ink);
                ink.Shader = null;
                if (i > 0 || pointer)
                {
                    using var circle = new SKPath();
                    circle.AddCircle(lens.Center.X, lens.Center.Y, lens.Radius);
                    canvas.ClipPath(circle, SKClipOperation.Difference, true);
                }
            }
            if (cursorBounds is { } region)
            {
                if (simple) canvas.ClipRect(region);
                canvas.DrawImage(image, 0, 0);
            }
        }
        finally { ink.Shader = null; canvas.RestoreToCount(save); }
    }

    private void Shadow(SKCanvas canvas, VideoRaster.Views? views, LoupePose lens, float unit)
    {
        // A broad, offset pool of shade scales with the lens. Cap its extent
        // for very large, partially off-screen circles.
        float radius = lens.Radius;
        float sigma = Math.Min(1.24f * radius, .46f * radius + .36f * unit);
        float peak = lens.Shadow * Math.Min(1, .78f * radius / sigma + .15f);
        var center = new SKPoint(lens.Center.X + radius * .26f, lens.Center.Y + radius * .30f);
        SKColor Shade(float alpha) => SKColors.Black.WithAlpha((byte)Math.Round(255 * peak * alpha));
        using var fade = SKShader.CreateRadialGradient(center, sigma * 3,
            [Shade(1), Shade(.882f), Shade(.607f), Shade(.325f), Shade(.135f), Shade(.044f), Shade(0)],
            [0, 1/6f, 2/6f, .5f, 4/6f, 5/6f, 1], SKShaderTileMode.Clamp);
        using var shade = new SKPaint { Shader = fade };
        DrawCircle(canvas, views, center, sigma * 3, shade);
    }

    public void Dispose()
    {
        exposure.Dispose();
        ink.Dispose();
        layer?.Dispose();
        buffer?.Dispose();
        cursor?.Dispose();
        moving?.Dispose();
        glass?.Dispose();
    }
}
