using System.Diagnostics;
using System.Security.Cryptography;
using MioStudio.Core;
using MioStudio.Rendering;
using SkiaSharp;

if (args.Contains("--gpu"))
{
    GpuTests.Run();
    return;
}
if (args.Contains("--layer-benchmark"))
{
    LayerBenchmark.Run();
    return;
}
if (args.Contains("--motion-benchmark"))
{
    MotionBenchmark.Run();
    return;
}
GlassLoupeTests.Run();
if (args.Contains("--loupe")) return;
LayerTests.Run();
if (args.Contains("--indexed-layers")) return;
WordSlideTests.Run();
if (args.Contains("--word-slide")) return;
ShutterTests.Run();
if (args.Contains("--shutter-only")) return;
VideoRasterTests.Run(args.Contains("--raster-only"));
if (args.Contains("--raster-only")) return;

static void Check(bool ok, string message)
{
    if (!ok) throw new InvalidOperationException(message);
}

var project = new Project
{
    Source = "generated",
    Width = 1920,
    Height = 1080,
    SourceDuration = 8,
    Fps = 60,
    Clips = [new(0, 8)],
    Pointer = new(
        Enumerable.Range(0, 8 * 120).Select(i =>
            new PointerSample(i / 120d, i / 960f, .5f, i == 240 ? "hand" : "arrow", i is > 340 and < 390)).ToArray(),
        [new(.6, .08f, .5f), new(2.014, .35f, .6f), new(2.036, .42f, .51f), new(4.008, .5f, .51f)],
        [new(2.04, "Ctrl + Shift + K")])
};
foreach (var click in project.Pointer.Clicks)
{
    var p = PointerMotion.Position(project.Pointer, click.Time, 1);
    Check(p == PointerMotion.Position(project.Pointer with { Clicks=[] },click.Time,1), "Click warped position");
}
Check(new CursorShapes().At(project.Pointer, project.Cursor, project.Clips[0], 2)?.Shape == "arrow", "Transient shape was visible");
Check(Math.Abs(PointerMotion.Position(project.Pointer, 1.008, 1).X - 1.008 / 8) < .00001, "Constant-velocity lag");
Check(Near(PointerMotion.Position(project.Pointer, 3, 1), new SKPoint(.375f, .5f)), "Linear drag changed velocity");
var cut = project with { Clips = [new(2, 3, 2), new(5, 7)] };
var suggested = Camera.Suggest(cut);
Check(suggested.Length == 1 && suggested[0].Start == 0 && Math.Abs(suggested[0].End - cut.Duration) < 1e-5,
    "Automatic zoom did not follow the edited time map");
Check(Camera.Suggest(cut with { Pointer = PointerTrack.Empty }).Length == 0, "Spurious zoom on import");
var joined = project with
{
    Zooms = [new(.25, 2, 1.6f, 0, 1, false), new(2.2, 4, 2, 1, 0, false)],
    Scene = new SceneStyle { CropLeft = .1f, CropTop = .2f, CropRight = .13f, CropBottom = .07f }
};
var camera = new Camera();
static bool Near(SKPoint a, SKPoint b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) < .00001;
for (int i = 0; i < 300; i++)
{
    var t = i / 60d;
    var pose = camera.At(joined, t, 960, 540);
    var low = pose.ToScene(default);
    var high = pose.ToScene(new(1, 1));
    Check(low.X >= -.00001 && low.Y >= -.00001 && high.X <= 1.00001 && high.Y <= 1.00001,
        "Camera exposed the area beyond the canvas");
    if (t >= joined.Zooms[0].Start + joined.Zooms[0].Timing.In && t <= 3.4)
        Check(pose.Scale >= 1.599f, $"Unwanted zoom out between neighbors at {t}, {pose.Scale}");
    var point = new SKPoint(.34f, .73f);
    Check(Near(point, pose.ToScene(pose.ToScreen(point))), "Annotation hit test drifted");
    Check(Near(point, pose.ToSource(pose.ToScreen(pose.Frame.Map(pose.Crop, point)))), "Source focus drifted");
}
var reversal = project with
{
    Zooms = [new(0, 5, 4)],
    Pointer = new([new(0, .07f, .08f), new(.998, .07f, .08f), new(1, .95f, .93f), new(1.002, .1f, .15f)],
        [new(1, .95f, .93f)], [])
};
var fast = camera.At(reversal, 1, 960, 540);
Check(SKRect.Create(1, 1).Contains(fast.ToScreen(fast.Frame.Map(fast.Crop, new(.95f, .93f)))),
    "A rapid click disappeared outside a tracked 4x zoom");
var held = project with
{
    Zooms = [new(0, 6, 2)],
    Pointer = new([new(0, .5f, .5f), new(1, .61f, .41f), new(1.4, .39f, .53f),
        new(1.8, .5f, .5f), new(3, .91f, .5f), new(4, .89f, .5f), new(5.8, .04f, .3f)], [], [])
};
var fixedLens = held with { Pointer = PointerTrack.Empty };
var locked = camera.At(fixedLens, 4, 960, 540);
var earlier = camera.At(held, 1, 960, 540);
// During entry, compare against the same magnification envelope without input.
foreach (double t in new[] { 1, 1.28, 1.87 })
    Check(camera.At(held, t, 960, 540) == camera.At(fixedLens, t, 960, 540),
    "Camera wandered within the safe zone");
var invisible = held with { Pointer = new([new(0,.99f,.02f,"hidden"),new(2,.02f,.97f,"hidden")],[],[]) };
Check(camera.At(invisible, 4, 960, 540)==locked, "Camera followed hidden cursor positions");
var pushed = camera.At(held, 4, 960, 540);
Check(pushed.Offset.X < locked.Offset.X && pushed.Offset.Y == locked.Offset.Y, "Wrong follow axis");
Check(camera.At(held, 1, 960, 540) == earlier, "Backward seeking changed the camera");
var tight = held with { Camera = new(SafeArea: .36f) };
Check(camera.At(tight, 1.25, 960, 540) != camera.At(fixedLens, 1.25, 960, 540), "Safe area change did not invalidate focus path");
var nested = held with { Zooms = [new(0, 6, 2, Follow: false), new(2, 4, 3, Follow: false)] };
Check(Math.Abs(camera.At(nested, 3, 960, 540).Scale - 3) < .01 && Math.Abs(camera.At(nested, 5, 960, 540).Scale - 2) < .01,
    "Nested manual camera did not return to base shot");
var dragged = project with
{
    Pointer = new([new(1, .2f, .4f, Down: true), new(3, .7f, .4f, Down: true), new(3.1, .71f, .4f)],
        [new(1, .2f, .4f)], [])
};
Check(Camera.Suggest(dragged).Single().End > 3.1, "Camera exited before the end of the drag");
Check(Camera.Suggest(dragged).Single() == Camera.Suggest(dragged with { Clips = [new(0, 2), new(2, 8)] }).Single(),
    "A plain split truncated a drag suggestion");
