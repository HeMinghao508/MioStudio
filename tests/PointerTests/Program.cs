using System.Security.Cryptography;
using MioStudio.Core;
using MioStudio.Rendering;
using SkiaSharp;
using static MioStudio.Rendering.PointerMotion;

// Pure synthetic tracks and artwork. No desktop capture, system cursor or input.
bool benchmarkOnly = args.Contains("--benchmark-only");
int passed = 0, failed = 0;
void Run(string name, Action test)
{
    if (benchmarkOnly) return;
    try { test(); passed++; }
    catch (Exception e)
    {
        failed++;
        Console.Error.WriteLine($"FAIL {name}\n{e}");
    }
}
static void Check(bool condition, string message = "Unexpected result")
{
    if (!condition) throw new Exception(message);
}
static void Near(double actual, double expected, double tolerance = .00001) =>
    Check(Math.Abs(actual - expected) <= tolerance, $"Expected {expected}, got {actual}");

var clip = new VideoClip(0, 2);
var held = new PointerTrack([new(0, .2f, .4f), new(.2, .2f, .4f, Down: true),
    new(.7, .6f, .5f, Down: true), new(1, .7f, .6f), new(2, .7f, .6f)], [new(.2, .2f, .4f)], []);
Run("Zero smoothing keeps raw subpixel motion", () =>
{
    var trace = new PointerTrack([new(0, .2f, .5f), new(.1, .2004f, .5f), new(.2, .2f, .5f)], [], []);
    Near(Position(trace, .1, 0).X, .2004f);
    Near(Position(trace, .05, 0).X, .2002f);
    Near(Position(trace, .1, 1).X, .2f);
});
Run("Sustained press until release", () =>
{
    float Scale(double t) => ScaleAt(held, t, 1, clip);
    Near(Scale(.1), 1);
    var minimum = Scale(.2);
    Near(minimum, .72);
    for (int ms = 101; ms <= 200; ms++) Check(Scale(ms / 1000d) < Scale((ms - 1) / 1000d));
    for (int ms = 201; ms <= 1000; ms++) Near(Scale(ms / 1000d), minimum);
    for (int ms = 1001; ms <= 1300; ms++)
    {
        var value = Scale(ms / 1000d);
        Check(value >= Scale((ms - 1) / 1000d) && value <= 1, "Release overshoot");
    }
    Near(Scale(1.3), 1);
    Near(ScaleAt(held, .7, 0, clip), 1);
    Check(ScaleAt(held, .7, .5f, clip) > minimum);
});
Run("Press starts 100 ms before down at every playback speed and bounce setting", () =>
{
    const double start = 3, release = 4;
    var track = new PointerTrack([new(0,.5f,.5f), new(start,.5f,.5f,Down:true),
        new(release,.5f,.5f)], [new(start,.5f,.5f)], []);
    foreach (int duration in new[] { 60, 200, 290, 500 })
    foreach (double rate in new[] { .25, .5, 1, 2, 5, 20 })
    {
        var retimed = new VideoClip(0, 5, rate);
        float Scale(double at) => ScaleAt(track, at, 2f / 3.5f, retimed, duration);
        double recovery = duration * .00065 * Math.Min(1, rate);
        Near(Scale(start - rate * .100), 1);
        Near(Scale(start - rate * .075), .975);
        Near(Scale(start - rate * .050), .92);
        Near(Scale(start - rate * .025), .865);
        Near(Scale(start), .84);
        Near(Scale(release), .84);
        Near(Scale(release + recovery * .25), .865);
        Near(Scale(release + recovery * .5), .92);
        Near(Scale(release + recovery), 1);
    }
});
Run("Short presses reach full depth and blend into an overlapping second press", () =>
{
    var shortClick = new PointerTrack([new(.1,.5f,.5f,Down:true), new(.135,.5f,.5f),
        new(.2,.5f,.5f, Down:true),new(.27,.5f,.5f)], [], []);
    float Scale(double at) => ScaleAt(shortClick, at, 2f / 3.5f, clip, 200);
    Near(Scale(.1), .84);
    Near(Scale(.135), .84);
    Check(Scale(.165) is > .84f and < 1);
    Near(Scale(.2), .84);
    Near(Scale(.235), .84);
    Near(Scale(.27), .84);
    Near(Scale(.4), 1);
});
Run("A sampled down arriving after the click does not delay or duplicate feedback", () =>
{
    var late = held with { Samples = [.. held.Samples.Select((s, i) => i == 1 ? s with { Time = .214 } : s)] };
    foreach (double t in new[] { .15, .19, .2, .21, .216, .23, .3, 1.02 })
        Near(ScaleAt(late, t, 1, clip), ScaleAt(held, t, 1, clip));
});
Run("A trim during a held drag retains pressure", () =>
{
    var cut = new VideoClip(.6, 1.4, 2);
    Near(ScaleAt(held, .61, 1, cut), ScaleAt(held, .61, 1, clip));
    Near(ScaleAt(held, 1.04, 1, cut), ScaleAt(held, 1.04, 1, clip));
});
Run("A removed click cannot start an early press or leave a release behind", () =>
{
    Near(ScaleAt(held, .18, 1, new(0, .19)), 1);
    Near(ScaleAt(held, .19, 1, new(0, .2)), 1);
    Near(ScaleAt(held, .2, 1, new(.2, 1.3)), .72);
    Near(ScaleAt(held, 1.03, 1, new(1.01, 1.3)), 1);
});
Run("A held final sample stays pressed", () =>
{
    var ongoing = held with { Samples = held.Samples[..3] };
    Near(ScaleAt(ongoing, 1.8, 1, clip), ScaleAt(ongoing, .5, 1, clip));
});
Run("Rapid clicks are continuous and bounded", () =>
{
    double[] starts = [.100, .160, .218, .287, .333];
    var rapid = new PointerTrack(starts.SelectMany(t => new PointerSample[]
        { new(t, .3f, .4f, Down: true), new(t + .01, .3f, .4f) }).ToArray(),
        starts.Select(t => new ClickEvent(t, .3f, .4f)).ToArray(), []);
    float Scale(double t) => ScaleAt(rapid, t, 1, clip);
    foreach (var t in starts) Near(Scale(t - .000001), Scale(t + .000001), .0001);
    for (int i = 1; i < 700; i++)
    {
        float value = Scale(i / 1000d);
        Check(value is > .7f and <= 1 && Math.Abs(value - Scale((i - 1) / 1000d)) < .006,
            $"Unexpected jump or overshoot at {i} ms");
    }
    Near(Scale(.7), 1);
});
Run("Missing legacy down/up still animates clicks", () =>
{
    var old = new PointerTrack([new(0, .5f, .5f)], [new(.5, .5f, .5f)], []);
    Near(ScaleAt(old, .45, 1, clip), .86);
    Near(ScaleAt(old, .5, 1, clip), .72);
    Check(ScaleAt(old, .57, 1, clip) < 1);
    Near(ScaleAt(old, .9, 1, clip), 1);
});
Run("Clicks never inject positions, even inside rapid reversals", () =>
{
    var clicks = new PointerTrack([new(0, .1f, .6f), new(.5, .5f, .5f), new(1, .8f, .6f)],
        [new(.49, .12f, .84f), new(.5, .25f, .19f), new(.51, .96f, .04f)], []);
    foreach (var hit in clicks.Clicks)
        foreach (float smooth in new[] { 0f, .4f, 1f })
            Check(Position(clicks, hit.Time, smooth) == Position(clicks with { Clicks = [] }, hit.Time, smooth));
    for (int i = 0; i <= 1000; i++)
    {
        var p = Position(clicks, i / 1000d, 1);
        Check(p.X is >= .0999f and <= .9601f && p.Y is >= .0399f and <= .8401f);
    }
});
Run("Drag and release retain smoothing with no constant-velocity lag", () =>
{
    var linear = new PointerTrack([new(0, .12f, .87f), new(1, .88f, .15f)], [], []);
    for (int i = 0; i <= 100; i++)
    {
        var t = i / 100d;
        var p = Position(linear, t, 1);
        Near(p.X, .12 + .76 * t);
        Near(p.Y, .87 - .72 * t);
        var drag = .2 + .79 * t;
        Check(Position(held, drag, 1) == Position(held with { Samples=held.Samples.Select(s=>s with {Down=false}).ToArray(), Clicks=[] }, drag, 1));
    }
});
Run("Path endpoints hold without anticipating or overshooting", () =>
{
    var shortTrack = new PointerTrack([new(.45, .1f, .4f), new(.55, .85f, .65f)], [], []);
    foreach (double t in new[] { .38, .44, .45 }) Near(Position(shortTrack, t, 1).X, .1);
    foreach (double t in new[] { .55, .56, .62 }) Near(Position(shortTrack, t, 1).X, .85);
});
Run("Resting jitter is held but slow intentional motion is preserved", () =>
{
    var track = new PointerTrack(Enumerable.Range(0, 241).Select(i =>
        new PointerSample(i / 120d, .5f + (i < 120 ? .0003f * MathF.Sin(i) : (i - 120) * .0001f), .5f))
        .ToArray(), [], []);
    for (int i = 0; i < 100; i++) Near(Position(track, i / 120d, 1).X, .5);
    Check(Position(track, 2, 1).X > .511f);
});
Run("Sharp reversals round locally without overshooting", () =>
{
    var track = new PointerTrack([new(0, .1f, .25f), new(.5, .91f, .8f), new(1, .1f, .25f)], [], []);
    double Bend(float strength) => 2 * Position(track, .5, strength).X -
        Position(track, .485, strength).X - Position(track, .515, strength).X;
    Check(Bend(1) < Bend(0) && Bend(1) > 0);
    // At normal smoothing a 1.62-screen/s reversal rounds off about
    // 8% of the frame. Increasing damping should round it further.
    Check(Position(track, .5, .67f).X is > .82f and < .85f);
    Check(Position(track, .5, 1).X is > .78f and < .81f);
    for (int i = 0; i <= 1000; i++)
    {
        var value = Position(track, i / 1000d, 1);
        Check(value.X is >= .0999f and <= .9101f && value.Y is >= .2499f and <= .8001f);
    }
});
Run("Hidden spans and cuts isolate motion", () =>
{
    var track = new PointerTrack([new(0, .1f, .4f), new(.48, .1f, .4f),
        new(.50, .92f, .95f, "hidden"), new(.55, .92f, .95f), new(1, .92f, .95f)], [], []);
    Near(Position(track, .47, 1).X, .1);
    Near(Position(track, .56, 1).X, .92);
    var cut = new VideoClip(.55, 1);
    Near(Position(track, .56, 1, cut).X, .92);
    Check(!VisibleAt(track, .51));
});
Run("Velocity follows playback speed, including at a speed cut", () =>
{
    var track = new PointerTrack([new(0, .1f, .5f), new(1, .9f, .5f)], [], []);
    SKPoint Velocity(PointerTrack data,double t,float amount,VideoClip part)
    {
        var m = new EditedPointer();
        var scene = new Project { Source="generated", Width=1920,Height=1080,Clips=[part],Pointer=data,Cursor=new(){ Smooth=amount } };
        return m.Velocity(scene,(t-part.In)/part.Speed,.024);
    }
    foreach (double speed in new[] { .25, .5, 1, 2, 4 })
    {
        var slice = new VideoClip(.15, .85, speed);
        foreach (double t in new[] { .15, .5, .85 })
            Near(Velocity(track, t, .67f, slice).X, .8 * speed, .00005);
    }
    var cut = track with { Samples = [new(0, .1f, .2f), new(.49, .1f, .2f), new(.5, .7f, .9f), new(1, .7f, .9f)] };
    Near(Velocity(cut, .5, .67f, new VideoClip(.5, 1)).Length, 0);
});
Run("Filter holds through a chain of icons, preserves clicks and changes at the start of a sustained hover", () =>
{
    var track = new PointerTrack([new(0, .1f, .4f), new(.5, .45f, .45f, "text"),
        new(.54, .49f, .49f, "sizewe"), new(.59, .6f, .49f, "hand"), new(.65, .75f, .5f, "hand"),
        new(.71, .8f, .6f, "text"), new(.95, .85f, .7f, "hand", true),
        new(.98, .86f, .7f, "cross", true), new(1.01, .88f, .7f, "text")], [], []);
    var icons = new CursorShapes();
    var look = new CursorStyle();
    foreach (bool real in new[] {true, false})
    {
        look = look with { UseReal = real };
        foreach (double t in new[] { .7, .51, .58, .60, .51 })
            Check(icons.At(track, look, clip, t)?.Shape == "arrow");
        Check(icons.At(track, look, clip, .71)?.Shape == "text");
        Check(icons.At(track, look, clip, .95)?.Shape == "hand");
        Check(icons.At(track, look, clip, .99)?.Shape == "hand");
        Check(icons.At(track, look with { FilterChanges=false }, clip, .51)?.Shape == "text");
        Check(icons.At(track, look, clip, .51)?.Shape == "arrow");
    }
    Check(icons.At(track, look, new(.54, 1), .55)?.Shape == "sizewe", "Prior clip leaked across trim");
    Check(icons.At(track, look, new(0, 2, .25), .60)?.Shape == "hand", "Dwell must follow playback speed");
    Check(icons.At(track with { Clicks=[new(.55, .49f, .49f)] }, look, clip, .55)?.Shape == "sizewe");
    Check(!VisibleAt(PointerTrack.Empty, 0));
});
Run("Visibility boundaries override filtering even on a single frame", () =>
{
    var icons = new CursorShapes();
    var track = new PointerTrack([new(0,.1f,.1f), new(.1,.2f,.2f,"hidden"), new(.11,.4f,.4f,"hand"),
        new(.12,.42f,.4f,"hidden"), new(.15,.5f,.4f,"text")], [], []);
    Check(icons.At(track, new(), clip, .1) == null);
    Check(icons.At(track, new(), clip, .11)?.Shape == "hand");
    Check(icons.At(track, new(), clip, .12) == null);
    Check(icons.At(track, new(), clip, .15)?.Shape == "text");
});