var compressed = project with
{
    Pointer = new([new(0, .93f, .86f), new(8, .93f, .86f)], [], []),
    Zooms = [new(1, 4, 2)]
};
var steady = camera.At(compressed, 2, 960, 540);
Check(steady.Offset.X < -.7f && steady.Offset.Y < -.7f, "Stationary cursor was outside the shot");
var sweep = project with
{
    Pointer = new(Enumerable.Range(0, 121).Select(i => new PointerSample(1 + i / 120d, i / 120f, .5f)).ToArray(), [], []),
    Zooms = [new(0, 5, 4, 0, .5f)]
};
float previousX = 0;
for (int i = 0; i < 240; i++)
{
    float x = camera.At(sweep, .5 + i / 120d, 960, 540).Offset.X;
    if (i > 0) Check(x <= previousX + .0001 && Math.Abs(x - previousX) < .075, "Sweeping pan stopped or jumped");
    previousX = x;
}

using var source = new SKBitmap(1920, 1080, SKColorType.Bgra8888, SKAlphaType.Opaque);
using (var brush = new SKPaint { Color = new SKColor(78, 83, 89), StrokeWidth = 2 })
using (var src = new SKCanvas(source))
{
    src.Clear(new SKColor(45, 48, 54));
    for (int x = 0; x < source.Width; x += 60) src.DrawLine(x, 0, x, source.Height, brush);
    for (int y = 0; y < source.Height; y += 60) src.DrawLine(0, y, source.Width, y, brush);
}
var scene = joined with
{
    Captions = [new(2, 3, "第一行文字 · Second line\n可变速剪辑  —  MioStudio")],
    Annotations =
    [
        new(1, 4, "text", "MioStudio", .49f, .24f),
        new(1, 4, "blur", X: .25f, Y: .3f),
        new(1, 4, "magnify", X: .72f, Y: .48f),
        new(1, 4, "arrow", X: .5f, Width: .16f, Size: 8),
        new(1, 4, "dashed", X: .25f, Y: .3f, Size: 5)
    ]
};
using var renderer = new SceneRenderer();
using var output = new SKBitmap(960, 540, SKColorType.Bgra8888, SKAlphaType.Premul);
using var canvas = new SKCanvas(output);
string Render(Project p, double time, bool preview = false)
{
    canvas.Clear(SKColors.Transparent);
    renderer.Draw(canvas, source, output, p, time, preview);
    Check(canvas.SaveCount == 1, "Unbalanced canvas stack");
    var data = output.GetPixelSpan();
    for (int i = 3; i < data.Length; i += 4) Check(data[i] == 255, "Transparent seam in output");
    return Convert.ToHexString(SHA256.HashData(data));
}
var first = Render(scene, 2.37, preview: true);
_ = Render(scene, 5);
Check(first == Render(scene, 2.37), "Preview differs from exported pixels after seeking");
var clear = scene with { Camera = new(Blur: 0) };
Check(first != Render(clear, 2.37), "No camera exposure across a combined pan and zoom");
Check(Render(sweep, 1.5) != Render(sweep with { Camera = new(Blur: 0) }, 1.5), "No directional exposure during a pure pan");
// A connected pan can overlap the end of the preceding entrance.
var heldShot = scene with { Zooms = [joined.Zooms[0] with { End = 6 }] };
const double plateau = 2;
Check(Render(heldShot, plateau) == Render(heldShot with { Camera = clear.Camera }, plateau), "Static camera softened the source");
Check(Render(scene, .52) != Render(clear, .52), "No radial camera exposure while zooming");
var longExposure = scene with { Camera = new(Blur: CameraStyle.MaxBlur) };
Check(Render(longExposure, .52) != Render(scene, .52), "Camera exposure still capped at 2x");
Check(Render(heldShot with { Camera = longExposure.Camera }, plateau) ==
    Render(heldShot with { Camera = clear.Camera }, plateau), "Long shutter blurred a stationary shot");
Check(Render(longExposure, .52) == Render(longExposure with { Camera = new(Blur: 10) }, .52), "Missing exposure limit");
using (var exported = new SKBitmap(output.Width, output.Height, SKColorType.Bgra8888, SKAlphaType.Opaque))
using (var encodedCanvas = new SKCanvas(exported))
using (var independent = new SceneRenderer())
{
    foreach (double t in new[] { 2.37, 1.94, .52, .46, .25, 2.37 })
    {
        _ = Render(scene, t, preview: true);
        independent.Draw(encodedCanvas, source, exported, scene, t);
        Check(output.GetPixelSpan().SequenceEqual(exported.GetPixelSpan()), $"Preview / opaque export differ at {t}");
    }
    _ = Render(longExposure, .52, preview: true);
    independent.Draw(encodedCanvas, source, exported, longExposure, .52);
    Check(output.GetPixelSpan().SequenceEqual(exported.GetPixelSpan()), "5x camera blur differs in opaque export");
    var adjustments = new CameraTuning(true, 1.4, .6, .7f, .3f, 1.8, -.55f) { Spring = new(1.25, 160, 11) };
    var configured = scene with { Camera = scene.Camera with { Tuning = adjustments } };
    var disabled = scene with { Camera = scene.Camera with { Tuning = adjustments with { Enabled = false } } };
    Check(Render(configured, .52) != Render(scene, .52), "Motion controls did not change the camera");
    foreach (double stamp in new[] { 2.37, .52, 1.94, .52, 2.37 })
    {
        Check(Render(disabled, stamp) == Render(scene, stamp), "An inactive override changed the frame");
        independent.Draw(encodedCanvas, source, exported, configured, stamp);
        Render(configured, stamp, preview: true);
        Check(exported.GetPixelSpan().SequenceEqual(output.GetPixelSpan()), $"Camera settings mismatch at {stamp}");
    }
    Console.WriteLine("PASS Active and dormant settings on independent preview and export workers");
    // Keep the source frame fixed so differences can only come from the
    // camera. The middle lens is much shorter than either neighboring move.
    foreach (var mode in MotionProfile.Presets)
    {
        var rapid = (project with
        {
            Pointer = PointerTrack.Empty,
            Zooms = [new(0, 3, 2, .28f, .5f, false), new(3.02, 3.13, 2, .5f, .5f, false),
                new(3.15, 5, 2.5f, .72f, .5f, false)]
        }).WithMotion(mode);
        var unblurred = rapid with { Camera = rapid.Camera with { Blur = 0 } };
        string? last = null;
        foreach (int f in new[] { 180, 181, 182, 183, 184, 185, 186, 187, 188, 189, 183, 180 })
        {
            double t = f / 60d;
            string pixels = Render(rapid, t, preview: true);
            independent.Draw(encodedCanvas, source, exported, rapid, t);
            Check(output.GetPixelSpan().SequenceEqual(exported.GetPixelSpan()), $"Connected zoom export differs at {t}");
            Check(pixels != last && pixels != Render(unblurred, t), $"Frozen or missing exposure for {mode} at {t}");
            last = pixels;
        }
    }
    Console.WriteLine("PASS short zoom handoffs, blur continuity, seeking and independent export");
    var slide = scene with { CaptionStyle = new() { WordSlide = true }, Captions = [new(0, 1, "光标"), new(1, 2, "MioStudio")] };
    foreach (double t in new[] { .6, .988, 1, 1.027, 1.06, 1.23, 1.95, .988 })
    {
        _ = Render(slide, t, preview: true);
        independent.Draw(encodedCanvas, source, exported, slide, t);
        Check(output.GetPixelSpan().SequenceEqual(exported.GetPixelSpan()), $"Word slide preview/export differ at {t}");
    }
}
var tracking = scene with { Zooms = [new(.25, 4)] };
var split = tracking with { Clips = [new(0, 2.08), new(2.08, 8)] };
Check(Render(tracking, 2.1) == Render(split, 2.1), "A non-destructive split interrupted cursor or camera effects");
var splitLens = tracking with { Zooms = [new(.25, 2.08), new(2.08, 4)] };
foreach (double t in new[] { .45, 2.065, 2.08, 2.14, 3.9 })
    Check(Render(tracking, t) == Render(splitLens, t), "Splitting a zoom restarted the auto tracker");
Check(first != Render(scene with { CaptionStyle = new(Size: 60, Color: "#00FF66") }, 2.37),
    "Caption style edit was hidden by stale cache");
Check(first != Render(scene with { Annotations = [] }, 2.37), "Marks missing");
string imagePath = Path.Combine(AppContext.BaseDirectory, "test-background.png");
using (var image = new SKBitmap(80, 100))
{
    image.Erase(SKColors.Teal);
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    File.WriteAllBytes(imagePath, data.ToArray());
}
Check(project.Scene.Background == "wallpaper", "New projects open with an image background");
var papers = new HashSet<string>();
foreach (var paper in Wallpaper.All)
{
    using var thumb = paper.Open(thumbnail: true);
    Check(thumb.Length > 0, "Missing thumbnail " + paper.Key);
    var sample = project with { Scene = project.Scene with { Wallpaper = paper.Key } };
    var preview = Render(sample, .2, preview: true);
    Check(papers.Add(preview) && preview == Render(sample, .2), "Missing or inconsistent image " + paper.Key);
}
foreach (var background in new[] { "solid", "blur", "image", "gradient" })
{
    // The camera anticipates a lens before its timeline start. Test artwork
    // with the entire canvas visible, including the top-left corner.
    var unzoomed = scene with { Zooms = [] };
    var alternate = unzoomed with { Scene = scene.Scene with { Background = background, ImagePath = imagePath } };
    var baseline = Render(unzoomed, .2);
    var other = Render(alternate, .2);
    Check(baseline != other, $"Missing {background} background");
    Check(other == Render(alternate, .2), $"{background} depends on previous frame");
    if (background == "image") Check(output.GetPixel(0, 0) == SKColors.Teal, "Image background was not loaded");
}
var plain = project with { Scene = new SceneStyle { Padding = 0, Radius = 0 }, Pointer = PointerTrack.Empty };
_ = Render(plain, .4);
Check(SceneRenderer.GetFrameRect(960, 540, plain) == SKRect.Create(960, 540), "Full bleed layout");
Check(output.GetPixel(8, 8) == source.GetPixel(16, 16), "Loss of source color");
// A centered 2x camera sends (.4375, .4) to (360, 162) on this 960x540 output.
// The white tip, not the inner black fill, should stay there through a press.
var tipScene = plain with
{
    Zooms = [new(0, 5, 2, Follow: false)],
    Pointer = new([new(0, .4375f, .4f), new(2, .4375f, .4f, Down: true),
        new(2.15, .4375f, .4f), new(4, .4375f, .4f)], [new(2, .4375f, .4f)], []),
    Cursor = new() { Style = "macos", Size = 10, Blur = 2, Shadow = true }
};
foreach (double at in new[] { 1.9, 2.04, 2.23, 2.6 })
{
    Check(Render(tipScene, at, true) == Render(tipScene, at), "Arrow differs between preview and export");
    var tipBytes = output.GetPixelSpan();
    // Read the green channel to exclude alpha and the dark shadow.
    int tipX = -1, tipY = -1;
    for (int y = 0; y < output.Height && tipX < 0; y++)
    for (int x = 0; x < output.Width; x++)
        if (tipBytes[y * output.RowBytes + x * 4 + 1] > 130)
        {
            tipX = x;
            tipY = y;
            break;
        }
    Check(Math.Abs(tipX - 360) <= 1 && Math.Abs(tipY - 162) <= 1,
        $"10x macOS tip moved on zoomed frame at {at}: ({tipX}, {tipY})");
}
var cropped = plain with
{
    Scene = plain.Scene with { CropLeft = .375f, CropRight = .125f, Background = "solid", Color = "#008080", Shadow = 0 }
};
Check(SceneRenderer.GetFrameRect(960, 540, cropped) == SKRect.Create(240, 0, 480, 540),
    "Cropped content must fit in the center of the unchanged canvas without stretching");
var croppedFrame = Render(cropped, .4, preview: true);
Check(output.GetPixel(8, 8) == SKColors.Teal && output.GetPixel(951, 8) == SKColors.Teal &&
    output.GetPixel(248, 8) == source.GetPixel(736, 16), "Crop lost the background or sampled the wrong region");
Check(Near(camera.At(cropped, .4, 960, 540).ToSource(new(.5f, .5f)), new(.625f, .5f)),
    "The pointer and lens must map to the visible source rectangle");
Check(Render(cropped, .4) == croppedFrame, "Preview and export use different source crops");
var cornerCrop = cropped with { Scene = cropped.Scene with { CropTop = .75f, CropLeft = .75f, CropRight = 0 } };
Check(SceneRenderer.GetFrameRect(960, 540, cornerCrop) == SKRect.Create(960, 540) &&
    Near(camera.At(cornerCrop, .4, 960, 540).ToSource(new(.5f, .5f)), new(.875f, .875f)),
    "Bottom-right selection must preserve aspect and remap pointer and lens coordinates");
Check(Render(cornerCrop, .4, preview: true) == Render(cornerCrop, .4), "Off-center preview and export differ");
// Trace the red outline itself, including an asymmetric source crop and nonzero padding.
var marked = cropped with
{
    Scene = cropped.Scene with { Padding = .09f },
    Annotations = [new(0, 2, "ellipse", X: .58f, Y: .42f, Width: .09f, Height: .16f,
        Size: 8, Color: "#FF0000", Animate: false) { Glow = 0, Shadow = 0 }]
};
var oldFrame = SceneRenderer.GetFrameRect(960, 540, marked);
double maxCenterError = 0;
foreach (var (w, h) in new[] { (960, 540), (540, 540), (540, 960) })
foreach (float padding in new[] { 0f, .09f, .28f })
{
    var model = marked.WithAspect((double)w / h).WithPadding(padding);
    using var target = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
    using var dest = new SKCanvas(target);
    renderer.Draw(dest, source, target, model, .4, preview: true);
    using var final = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque);
    using var export = new SKCanvas(final);
    renderer.Draw(export, source, final, model, .4);
    Check(target.GetPixelSpan().SequenceEqual(final.GetPixelSpan()), "Reframed marks differ in export");
    int left = w, top = h, right = -1, bottom = -1;
    var pixels = target.GetPixelSpan();
    for (int y = 0; y < h; y++)
    for (int x = 0; x < w; x++)
    {
        if (pixels[y * target.RowBytes + 4*x + 2] < 180) continue;
        left = Math.Min(left, x);
        right = Math.Max(right, x);
        top = Math.Min(top, y);
        bottom = Math.Max(bottom, y);
    }
    Check(right > left && Math.Abs((right - left) - (bottom - top)) <= 1, "Circle stretched on screen");
    var frame = SceneRenderer.GetFrameRect(w, h, model);
    double dx = (left + right + 1 - w) * .5 - .08 * 960 * frame.Width / oldFrame.Width;
    double dy = (top + bottom + 1 - h) * .5 + .08 * 540 * frame.Height / oldFrame.Height;
    maxCenterError = Math.Max(maxCenterError, Math.Sqrt(dx * dx + dy * dy));
    Check(maxCenterError < 1, $"Circle drifted at {w}x{h}, padding {padding:P0}: ({dx:F2}, {dy:F2}) px");
    // The eight-unit stroke contributes four pixels to the outer diameter at a 540 px short edge.
    double diameter = .09 * 960 * frame.Width / oldFrame.Width + 4;
    Check(Math.Abs(right - left + 1 - diameter) < 2, $"Circle size drifted at {w}x{h}, padding {padding:P0}");
}
Console.WriteLine($"PASS nine cropped padding/aspect combinations, preview/export parity, max circle center error {maxCenterError:F3} px");