static CursorAsset Marker(SKColor color)
{
    using var bitmap = new SKBitmap(31, 23, SKColorType.Bgra8888, SKAlphaType.Premul);
    using var surface = new SKCanvas(bitmap);
    using var ink = new SKPaint { Color = color, IsAntialias = true };
    surface.Clear(SKColors.Transparent);
    // Intentionally asymmetric geometry and a hotspot far from the center.
    surface.DrawRect(3, 6, 5, 5, ink);
    ink.Color = new SKColor(110, 110, 110, 148);
    surface.DrawCircle(20, 11, 5.5f, ink);
    using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
    return new(31, 23, 5, 8, data.ToArray());
}

var red = Marker(SKColors.Red);
var green = Marker(SKColors.Green);
var still = new PointerTrack([new(0, .5f, .5f, "custom", Asset: 0)], [], []) { Assets = [red] };
// Alpha conservation tests below isolate the input sprite from its optional cast shadow.
var style = new CursorStyle { Shadow = false, UseReal = true, Effect = "none", Blur = 0, Sway = 0, Size = 2, Sharpness = 0 };
var replaced = style with { Library = [new(CursorCatalog.Id(red).ToLowerInvariant(), green)] };
CursorIcon Resolve(CursorStyle look, string shape) => CursorCatalog.Resolve(look, still, still.Samples[0] with { Shape = shape });
Run("Main roles take precedence over the local library", () =>
{
    foreach (string name in new[] { "arrow", "hand", "text" })
    {
        var icon = Resolve(replaced with { Style = "blue" }, name);
        Check(icon.Origin == CursorOrigin.Main && icon.Style == "blue" && icon.Shape == name && icon.Asset == null);
    }
    Check(Resolve(replaced with { OriginalPrimary = true }, "arrow").Asset == red);
});
Run("Secondary roles use the role library", () =>
{
    foreach (string name in new[] { "up", "sizeall", "sizens", "sizewe", "sizenwse", "sizenesw", "cross" })
    {
        var icon = Resolve(replaced, name);
        Check(icon.Origin == CursorOrigin.Library && icon.Shape == name && icon.Asset == null);
    }
});
Run("Removed system shapes cannot reappear via captured assets or old replacements", () =>
{
    foreach (string family in CursorCatalog.Families)
    foreach (string role in new[] { "busy", "help", "forbidden" })
    {
        var arrow = Resolve(style with { Style = family }, "arrow");
        Check(!CursorCatalog.IsMain(role) && !CursorCatalog.LibraryShape(role));
        foreach (var look in new[] { style, replaced, style with { UseReal = false }, style with { OriginalPrimary = true } })
            Check(Resolve(look with { Style = family }, role) == arrow);
    }
});
Run("Custom tools use PNG replacements, captured images or the family arrow", () =>
{
    foreach (string family in CursorCatalog.Families)
    {
        const string role = "custom";
        var look = style with { Style = family };
        var local = replaced with { Style = family };
        var arrow = Resolve(look, "arrow");
        Check(!CursorCatalog.IsMain(role) && !CursorCatalog.LibraryShape(role));
        Check(Resolve(local, role) is { Origin: CursorOrigin.Library, Asset: var match } && match == green);
        Check(Resolve(local with { UseReal = false }, role) == Resolve(local, role));
        Check(Resolve(look, role) is { Origin: CursorOrigin.Captured, Asset: var png } && png == red);
        Check(Resolve(look with { UseReal = false }, role) == arrow);
        Check(CursorCatalog.Resolve(look, still, new(0, .5f, .5f, role)) == arrow);
        Check(CursorCatalog.Resolve(local, still, new(0, .5f, .5f, role, Asset: 99)) == arrow);
    }
});