// Spotlights are drawn in output pixels after the camera transform. At 2x, a
// 20% inset moves the aperture from (720,135) to (624,189) and scales its radius to 43.2 px.
var insetLight = (cropped with
{
    Zooms = [new(0, 5, 2, .625f, .5f, Follow: false)],
    Annotations = [new(0, 5, "spotlight", X: .625f, Y: .375f, Width: .075f, Animate: false)
        { Spot = new(Follow: false, Darkness: 1, Feather: 0) }]
}).WithPadding(.2f);
Check(Render(insetLight, 2, preview: true) == Render(insetLight, 2), "Padded spotlight differs in export");
Check(output.GetPixel(624, 189).Red > 0 && output.GetPixel(664, 189).Red > 0 &&
    output.GetPixel(672, 189) == SKColors.Black && output.GetPixel(720, 135) == SKColors.Black,
    "Fixed spotlight did not follow the recording's position and size under zoom");
var hotkeys = plain with
{
    Pointer = new([], [], [new(.55,"Ctrl + C"),new(.87,"Ctrl + C"),new(1.4,"Ctrl + P"),new(4.1,"Alt + Tab")]),
    Clips = [new(0,.72), new(.72,1), new(2,5,2)], Cursor = new(){ ShowKeys=true }
};
var looks = new HashSet<string>();
foreach (var animation in new[] { "dissolve", "slide", "fade", "island" })
{
    var look = hotkeys with { Shortcuts=new(animation) };
    var shown = Render(look,.75,true);
    looks.Add(shown);
    Check(shown != Render(plain,.75), "Shortcut disappeared across continuous split");
    Check(Render(look,1.05)==Render(plain,1.05), "Shortcut carried across removed footage");
    Check(Render(look,2.28)!=Render(plain,2.28), "Retimed shortcut failed");
    Check(Render(look,.75)==shown, "Out-of-order shortcut seek differs from preview");
}
Check(looks.Count==4,"Shortcut animations are not distinct");
Console.WriteLine("PASS four shortcut animations, seek, splits, trims and retiming");
var stationary = plain with
{
    Cursor = new() { ShowKeys = true },
    Pointer = new([], [], [new(.25, "Ctrl + V")]),
    Shortcuts = new("fade")
};
Check(Render(stationary,.48) == Render(stationary,1.24), "A basic fade must not move, grow or soften during the hold");
Check(Render(stationary,.32) == Render(stationary,1.50), "At equal opacity, entrance and exit must be identical");
var island = stationary with
{
    Pointer = new([], [], [new(.25, "Ctrl + V"),new(.92, "Ctrl + Shift + Alt + F"),new(1.57,"Alt + T")]),
    Shortcuts = new("island")
};
var frozen = island with { Shortcuts = island.Shortcuts with { SuppressMotionBlur = true } };
foreach (double at in new[] {.34, .47, 1.02, 1.66, 2.76})
{
    var blurred = Render(island, at, true);
    Check(blurred != Render(frozen, at), $"Missing island exposure at {at}");
    Check(blurred == Render(island, at), "Island exposure depends on render order");
}
var settled = Render(island,2.52);
Check(output.GetPixel(480,36)==SKColors.Black,"Island must have a solid black fill");
var noEdge = island with { Shortcuts=island.Shortcuts with { IslandStroke=false } };
var redEdge = island with { Shortcuts=island.Shortcuts with { IslandColor="#FF655F" } };
Check(settled==Render(frozen,2.52) && settled!=Render(noEdge,2.52) && settled!=Render(redEdge,2.52),
    "Still island must be sharp, with an optional tinted edge");
Check(Render(noEdge,2.52)==Render(redEdge with {Shortcuts=redEdge.Shortcuts with {IslandStroke=false}},2.52),
    "Hidden stroke color leaked into island glyphs");
using (var type = new TypePainter())
{
    // Look for the first opaque row of the pill, ignoring the translucent shadow.
    var longKey = island with { Pointer = new([], [], [island.Pointer.Keys[1]]) };
    foreach (var (w, h) in new[] { (960, 540), (540, 960), (1080, 1080) })
    {
        using var bitmap = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var dest = new SKCanvas(bitmap);
        float unit = Math.Min(w, h) / 1080f;
        int Top(ShortcutStyle style)
        {
            dest.Clear(SKColors.Transparent);
            type.Subtitles(dest, longKey with { Shortcuts = style }, 1.87, w, h, unit);
            for (int y = 0; y < h; y++)
                if (bitmap.GetPixel(w / 2, y).Alpha > 159) return y;
            throw new InvalidOperationException("Missing top island");
        }
        foreach (var (gap, size) in new[] { (0, .55f), (120, 1f), (300, 3f) })
        {
            var look = island.Shortcuts with { IslandTopMargin = gap, Size = size };
            Check(Math.Abs(Top(look) - gap * unit) <= 1 &&
                Math.Abs(Top(look with { Position = "top", IslandStroke = false }) - gap * unit) <= 1,
                $"Island margin changed with size, outline or aspect at {w}x{h}, {gap}px");
        }
    }
}
var topIsland = island with { Shortcuts = island.Shortcuts with { IslandTopMargin = 120 } };
var demonstration = topIsland with
{
    Pointer = topIsland.Pointer with { DisplayKeys = [new(.25, "Space"), new(.32, "Space"), new(.92, "Alt + F8")] },
    ShowAllKeys = true
};
var allKeyFrame = Render(demonstration, .72, true);
var filtered = Render(demonstration with { ShowAllKeys = false }, .72);
Check(allKeyFrame != filtered && filtered == Render(topIsland, .72) && Render(demonstration, .72) == allKeyFrame,
    "Switching between all keycaps and shortcuts did not refresh the cached labels");
var once = demonstration with { Pointer = demonstration.Pointer with { DisplayKeys = [new(.25, "Space")] } };
Check(Render(once, .72) != allKeyFrame, "A rapid second key press was lost");
Check(Render(topIsland with { ShowAllKeys = true }, .72) == filtered,
    "Legacy tracks with no keycap layer must retain shortcuts");
var lowIsland = island with { Shortcuts = island.Shortcuts with { Position = "center" } };
_ = Render(redEdge with { Shortcuts = redEdge.Shortcuts with { Size = 2, IslandTopMargin = 0, SuppressMotionBlur = true } }, .41);
Check(output.GetPixel(480, 0).Red > 190 && output.GetPixel(480, 4).Red < 64,
    "Spring clipped the island outline at zero margin");
Check(Render(lowIsland, .47) == Render(lowIsland with { Shortcuts = lowIsland.Shortcuts with { IslandTopMargin = 120 } }, .47) &&
    Render(stationary, .47) == Render(stationary with { Shortcuts = stationary.Shortcuts with { IslandTopMargin = 120 } }, .47),
    "Top margin changed another position or animation");
var topPreview = Render(topIsland, .47, true);
Check(topPreview != Render(island, .47) && topPreview == Render(topIsland, .47) && Render(island, 2.52) == settled,
    "Adjusted island exposure or legacy placement changed during replay");
Console.WriteLine("PASS Island margin, aspect, width fitting, edge, placement and seek parity");
using (var exportBitmap = new SKBitmap(960,540,SKColorType.Bgra8888,SKAlphaType.Opaque))
using (var exportCanvas = new SKCanvas(exportBitmap))
using (var exportRenderer = new SceneRenderer())
{
    foreach (double at in new[] { .36, 1.2, .72 })
    {
        _ = Render(demonstration, at, true);
        exportRenderer.Draw(exportCanvas, source, exportBitmap, demonstration, at);
        Check(output.GetPixelSpan().SequenceEqual(exportBitmap.GetPixelSpan()), "All-key preview differs from export");
    }
    Console.WriteLine("PASS Single keys, rapid repeats, visibility changes and preview/export parity");
    foreach (var mode in Enum.GetValues<MotionMode>())
    {
        var model = (island with {Zooms=[new(.15,4,1.88f)],Pointer=project.Pointer with {Keys=island.Pointer.Keys}}).WithMotion(mode);
        foreach (double at in new[]{2.76,.34,1.02,1.66})
        {
            _ = Render(model,at,true);
            exportRenderer.Draw(exportCanvas,source,exportBitmap,model,at);
            Check(output.GetPixelSpan().SequenceEqual(exportBitmap.GetPixelSpan()), $"Preview / export mismatch for {mode} at {at}");
        }
    }
}
Console.WriteLine("PASS Static fade, black island, outline, temporal exposure, three motion modes and pixel parity");
var edited = new EditedPointer();
var jump = project with
{
    Clips = [new(0, 2, 2), new(6, 8, .5)],
    Pointer = new([new(0, .2f, .4f), new(2, .2f, .4f), new(6, .8f, .6f), new(8, .8f, .6f)], [], [])
};
// Both endpoints are already moving. A slow reset, pinned click, or
// single-sided shutter causes a dip at the splice even without a teleport.
var runningCut = jump with
{
    Pointer = new([new(0,.05f,.45f),new(2,.22f,.45f,Down:true),new(6,.77f,.45f),new(8,.97f,.45f)],
        [new(1.996,.21f,.45f),new(6.007,.78f,.45f)],[])
};
for (int n = 0; n <= 240; n++)
{
    double t = .5 + n/240d;
    var v = edited.Velocity(runningCut,t,.04);
    Check(v.X > .025f && v.X < 2.15f && Math.Abs(v.Y)<1e-4, "Rolling splice slowed or accelerated abruptly");
    if (n > 0) Check(Math.Abs(edited.Velocity(runningCut,t-1d/240,.04).X - v.X) < .09f, "Shutter interrupted at a moving splice");
}
Console.WriteLine("PASS incoming and outgoing motion with nearby clicks and unequal speeds");
var hit = jump with { Pointer = jump.Pointer with { Clicks = [new(1.998,.08f,.6f),new(6.001, .8f, .6f)] } };
Check(Near(edited.Position(jump,1), new(.5f,.5f)), "Cut midpoint");
foreach (var preset in MotionProfile.Presets)
{
    var pan = jump.WithMotion(preset);
    var withHits = pan with {Pointer = hit.Pointer};
    float previous=0, peak=0;
    for (int i=0; i<=1000; i++)
    {
        double t = .5+i*.001;
        var pt = edited.Position(pan,t);
        Check(Near(edited.Position(withHits,t),pt),"Neighboring clicks changed cut timing");
        var v = edited.Velocity(pan,t,.032);
        Check(pt.X>=.19999f && pt.X<=.80001f && v.X>=-.00001f && Math.Abs(v.X-previous)<.02,"Abrupt cut acceleration");
        if (Math.Abs(t-1)<.11) Check(v.X>1 && v.X<2.05, "Pause or spike inside the crossing");
        previous = v.X;
        peak=Math.Max(peak,v.X);
    }
    Console.WriteLine($"Preset {preset}: 60% cut peak {peak:F3} widths/s");
}
Check(Near(edited.Position(split,2.08),edited.Position(project,2.08)), "Split without trim gained a transition");
var burst = jump with { Clips = [new(0,1),new(3.96,4.04),new(6,7)] };
for (int i=0; i<160; i++)
{
    double t = .89+i*.002;
    Check(edited.Velocity(burst,t,.025).X is > .2f and < 2.7f, "Brief middle clip stopped the moving cursor");
}
Check(Render(jump,1) != Render(jump with { Cursor = jump.Cursor with { Blur=0 } },1),"No motion blur on cut");
Check(edited.Follow(jump,1,1) is {X: >.2f and <.5f}, "Spotlight didn't lag the bridged cursor");
float lag = 3f/8 - edited.Follow(project,3,1)!.Value.X;
Check(Math.Abs(lag - .085/8) < .001, "Follow did not match 85ms response");
Check(edited.Follow(project,3,2)!.Value.X > edited.Follow(project,3,1)!.Value.X,"Response control has no effect");
Console.WriteLine("PASS Cursor cut path, velocity, exposure, timing, click independence, delayed light");
SpotlightLayerTests.Run();
var spot = new Annotation(1, 4, "spotlight", Width:.3f, Height:.4f) { Spot = new(Follow:false) };
foreach(var shape in new[]{"circle","ellipse","rect"})
{
    var light = plain with { Annotations = [spot with { Spot = spot.Light with {Shape=shape} }] };
    var full = Render(plain, 2);
    var inner = output.GetPixel(480,270);
    var outer = output.GetPixel(40,40);
    var dim = Render(light,2,true);
    Check(output.GetPixel(480,270)==inner && output.GetPixel(40,40).Red < outer.Red/2, $"Incorrect aperture for {shape}");
    Check(full == Render(light,1) && full == Render(light,4), "Spotlight leaked at boundary");
    Check(dim == Render(light,2), "Light after seek differs from preview");
    Check(dim != Render(light,1.13), "Light missing entry animation");
}
// A black mask must never brighten even one channel in its penumbra.
using (var black = new SKBitmap(960,540))
using (var dark = new SKCanvas(black))
{
    dark.Clear(SKColors.Black);
    var model = plain with {Annotations=[spot]};
    Spotlight.Draw(dark,model,model.Annotations,2,new EditedPointer(),new Camera().At(model,2,960,540),960,540);
    Check(Enumerable.Range(0,960).All(x=>black.GetPixel(x,270)==SKColors.Black),"Light ring on black background");
}
foreach (var kind in new[] {"text","arrow","line","rect","dashed","ellipse"})
{
    var mark = new Annotation(1,3,kind,"Focus");
    Check(mark is {Glow:.2f,Shadow:.5f,Animate:true}, $"Default appearance of {kind}");
    if (kind is "rect" or "dashed")
    {
        Check(mark is {Size:2, Rounded:false},"Default box appearance");
        var boxModel = plain with {Annotations=[mark]};
        Check(Render(boxModel,2)!=Render(boxModel with {Annotations=[mark with {Rounded=true}]},2),"Box corners");
    }
    mark = mark with { Glow=.4f, Shadow=.55f };
    var markEntry = MarkPainter.Appearance(mark,1.12);
    Check(markEntry==MarkPainter.Appearance(mark,2.88) && markEntry is {Scale: >.92f and <1,Opacity: >0 and <1,Blur: >0},
        "Entry and exit must be symmetric over the whole mark");
    Check(MarkPainter.Appearance(mark with {End=1.1},1.05)==(1f,1f,0f),"Short mark never fully visible");
    Check(MarkPainter.Appearance(mark with {Animate=false},1)==(1f,1f,0f),"Disable mark motion");
    var model = plain with {Annotations=[mark]};
    Check(Render(model,1.12,true)==Render(model,2.88),"Preview and export mark exposure");
}
var moving = jump with { Annotations = [spot with { Spot=new() }] };
var acrossCut = Render(moving,1,true);
_ = Render(moving,4);
Check(acrossCut==Render(moving,1), "Light depends on seek order");
foreach (string kind in new[]{"text","line","arrow","dashed","ellipse","rect"})
{
    var shape = new Annotation(0,3,kind,"Glow",Size:kind=="text"?64:12);
    string Shape(float g, float s) => Render(plain with { Annotations = [shape with { Glow=g, Shadow=s }] },1);
    string unlit = Shape(0,0);
    Check(Shape(1,0)!=unlit && Shape(0,1)!=unlit && Shape(1,1)!=Shape(1,0), $"Missing or uncomposed effects on {kind}");
    var hard = shape with { Shadow=1, ShadowSoftness=0, ShadowDistance=42 };
    string Shadow(Annotation a, bool preview=false) => Render(plain with { Annotations=[a] }, 1, preview);
    string sample = Shadow(hard, true);
    Check(sample != Shadow(hard with { ShadowDistance=0 }) && sample != Shadow(hard with { ShadowSoftness=14 }) &&
        sample == Shadow(hard), $"Stale shadow position, softness or export on {kind}");
    Check(Shadow(hard with { Shadow=0 }) == Shape(shape.Glow,0), $"Disabled shadow changed the glow on {kind}");
}
using (var marks = new MarkPainter())
using (var type = new TypePainter())
{
    var box = new Annotation(0, 2, "rect", Height:.2f, Size:10, Color:"#FFFFFF")
        { Glow=0, Shadow=1, ShadowSoftness=0, ShadowDistance=64 };
    void DrawBox(Annotation a, double t=1)
    {
        canvas.Clear(SKColors.White);
        marks.DrawShapes(canvas, [a], t, 960, 540, .5f, type);
    }
    // The bottom edge is at y=324. A 64 px drop at 1080p moves it 32 px here.
    int Ink(int y) => 255 - output.GetPixel(480, y).Red;
    DrawBox(box);
    Check(Ink(356)>196 && Ink(366)==0, "Sharp shadow lost its edge or scaled offset");
    DrawBox(box with { ShadowDistance=0 });
    Check(Ink(356)==0, "Zero distance left a displaced shadow");
    DrawBox(box with { ShadowSoftness=32 });
    Check(Ink(356) is > 12 and < 80 && Ink(375)>5, "Wide shadow did not soften or clipped at the tile edge");
    DrawBox(box with { ShadowSoftness=32 }, .19);
    Check(Ink(375)>3, "Entering mark clipped the shadow outside its old bounds");
}
Console.WriteLine("PASS annotation shadow distance, softness, disabled state, animated bounds and replay");
var word = new Annotation(0, 3, "text", "发光 · Test", Size: 86) { Glow = 1, Shadow = .7f };
string Word(Annotation mark, double time, bool preview = false) => Render(plain with { Annotations = [mark] }, time, preview);
string golden = Word(word, 1, true);
string entry = Word(word, .08, true);
Check(Word(word with { Color = "#4488FF" }, 1) != golden && Word(word with { Glow = .2f }, 1) != golden &&
    Word(word with { Text = "新文字" }, 1) != golden, "Stale glyph or tint in text effects");