const int width = 1920, height = 640;
using var target = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
using var canvas = new SKCanvas(target);
using var painter = new CursorPainter();
var project = new Project { Source = "synthetic", Width = width, Height = height, Fps = 60, SourceDuration = 2, Clips = [clip] };
var moving = still with { Samples = [new(.25, .1f, .5f, "custom", Asset: 0), new(.75, .9f, .5f, "custom", Asset: 0)] };

string Draw(PointerTrack track, CursorStyle look, double t = .5, SKRect? crop = null)
{
    canvas.Clear(SKColors.Transparent);
    painter.Draw(canvas, SKRect.Create(width, height), crop ?? SKRect.Create(1, 1),
        project with { Pointer = track, Cursor = look }, t, clip);
    Check(canvas.SaveCount == 1 && canvas.TotalMatrix == SKMatrix.Identity, "Unbalanced paint state");
    return Convert.ToHexString(SHA256.HashData(target.GetPixelSpan()));
}
Run("Filtering protects captured images and library replacements without altering motion blur", () =>
{
    var tools = new PointerTrack([new(0,.1f,.5f,"custom",Asset:0), new(.4,.43f,.5f,"custom",Asset:1),
        new(.51,.51f,.5f,"custom",Asset:1), new(.52,.52f,.5f,"text"), new(.54,.55f,.5f,"custom",Asset:0),
        new(1,.85f,.5f,"custom",Asset:0)], [], []) { Assets = [red, green] };
    var reference = tools with { Samples = tools.Samples.Select(s => s with { Shape="custom", Asset=0 }).ToArray() };
    foreach (var basis in new[] { style, replaced })
    {
        var look = basis with { Blur=.64f };
        Check(Draw(tools, look) == Draw(reference, look));
        Check(Draw(tools, look, .53) != Draw(tools, look with { FilterChanges=false }, .53));
        Check(Draw(tools, look, .53) == Draw(reference, look, .53));
    }
    Check(Draw(tools, style) != Draw(tools, style with { FilterChanges=false }));
});
Run("Off-center PNG hotspot anchors through scale and crop", () =>
{
    foreach (float size in new[] { .6f, 1f, 2.5f, 5f })
    {
        Draw(still, style with { Size = size });
        Check(target.GetPixel(width / 2, height / 2).Red > 220);
    }
    Draw(still, style, crop: new(.25f, .25f, 1, 1));
    Check(target.GetPixel(width / 3, height / 3).Red > 220);
    Draw(still, replaced);
    Check(target.GetPixel(width / 2, height / 2).Green > 95);
});
Run("Sharpness changes PNG detail without moving the hotspot", () =>
{
    var soft = Draw(still, style with { Size = 4 });
    var sharp = Draw(still, style with { Size = 4, Sharpness = 1 });
    Check(soft != sharp && target.GetPixel(width / 2, height / 2).Red > 220);
});
Run("Motion exposure broadens the moving cursor only", () =>
{
    var blurred = style with { Blur = 1 };
    Check(Draw(still, style) == Draw(still, blurred));
    (int Width, double Alpha) Extent()
    {
        int left = width, right = 0;
        double total = 0;
        var data = target.GetPixelSpan();
        for (int i = 3; i < data.Length; i += 4)
        {
            total += data[i];
            if (data[i] <= 4) continue;
            int x = (i / 4) % width;
            left = Math.Min(left, x);
            right = Math.Max(right, x);
        }
        return (right - left, total);
    }
    Draw(moving, style);
    var normal = Extent();
    Draw(moving, blurred);
    var exposure = Extent();
    Check(exposure.Width > normal.Width + 8 && exposure.Alpha / normal.Alpha is > .89 and < 1.11,
        $"Moving PNG extent and opacity {normal} => {exposure}");
    var click = moving with { Clicks = [new(.5, .5f, .5f)] };
    // A click during a sweep must not suddenly show a sharp center image.
    Draw(moving, blurred with { Size = blurred.Size * .84f });
    var baseline = target.GetPixelSpan().ToArray();
    Draw(click, blurred);
    var clicked = target.GetPixelSpan();
    int difference = 0;
    for (int i = 0; i < clicked.Length; i++) difference = Math.Max(difference, Math.Abs(clicked[i] - baseline[i]));
    Check(difference <= 1, $"Motion interrupted by press ({difference} levels)");
    Console.WriteLine($"PNG exposure {normal} => {exposure}");
});
Run("Press and release create radial motion exposure around the captured hotspot", () =>
{
    var press = still with
    {
        Samples = [new(0,.5f,.5f,"custom",false,0),new(.2,.5f,.5f,"custom",true,0),
        new(.8,.5f,.5f,"custom",false,0),new(1,.5f,.5f,"custom",false,0)]
    };
    var pressed = style with { Size = 5, Press = 1 };
    var blurred = pressed with { Blur = .6f };
    foreach (var t in new[] { .15, .9 })
    {
        Check(Draw(press, pressed, t) != Draw(press, blurred, t));
        Check(target.GetPixel(width / 2, height / 2).Red > 220);
    }
    foreach (var t in new[] { .1, .6, 1.2 }) Check(Draw(press, pressed, t) == Draw(press, blurred, t));
});
Run("Visibility suppresses both sprite and feedback", () =>
{
    var click = moving with { Clicks = [new(.45, .3f, .5f)] };
    var empty = Draw(PointerTrack.Empty, style);
    Check(Draw(click, style with { Effect = "ripple", Visible = false }) == empty);
    Check(Draw(click, style with { Effect = "ripple" }) != Draw(click, style));
    Check(Draw(still with { Samples = [new(0, .5f, .5f, "hidden")] }, style) == empty);
    Check(Draw(still, style, crop: SKRect.Create(.25f, .25f)) == empty);
});
Run("Feedback starts at the displayed hotspot and remains there", () =>
{
    var click = moving with { Clicks = [new(.45, .1f, .5f)] };
    foreach (var effect in new[] { "halo", "ripple" })
        Check(Draw(click, style with { Effect = effect }, .43) == Draw(click, style, .43));
    Draw(click, style with { Effect = "halo" });
    int displayed = (int)(width*Position(click,.45,style.Smooth,clip).X);
    Check(target.GetPixel(192, height / 2).Alpha == 0 && target.GetPixel(displayed, height/2).Alpha > 0);
    Draw(click, style with { Effect = "halo" }, 1.1);
    Check(target.GetPixel(displayed, height / 2).Alpha == 0);
});
Run("Sway affects designed and captured tools equally", () =>
{
    var sway = style with { Sway = 1 };
    Check(Draw(moving, style) != Draw(moving, sway));
    var arrow = moving with { Samples = moving.Samples.Select(s => s with { Shape = "arrow", Asset = -1 }).ToArray() };
    Check(Draw(arrow, style) != Draw(arrow, sway));
});
static CursorAsset Square(byte opacity)
{
    using var image = new SKBitmap(20, 20, SKColorType.Bgra8888, SKAlphaType.Premul);
    image.Erase(new SKColor(255, 255, 255, opacity));
    using var bytes = image.Encode(SKEncodedImageFormat.Png, 100);
    return new(20, 20, 10, 10, bytes.ToArray());
}
var square = moving with { Assets = [Square(160)] };
double Area() => Coverage().Area;
// Margins are intentionally asymmetric. Measure coverage and its center of
// mass relative to the hotspot, including fractional pixel centers.
(double Area, double X, double Y) Coverage()
{
    double area = 0, x = 0, y = 0;
    var pixels = target.GetPixelSpan();
    for (int i = 3; i < pixels.Length; i += 4)
    {
        if (pixels[i] == 0) continue;
        area += pixels[i];
        x += pixels[i] * (i / 4 % width + .5 - width / 2);
        y += pixels[i] * (i / 4 / width + .5 - height / 2);
    }
    Check(area > 0, "Empty cursor exposure");
    return (area, x / area, y / area);
}
Run("Rendered press anticipates down by 100 ms with or without motion blur", () =>
{
    var tap = held with { Assets = square.Assets, Samples = held.Samples.Select(s =>
        s with { X = .5f, Y = .5f, Shape = "custom", Asset = 0 }).ToArray() };
    foreach (float blur in new[] { 0, .44f, 2 })
    {
        var look = style with { Size = 5, Blur = blur };
        string idle = Draw(tap, look, 0);
        var area = Area();
        Check(Draw(tap, look, .1) == idle);
        foreach (var t in new[] { .15, .2 - 1d/30, .2 - 1d/60, .2, .26, 1.05, 1.1 })
        {
            Draw(tap, look, t);
            double size = Math.Sqrt(Area() / area);
            Near(size, ScaleAt(tap, t, look.Press, clip), .015);
            if (t == .15 || t == .2)
            {
                Near(size, t == .15 ? .92 : .84, .015);
                Console.WriteLine($"At {(t - .2)*1000:F0} ms, blur {blur}: rendered size {size:P1}");
            }
        }
    }
});
Run("Every cursor source scales proportionally and keeps the same hotspot", () =>
{
    foreach (string name in new[] { "custom", "arrow", "hand", "text" })
        foreach (bool original in new[] { true, false })
        {
            var track = still with { Samples = [new(0, .5f, .5f, name, Asset: 0)], Assets = square.Assets };
            var primary = style with { OriginalPrimary = original };
            Draw(track, primary with { Size = 2 });
            double baseArea = Area();
            foreach (float factor in new[] { .5f, 1f, 2f, 3.1f, 4f, 8f, 10f })
            {
                Draw(track, primary with { Size = factor });
                double scale = Math.Sqrt(Area() / baseArea) * 2;
                Check(Math.Abs(scale / factor - 1) < .095, $"{name} {original} {factor}: measured {scale}");
                if (original || name == "custom") Near(target.GetPixel(width / 2, height / 2).Alpha, 160, 1);
            }
        }
});
Run("Only native captured images get the 1.4x size adjustment", () =>
{
    var original = still with { Assets = square.Assets };
    var main = original with { Samples = [new(0,.5f,.5f,"arrow",Asset:0)] };
    var library = style with { Library = [new(CursorCatalog.Id(square.Assets[0]),square.Assets[0])] };
    Draw(original,library);
    Near(Math.Sqrt(Area()/160),24,1.01);
    Draw(original,style);
    Near(Math.Sqrt(Area()/160),33.6,1.01);
    Draw(main,style with {OriginalPrimary=true});
    Near(Math.Sqrt(Area()/160),33.6,1.01);
    Check(Draw(main,style)==Draw(main,style with {UseReal=false}),"Designed primary changed size");
});
Run("Uniform motion covers every intervening pixel and has no sharp center", () =>
{
    const float speed = 3072;
    const double side = 24 * 1.4;
    foreach (float shutter in new[] { .05f, .2f, .4f, 1f, 2f })
    {
        Draw(square, style with { Blur = shutter });
        double travel = speed * .08 * shutter;
        int center = width / 2;
        var line = Enumerable.Range(0, width).Select(x => (int)target.GetPixel(x, height / 2).Alpha).ToArray();
        int span = line.Count(n => n > 0);
        Check(Math.Abs(span - (side + travel)) < 4, $"Expected swept width {side + travel}, got {span}");
        Check(!line.SkipWhile(n => n == 0).Take(span).Contains(0), "Gap inside shutter");
        int half = Math.Max(1, (int)(Math.Abs(travel - side) * .5) - 2);
        var plateau = line[(center - half)..(center + half)];
        Check(plateau.Max() - plateau.Min() <= 1, $"Core opacity {plateau.Min()}..{plateau.Max()}");
        Check(Math.Abs(Area() / (side * side * 160) - 1) < .05, $"Coverage changed at {shutter}: {Area()}");
        Console.WriteLine($"Shutter {shutter:F2}x: width {span}px, core {plateau.Min()}..{plateau.Max()}/255, alpha {Area():F0}");
    }
});
Run("A fast reversal exposes the turn instead of a sharp midpoint or an overshoot", () =>
{
    var look = style with { Smooth = 0, Blur = 2 };
    foreach (float y in new[] { .5f, .61f })
    {
        var turn = square with { Samples = [new(.42, .36f, .5f, "custom", Asset: 0),
            new(.50, .50f, .5f, "custom", Asset: 0), new(.58, .36f, y, "custom", Asset: 0)] };
        Draw(turn, look);
        Near(Area() / (33.6 * 33.6 * 160), 1, .08);
        for (int x = width / 2 - 248; x < width / 2; x++)
            Check(target.GetPixel(x, height/2).Alpha is > 0 and < 35, $"Gap or spike at {x}");
        Check(target.GetPixel(width / 2 + 24, height / 2).Alpha == 0, "Exposure crossed the turn");
    }
});
Run("The first pixel of a reversal does not shift the entire trail", () =>
{
    var look = style with { Smooth = 0, Blur = 2 };
    foreach (float back in new[] { .5f, .75f, 1f, 1.5f })
    {
        var turn = square with { Samples = [new(.42, .36f, .5f, "custom", Asset: 0),
            new(.50, .50f, .5f, "custom", Asset: 0), new(.58, .50f - back / width, .5f, "custom", Asset: 0)] };
        Draw(turn, look);
        Near(Coverage().X, 0, 1.25);
    }
});
Run("Asymmetric PNG keeps its hotspot through a stationary or moving click", () =>
{
    var look = style with { Smooth = 0, Blur = 2, Size = 5, Press = 1, Sharpness = 1 };
    Draw(still, look);
    var baseline = Coverage();
    foreach (bool movingClick in new[] { false, true })
    {
        float speed = movingClick ? 1.6f : 0;
        var press = still with { Samples = [new(.25, .5f - .25f * speed, .5f, "custom", false, 0),
            new(.55, .5f + .05f * speed, .5f, "custom", true, 0),
            new(.75, .5f + .25f * speed, .5f, "custom", true, 0)] };
        double s = ScaleAt(press, .5, look.Press, clip);
        // Integral of scale² and scale³ across a shutter centered on s.
        double radius = s - ScaleAt(press, .532, look.Press, clip);
        double meanArea = s * s + radius * radius / 3;
        double shift = s * (s * s + radius * radius) / meanArea;
        Draw(press, look);
        var actual = Coverage();
        Near(actual.Area / baseline.Area, meanArea, .06);
        Near(actual.X, baseline.X * shift, 1.25);
        Near(actual.Y, baseline.Y * shift, .75);
        if (!movingClick) Check(target.GetPixel(width / 2, height / 2).Red > 220);
    }
});
Run("A long shutter and a simultaneous press conserve the scaled sprite's coverage", () =>
{
    var drag = square with { Samples = [square.Samples[0], new(.55, .58f, .5f, "custom", true, 0),
        square.Samples[1] with { Down = true }] };
    var look = style with { Smooth = 0, Blur = 2, Press = 1, Size = 3.1f };
    double center = ScaleAt(drag, .5, look.Press, clip);
    double radius = center - ScaleAt(drag, .532, look.Press, clip);
    double side = 12 * 1.4 * look.Size;
    double expected = side * side * 160 * (center * center + radius * radius / 3);
    Draw(drag, look);
    Near(Area() / expected, 1, .08);
    for (int x = width / 2 - 200; x <= width / 2 + 200; x++)
        Check(target.GetPixel(x, height / 2).Alpha is > 8 and < 24, $"Gap or spike at {x}");
});
Run("Size is based on the visible frame with no preview floor", () =>
{
    foreach (int w in new[] { 384, 960, 1280, 1920, 3840 })
    {
        canvas.Clear(SKColors.Transparent);
        var frame = SKRect.Create((width - w) * .5f, height * .5f - w * .28125f, w, w * .5625f);
        painter.Draw(canvas, frame, SKRect.Create(1, 1),
            project with { Pointer = square, Cursor = style with { Size = 5 } }, .5, clip);
        double measured = Math.Sqrt(Area() / 160);
        Near(measured, 84 * w / 1920d, 1.01);
        Near(target.GetPixel(width / 2, height / 2).Alpha, 160, 1);
    }
});
Run("Off-axis motion keeps alpha and follows both velocity components", () =>
{
    var diagonal = square with { Samples = [new(.45, .46875f, .40625f, "custom", Asset: 0), new(.55, .53125f, .59375f, "custom", Asset: 0)] };
    Draw(diagonal, style);
    var stillArea = Area();
    Draw(diagonal, style with { Blur = 1 });
    Near(Area() / stillArea, 1, .03);
    for (int i = -42; i <= 42; i++)
    {
        var alpha = target.GetPixel(width / 2 + i, height / 2 + i).Alpha;
        Check(alpha > 8, $"Discontinuous diagonal exposure at {i}: {alpha}");
    }
    Check(target.GetPixel(width / 2 + 25, height / 2 - 25).Alpha == 0);
});
Run("Sway follows each velocity axis with a damped return", () =>
{
    PointerTrack Path(float x, float y) => new([new(0, .5f, .5f), new(.5, .5f + x, .5f + y), new(1, .5f + x, .5f + y)], [], []);
    float Angle(float x, float y, double t)
    {
        var motion = new EditedPointer();
        var velocity = motion.Velocity(project with {Pointer=Path(x,y)},t,.12,true);
        return Tilt(velocity,.8f,1920,1080);
    }
    float horizontal = Angle(.4f,0,.4);
    Near(Angle(-.4f,0,.4),-horizontal,.01);
    Check(Angle(0,.4f,.4) > 0 && Angle(0,.4f,.4) < horizontal && horizontal < 20);
    Check(Angle(.4f, 0, .54) > 0 && Angle(.4f, 0, .54) < Angle(.4f, 0, .4));
    Near(Angle(.4f, 0, 1), 0);
});
Run("Reverse seeks and cache churn give identical rendered pixels", () =>
{
    var settings = style with { Blur = .8f, Sharpness = .6f, Effect = "ripple" };
    var track = moving with { Clicks = [new(.48, .36f, .5f)] };
    var times = new[] { .448, .457, .475, .48, .494, .506, .535, .562, .8 };
    var expected = times.Select(t => Draw(track, settings, t)).ToArray();
    for (int i = 0; i < 44; i++)
    {
        var asset = Marker(new SKColor((byte)i, 225, 45));
        Draw(still with { Assets = [asset] }, settings);
    }
    for (int i = times.Length - 1; i >= 0; i--) Check(Draw(track, settings, times[i]) == expected[i]);
});
// Read premultiplied green to isolate the white outline from both the black
// fill and its shadow. The very first antialiased pixel may be only partly lit.
static (int X, int Y) MacArrowTip(SKPixmap pixels)
{
    var bytes = pixels.GetPixelSpan();
    for (int y = 0; y < pixels.Height; y++)
        for (int x = 0; x < pixels.Width; x++)
            if (bytes[y * pixels.RowBytes + 4 * x + 1] >= 32) return (x, y);
    throw new Exception("Missing macOS arrow outline");
}
Run("The macOS arrow's visible tip stays on the click through crop, press and release", () =>
{
    var click = new PointerTrack([new(0, .5f, .5f), new(.2, .5f, .5f, Down: true),
        new(.8, .5f, .5f), new(1.5, .5f, .5f)], [new(.2, .5f, .5f)], []);
    // The cropped anchor is 40% across both axes. Use expected output pixels
    // independent of the painter's own mapping and the glyph's atlas margins.
    foreach (var (crop, x, y) in new[] { (SKRect.Create(1, 1), width / 2, height / 2),
        (new SKRect(.25f, .25f, .875f, .875f), 768, 256) })
    foreach (var (size, blur) in new[] { (3.1f, 0f), (10f, 0f), (10f, 2f) })
    {
        var look = style with { Style = "macos", Size = size, Press = 1, Blur = blur };
        double At(double time)
        {
            (int X, int Y) Tip(bool shadow)
            {
                Draw(click, look with { Shadow = shadow }, time, crop);
                using var pixels = target.PeekPixels();
                var tip = MacArrowTip(pixels);
                Check(Math.Abs(tip.X - x) <= 1 && Math.Abs(tip.Y - y) <= 1,
                    $"{size}x at {time}s, blur {blur}, shadow {shadow}: tip {tip} vs ({x},{y})");
                return tip;
            }
            var plain = Tip(false);
            double area = Area();
            var shaded = Tip(true);
            Check(Math.Abs(plain.X - shaded.X) <= 1 && Math.Abs(plain.Y - shaded.Y) <= 1,
                $"Shadow shifted arrow tip from {plain} to {shaded}");
            return area;
        }
        double idle = At(.1), pressing = At(.15), down = At(.55), releasing = At(.91);
        Check(down < pressing && pressing < idle && down < releasing && releasing < idle);
        Near(At(1.2), idle, 1);
    }
});
Run("macOS and Tahoe share a white link hand anchored at the outlined fingertip", () =>
{
    var hand = still with { Samples = [new(0, .5f, .5f, "hand", Asset: 0)] };
    foreach (int scale in new[] { 1, 4, 10 })
    {
        var look = replaced with { Size = scale };
        string mac = Draw(hand, look with { Style = "macos" });
        Check(Draw(hand, look with { Style = "tahoe" }) == mac);
        SKColor At(int dx, int dy) => target.GetPixel(width / 2 + dx * scale, height / 2 + dy * scale);
        Check(At(0, -1).Alpha < 32 && At(0, 0) is { Alpha: > 200, Red: < 32 }, $"Hand tip at {scale}x");
        Check(At(0, 4) == SKColors.White && At(4, 18) == SKColors.White, $"Hand fill at {scale}x");
        Check(At(0, 25).Alpha < 32 && At(4, 25).Alpha > 128 && At(9, 25).Alpha < 32, $"Rounded palm at {scale}x");
    }
});
Run("Every family has three primaries and seven tool silhouettes with stable hotspots", () =>
{
    using var atlas = new CursorAtlas();
    string[] roles = [.. CursorCatalog.Primary, .. CursorCatalog.Tools];
    Check(CursorCatalog.Families.Length==5 && roles.Length==10);
    foreach (var family in CursorCatalog.Families)
    {
        var hashes = new HashSet<string>();
        foreach (string role in roles)
        {
            var key = Resolve(replaced with { Style=family }, role);
            Check(key.Shape==role && key.Style==family && key.Asset==null);
            Check(key.Origin == (CursorCatalog.IsMain(role) ? CursorOrigin.Main : CursorOrigin.Library));
            var icon = atlas.Get(key,0,false);
            using var pixels = icon.Image.PeekPixels();
            int x = (int)(-icon.Rect.Left * pixels.Width / icon.Rect.Width);
            int y = (int)(-icon.Rect.Top * pixels.Height / icon.Rect.Height);
            if (family == "macos" && role == "arrow")
            {
                var tip = MacArrowTip(pixels);
                Near(tip.X, x, 1);
                Near(tip.Y, y, 1);
            }
            else Check(pixels.GetPixelColor(x,y).Alpha>128,$"{family} {role} missing hotspot");
            Check(hashes.Add(Convert.ToHexString(SHA256.HashData(pixels.GetPixelSpan()))), $"{family} {role} repeated an unrelated shape");
            int minY=pixels.Height,maxY=0;
            var bytes=pixels.GetPixelSpan();
            for(int p=3;p<bytes.Length;p+=4)
            {
                if (bytes[p]<32) continue;
                int row=p/pixels.RowBytes, col=p%pixels.RowBytes/4;
                minY=Math.Min(row,minY);maxY=Math.Max(row,maxY);
                if(row==0 || row==pixels.Height-1 || col==0 || col==pixels.Width-1) throw new Exception($"{family} {role} clipped");
            }
            if (CursorCatalog.IsMain(role) && !(role=="arrow" && family=="dot"))
                Check((maxY-minY)/8f is >23 and <31, $"{family} {role} inconsistent height {(maxY-minY)/8f}");
            float density = icon.Image.Width/icon.Rect.Width;
            var shaded=atlas.Get(key,0,true);
            Check(shaded.Rect.Contains(icon.Rect) && shaded.Rect.Height>icon.Rect.Height);
            Near(shaded.Image.Width/shaded.Rect.Width,density);
            var at = still with { Samples=[new(0,.5f,.5f,role,Asset:0)] };
            var setting=style with { Style=family };
            var normal=Draw(at,setting);
            Check(normal!=Draw(at,setting with { Shadow=true }),$"{family} {role} shadow missing");
        }
    }
});
Run("Motion, blur and click response work on all families", () =>
{
    foreach(var family in CursorCatalog.Families)
    {
        var look = style with { Style=family, Size=3, Shadow=true };
        var drag = moving with { Samples=moving.Samples.Select(s=>s with {Shape="arrow"}).ToArray() };
        Check(Draw(drag,look)!=Draw(drag,look with {Blur=.65f}), family+" blur");
        var press = held with { Samples=held.Samples.Select(s=>s with {Shape="hand"}).ToArray() };
        Check(Draw(press,look,.28)!=Draw(press,look with {Press=0},.28), family+" press");
    }
    foreach(var look in new[]{style,replaced,style with {OriginalPrimary=true}})
    {
        var track=look.OriginalPrimary ? still with {Samples=[new(0,.5f,.5f,"arrow",Asset:0)]} : still;
        var baseline=Draw(track,look);
        var at=target.GetPixel(width/2,height/2);
        Check(baseline!=Draw(track,look with {Shadow=true}),"PNG shadow");
        Check(at==target.GetPixel(width/2,height/2),"PNG shadow moved hotspot");
    }
});
if (args.Contains("--proof"))
{
    using var atlas = new CursorAtlas();
    string[] roles=[.. CursorCatalog.Primary, .. CursorCatalog.Tools];
    using var board = new SKBitmap(210 + roles.Length * 102, 636);
    using var dest = new SKCanvas(board);
    using var ink = new SKPaint { IsAntialias=true };
    using var face = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
    using var font = new SKFont(face,18);
    dest.Clear(new SKColor(20,21,24));
    string[] names=["macOS","Tahoe","Inverted Tahoe","Dot","Figma"];
    string[] headings=["Arrow","Text","Hand","Cross","Move","E–W","N–S","NW–SE","NE–SW","Up"];
    for(int row=0;row<names.Length;row++)
    {
        float y=120+row*111;
        ink.Color=new(242,243,247);
        dest.DrawText(names[row],26,y+6,SKTextAlign.Left,font,ink);
        for(int j=0;j<roles.Length;j++)
        {
            float x=227+j*102;
            if(row==0)
            {
                ink.Color=new(179,182,195);
                dest.DrawText(headings[j],x,49,SKTextAlign.Center,font,ink);
            }
            ink.Color=new(55,58,66);
            dest.DrawRoundRect(x-48,y-50,96,100,11,11,ink);
            var glyph=atlas.Get(Resolve(style with { Style=CursorCatalog.Families[row] },roles[j]),0,true);
            var box=glyph.Rect;
            const float zoom = 2.48f;
            float tipX= j==0 && row!=3 ? (row==4?10:6.5f) : j==2 ? 2.5f : 0;
            float tipY= j==0 && row!=3 || j==2 || j==9 ? 12:0;
            dest.DrawImage(glyph.Image,SKRect.Create(x+(box.Left-tipX)*zoom,y+(box.Top-tipY)*zoom,
                box.Width*zoom,box.Height*zoom),new SKSamplingOptions(SKFilterMode.Linear));
        }
    }
    using var png=board.Encode(SKEncodedImageFormat.Png,100);
    Directory.CreateDirectory("artifacts/qa");
    File.WriteAllBytes("artifacts/qa/Cursors.png",png.ToArray());
}
if (benchmarkOnly || args.Contains("--benchmark"))
{
    var scene = project with { Pointer = moving, Cursor = style with { Size = 3.1f, Blur = .4f, Sway = .8f } };
    var strong = scene with { Cursor = scene.Cursor with { Blur = 2, Shadow = true } };
    var drag = strong with { Pointer = moving with
    {
        Samples = [moving.Samples[0], new(.35, .26f, .5f, "custom", true, 0),
            new(.48, .468f, .5f, "custom", false, 0), moving.Samples[1]]
    } };
    foreach (var (name, sample) in new[] { ("0.4x", scene), ("2x + shadow", strong), ("2x + shadow + click", drag) })
    foreach (int w in new[] { 1280, 1920, 3840 })
    {
        using var surface = new SKBitmap(w, w * 9 / 16, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var output = new SKCanvas(surface);
        void Paint(int i) => painter.Draw(output, SKRect.Create(w, surface.Height), SKRect.Create(1, 1), sample, .31 + i % 100 * .003, clip);
        for (int i = 0; i < 50; i++) Paint(i);
        var timer = System.Diagnostics.Stopwatch.StartNew();
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 300; i++) Paint(i);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Console.WriteLine($"Cursor only {name} {w}x{surface.Height}: {timer.Elapsed.TotalMilliseconds / 300:F3} ms/frame, {bytes / 300} managed B/frame");
    }
    if (benchmarkOnly) return 0;
}
Console.WriteLine($"MioStudio pointer: {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