for (int i = 0; i < 26; i++) Word(word with { Text = $"第 {i} 条标注" }, 1);
Check(golden == Word(word, 1) && entry == Word(word, .08), "Text effect cache eviction changed preview or export");
Console.WriteLine("PASS warm/cold text lighting, recolor and animation parity");
var stroke = new Annotation(0, 3, "arrow", Size: 9, Width: .23f, Height: .28f, Color: "#FFE05C")
    { Glow = .84f, Shadow = .92f };
var layeredMarks = plain with { Annotations = [
    stroke, stroke with { Color = "#EA427A", X = .53f, ShadowSoftness = 22, ShadowDistance = 43.5f },
    stroke with { Kind = "ellipse", Color = "#54BBF9" },
    stroke with { Kind = "rect", Rounded = true, Color = "#3FDD81" },
    stroke with { Kind = "dashed", X = .46f },
    stroke with { Kind = "line", ReverseY = true }, word
] };
void CompareLighting(Project model, double at)
{
    string preview = Render(model, at, true);
    using var fresh = new SceneRenderer();
    canvas.Clear(SKColors.Transparent);
    fresh.Draw(canvas, source, output, model, at, false);
    Check(preview == Convert.ToHexString(SHA256.HashData(output.GetPixelSpan())),
        "Reusing a light changed the overlapping marks compared with a fresh export");
}
string layered = Render(layeredMarks, 1);
Check(layered != Render(layeredMarks with { Annotations = [.. layeredMarks.Annotations.Reverse()] }, 1), "Lost drawing order");
CompareLighting(layeredMarks, .09);
CompareLighting(layeredMarks with { Annotations = [.. layeredMarks.Annotations.Select(a => a with
    { X = a.X + .19f, Y = a.Y - .31f, ReverseX = true, Glow = .4f, Shadow = 0, Rounded = false })] }, 1);
// Exceed the tile limit, then seek back into a previous animation.
var variants = plain with { Annotations = Enumerable.Range(0, 140).Select(i =>
    stroke with { Color = $"#C0{i:X2}91", Width = .06f, Height = .07f }).ToArray() };
var crowded = Render(variants, 1, true);
Check(crowded == Render(variants, 1.01) && crowded == Render(variants, 1.02),
    "Temporary lights and cached lights differ when a single frame exceeds the cache limit");
CompareLighting(layeredMarks, 2.91);
Check(layered == Render(layeredMarks, 1), "Evicting light tiles changed the result");
Console.WriteLine("PASS overlapping mark lighting, layer order, animation, eviction and fresh export");
var lit = plain with { Scene=new() { Background="solid", Color="#ffffff",PhysicalShadow=true,Shadow=1,LightAngle=0,Padding=.1f } };
var overhead = Render(lit,1);
Check(output.GetPixel(480,494).Red < output.GetPixel(480,46).Red,"Top light did not cast downward");
_ = Render(lit with { Scene=lit.Scene with {LightAngle=180}},1);
Check(output.GetPixel(480,494).Red > output.GetPixel(480,46).Red,"Bottom light did not cast upward");
Check(overhead != Render(lit with { Scene=lit.Scene with {Softness=.4f}},1), "No penumbra control");
var spaced = lit with { Scene = lit.Scene with { Padding = .24f } };
var bounds = SceneRenderer.GetFrameRect(960, 540, spaced);
byte ShadowAt(int distance) => output.GetPixel(480, (int)bounds.Bottom + distance).Red;
_ = Render(spaced, 1);
byte medium = ShadowAt(45);
Check(ShadowAt(4) < medium && medium < 225 && ShadowAt(110) > 240, "Default shadow lacks reach or fade");
_ = Render(spaced with { Scene=spaced.Scene with { ShadowLength = 0 } }, 1);
Check(ShadowAt(45) > medium + 25, "Shortening projection did not retract the shadow");
var extended = spaced with { Scene=spaced.Scene with { ShadowLength = 210 } };
var previewLight = Render(extended, 1, preview: true);
Check(ShadowAt(95) < 225 && ShadowAt(4) < ShadowAt(95), "Long shadow missing or detached");
Check(previewLight == Render(extended, 1), "Shadow differs between preview and export");
_ = Render(extended with { Scene=extended.Scene with { LightAngle=90 } }, 1);
Check(output.GetPixel((int)bounds.Left-90,270).Red < output.GetPixel((int)bounds.Right+90,270).Red-30,
    "Right-hand light must cast left");
_ = Render(extended with { Scene=extended.Scene with { LightAngle=270 } }, 1);
Check(output.GetPixel((int)bounds.Right+90,270).Red < output.GetPixel((int)bounds.Left-90,270).Red-30,
    "Left-hand light must cast right");
var regular = spaced with { Scene=spaced.Scene with { PhysicalShadow=false } };
Check(Render(regular, 1) == Render(regular with { Scene=regular.Scene with { ShadowLength=220, LightAngle=90 } }, 1),
    "Physical settings leaked into ordinary shadow");
Console.WriteLine("PASS cast distance, contact, edge fade, horizontal light and ordinary shadow independence");
using (var bordered = new SKBitmap(1280, 720))
using (var surface = new SKCanvas(bordered))
{
    var frame = lit.Scene with { Border=true, Shadow=0, Radius=48 };
    void Outline(SceneStyle style) => renderer.Draw(surface, source, bordered, plain with { Scene=style }, 1);
    void FourSides(int x, int y, string color)
    {
        var ink = SKColor.Parse(color);
        Check(bordered.GetPixel(640,y)==ink && bordered.GetPixel(640,719-y)==ink &&
            bordered.GetPixel(x,360)==ink && bordered.GetPixel(1279-x,360)==ink, "Uniform inside border " + color);
    }
    Outline(frame);
    FourSides(128,72,"#67676B");
    Check(bordered.GetPixel(128,72)==SKColors.White && bordered.GetPixel(640,71)==SKColors.White,
        "Outline follows rounded corners without bleeding onto the background");
    Outline(frame with { BorderColor="#9A17E3" });
    FourSides(128,72,"#9A17E3");
    Outline(frame with { LightAngle=180, BorderColor="#9A17E3" });
    FourSides(128,72,"#9A17E3");
    Outline(frame with { Padding=0, Radius=0 });
    FourSides(0,0,"#67676B");
    Outline(frame with { Padding=0, Radius=0, Border=false });
    Check(bordered.GetPixel(0,360)!=SKColor.Parse("#67676B"), "Border must turn off without a stale stroke");
    // A 6 px inner stroke at reference size covers exactly four pixels at 720p.
    var thick = frame with { BorderWidth=6, BorderColor="#238CD2" };
    Outline(thick with { Border=false });
    var original = bordered.GetPixelSpan().ToArray();
    var basePixel = bordered.GetPixel(640,75);
    var inside = bordered.GetPixel(640,76);
    Outline(thick);
    FourSides(131,75,thick.BorderColor);
    Check(bordered.GetPixel(640,76)==inside && bordered.GetPixel(640,71)==SKColors.White, "Scaled border stays inside its width");
    var half = thick with { BorderOpacity=.5f };
    Outline(half);
    var blended = bordered.GetPixel(640,75);
    Check(Math.Abs(blended.Red * 2 - basePixel.Red - 35) <= 3 && Math.Abs(blended.Blue * 2 - basePixel.Blue - 210) <= 3,
        "Border opacity blends with the recording");
    Outline(thick with { BorderOpacity=0 });
    Check(bordered.GetPixelSpan().SequenceEqual(original), "Zero opacity matches a disabled border");
    var borderedZoom = plain with { Scene=half, Zooms=[new(0,4,1.2f,Follow:false,Transition:1)] };
    Check(Render(borderedZoom,.45,true) == Render(borderedZoom,.45), "Camera motion with border differs at export");
}
Console.WriteLine("PASS rounded and full-bleed canvas borders, live colors and zoom parity");
// Build a reference by painting onto the finished, annotated frame. Pixel
// equality tests the entire sprite (including partial-alpha shadow and blur).
var overlap = plain with
{
    Pointer = new([new(0,.5f,.5f),new(3,.5f,.5f)],[],[new(1.5,"Ctrl + S")]),
    Cursor = new() { Style = "dot", ShowKeys=true, Size=4, Shadow=true },
    CaptionStyle = new(48,"#FF0000",.5f,1),
    Captions = [new(0,4,"OVERLAY")],
    Annotations = [
        new Annotation(0,4,"spotlight",X:.1f,Y:.1f) { Spot=new(Follow:false) },
        new(0,4,"blur"), new(0,4,"magnify"),
        new Annotation(0,4,"text","XXX", Color:"#FF0000") { Glow=1,Shadow=1 },
        new(0,4,"line",Size:26), new(0,4,"arrow",Size:22),
        new(0,4,"ellipse",Y:.6f,Height:.2f,Size:24),
        new Annotation(0,4,"rect",Y:.4f,Height:.2f,Size:28) {Glow=.8f}
    ]
};
using (var reference = new CursorPainter())
{
    foreach(var sample in new[]{overlap, overlap with { Captions=[] }, overlap with
    {
        Captions=[], Pointer=overlap.Pointer with { Samples=[new(0,.5f,.84f)] }
    }, overlap with {Zooms=[new(0,4,1.7f,Follow:false)],Camera=new(Blur:0)} })
    {
        var without=sample with {Cursor=sample.Cursor with { Visible=false }};
        _ = Render(without,2);
        var pose=camera.At(sample,2,output.Width,output.Height);
        canvas.Save();
        pose.Apply(canvas,output.Width,output.Height);
        reference.Draw(canvas,SceneRenderer.GetFrameRect(output.Width,output.Height,sample),pose.Crop,sample,2,sample.Clips[0]);
        canvas.Restore();
        var expected = Convert.ToHexString(SHA256.HashData(output.GetPixelSpan()));
        Check(Render(sample,2,true)==expected && Render(sample,2)==expected,"Cursor covered by an annotation or HUD layer");
    }
}
Console.WriteLine("PASS Cursor is the final layer above annotations, light, captions and shortcuts in preview and export");
var stage = project with
{
    Pointer = new([], [], [new(1.5, "Ctrl + Shift + J")]),
    Cursor = new() { ShowKeys = true },
    Captions = [new(1, 3, "HUD")],
    Scene = new() { Background = "solid", Color = "#4CD1A7", Padding = .12f },
    Annotations = [new(0, 4, "line", X: .6f, Y: .4f, Color: "#FF0000", Size: 14, Animate: false)]
};
var enlarged = stage with { Zooms = [new(.2, 3.5, 2, Follow: false)] };
_ = Render(stage, 2);
Check(output.GetPixel(576, 216).Red > 240, "Base mark not in scene space");
Check(output.GetPixel(0, 0).Green > 160, "Base frame missing its inset");
_ = Render(enlarged, 2);
Check(output.GetPixel(672, 162).Red > 240, "Mark was stranded outside the camera transform");
Check(output.GetPixel(0, 0).Green < 130, "Zoom did not enlarge the surrounding stage");
// Count bright white interiors only. The underlying video changes while the
// title and keystroke plates stay anchored in output coordinates.
int[] Hud(Project p)
{
    _ = Render(p, 2);
    var pixels = output.GetPixelSpan();
    var indices = new List<int>();
    for (int j = 540 * 960 * 2; j < pixels.Length; j += 4)
        if (pixels[j] > 245 && pixels[j + 1] > 245 && pixels[j + 2] > 245) indices.Add(j);
    return [.. indices];
}
var hud = Hud(stage);
Check(hud.Length > 100 && hud.SequenceEqual(Hud(enlarged)), "HUD scaled or moved with the world");
Console.WriteLine("Render checks passed: input, camera, edit clock, seek parity, opacity, captions, marks, backgrounds.");
WebcamTests.Run(plain);
PhysicalShadowTests.Run(plain);

if (args.Contains("--sample"))
{
    _ = Render(scene, 2.3);
    using var png = output.Encode(SKEncodedImageFormat.Png, 100);
    File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, "sample.png"), png.ToArray());
}
if (args.Contains("--shapes"))
{
    string[] kinds = ["arrow", "line", "rect", "ellipse", "dashed"];
    string[] colors = ["#FFCE53", "#52DBBF", "#78B0FF", "#FB6483"];
    var shapes = plain with
    {
        Annotations = Enumerable.Range(0, 10).Select(i => new Annotation(0, 5, kinds[i % 5],
            X: .13f + (i % 5) * .185f, Y: i < 5 ? .34f : .66f, Width: .16f, Height: .21f,
            Color: colors[i % 4], Size: i < 5 ? 2 : 6)
            { Glow = .8f, Shadow = .7f, Rounded = i >= 5, ReverseX = i >= 5 }).ToArray()
    };
    using var target = new SKBitmap(1920, 1080, SKColorType.Bgra8888, SKAlphaType.Premul);
    using var dest = new SKCanvas(target);
    foreach (var (name, start) in new[] { ("hold", 1d), ("entry", 0d) })
    {
        var watch = Stopwatch.StartNew();
        renderer.Draw(dest, source, target, shapes, start + .1);
        Console.WriteLine($"10 shapes {name} first draw: {watch.Elapsed.TotalMilliseconds:F2} ms");
        watch.Restart();
        const int count = 28;
        for (int i = 0; i < count; i++) renderer.Draw(dest, source, target, shapes, start + (i % 14 + 1) / 60d);
        Console.WriteLine($"10 shapes {name} 1080p: {watch.Elapsed.TotalMilliseconds / count:F2} ms/frame");
    }
}
if (args.Contains("--glow"))
{
    var glowScene = plain with { Annotations = [
        new(0, 6, "text", "MioStudio   视频制作演示", X:.5f, Y:.42f, Width:.78f, Size:84) { Glow=.8f },
        new(0, 6, "text", "文字发光与阴影 · 1080p", X:.5f, Y:.62f, Width:.68f, Size:56) { Glow=.55f }
    ] };
    using var target = new SKBitmap(1920, 1080, SKColorType.Bgra8888, SKAlphaType.Premul);
    using var dest = new SKCanvas(target);
    foreach (var (name, p, start, frames) in new[] { ("bare", plain, 1d, 90), ("hold", glowScene, 1d, 90),
        ("entry", glowScene, 0d, 60) })
    {
        for (int i = 0; i < 8; i++) renderer.Draw(dest, source, target, p, 1);
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < frames; i++) renderer.Draw(dest, source, target, p, start + (i % 14 + 1) / 60d);
        Console.WriteLine($"1080p glow {name}: {watch.Elapsed.TotalMilliseconds / frames:F2} ms/frame");
    }
}
if (args.Contains("--benchmark"))
{
    // Exercise a full hour of edited input without decoding or allocating video.
    var hour = project with
    {
        SourceDuration = 3600,
        Clips = Enumerable.Range(0, 120).Select(i => new VideoClip(i * 30, (i + 1) * 30)).ToArray(),
        Pointer = new(Enumerable.Range(0, 216000).Select(i => new PointerSample(i / 60d, i % 240 / 240f, .5f)).ToArray(),
            Enumerable.Range(0, 1800).Select(i => new ClickEvent(2 * i, i % 2 * .5f, .5f)).ToArray(), [])
    };
    var planning = Stopwatch.StartNew();
    hour = hour with { Zooms = Camera.Suggest(hour) };
    _ = camera.At(hour, 3599, 1920, 1080);
    Console.WriteLine($"1h, 216000 samples, 1800 clicks, {hour.Zooms.Length} shots compiled in {planning.Elapsed.TotalMilliseconds:F2} ms");
    planning.Restart();
    for (int i = 0; i < 20000; i++)
        Check(camera.At(hour, i * 487.01 % 3600, 1920, 1080).Scale >= 1, "Invalid scale after seek");
    Console.WriteLine($"20000 arbitrary camera seeks in {planning.Elapsed.TotalMilliseconds:F2} ms");
    foreach (var (w, h) in new[] { (1280, 720), (1920, 1080), (3840, 2160) })
    {
        using var target = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var dest = new SKCanvas(target);
        long cold = Stopwatch.GetTimestamp();
        renderer.Draw(dest, source, target, scene, 2.1);
        double firstMs = Stopwatch.GetElapsedTime(cold).TotalMilliseconds;
        for (int i = 1; i < 10; i++) renderer.Draw(dest, source, target, scene, 2.1);
        const int frames = 90;
        var times = new double[frames];
        long gpu = renderer.AcceleratedFrames;
        long before = GC.GetTotalAllocatedBytes(true);
        for (int i = 0; i < frames; i++)
        {
            long start = Stopwatch.GetTimestamp();
            renderer.Draw(dest, source, target, scene, 2.1 + i / 120d);
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        long allocated = GC.GetTotalAllocatedBytes(true) - before;
        Array.Sort(times);
        Console.WriteLine($"{w}x{h} raster, 1080p input, composition only: {times.Average():F2} ms/frame, {allocated / frames} managed B/frame, first {firstMs:F2} p50 {times[44]:F2} p95 {times[85]:F2} ms, GPU {renderer.AcceleratedFrames - gpu}/{frames}");
        if (args.Contains("--proof"))
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (int i = 0; i < frames; i++)
            {
                renderer.Draw(dest, source, target, scene, 2.1 + i / 120d);
                hash.AppendData(target.GetPixelSpan());
            }
            Console.WriteLine($"{w}x{h} BGRA SHA256 {Convert.ToHexString(hash.GetHashAndReset())}");
        }
    }
}
