using MioStudio.Core;
using MioStudio.Rendering;
using SkiaSharp;

// Synthetic, reproducible camera trajectory checks. No user media required.
var stage = new Project
{
    Width = 1920, Height = 1080, Source = "generated", Fps = 60,
    Clips = [new(0, 10)], SourceDuration = 10, Scene = new() { Padding = 0, Radius = 0 }
};
var lens = new Camera();
CameraPose At(Project p, double time) => lens.At(p, time, 1920, 1080);
int passed = 0;
void Check(bool condition, string label)
{
    if (!condition) throw new InvalidOperationException(label);
    passed++;
}
var standard = stage with { Zooms = [new(2, 6, 2, Follow: false)] };
ZoomContinuity.Run(stage, Check);
FollowMotion.Run(stage, Check);
TunedMotion.Run(stage, Check);
Check(At(standard, 1.98).Scale == 1 && At(standard, 2).Scale == 1, "No zoom before the clip");
Check(At(standard, 2.322575).Scale is > 1.4f and < 1.43f, "Damped entry timing");
Check(At(standard, 6).Scale == 1 && At(standard, 8).Scale == 1, "Release finishes inside the layer");
var asymmetric = stage with { Zooms = [new(2, 6, 3, Follow: false, Transition: .5f, ExitTransition: 1.25)] };
var curve = new ZoomCurve(asymmetric);
Check(curve.At(2) == 1 && curve.At(2.5) == 3 && curve.At(4.75) == 3 && curve.At(6) == 1,
    "Asymmetric curve meets all four points exactly");
Check(Enumerable.Range(0, 960).All(i => curve.At(i / 120d) == At(asymmetric, i / 120d).Scale),
    "Planned and rendered scale diverged");

// Independent small-step integration of the continuous target curve. Compare
// every 60 Hz sample to the sparse closed-form evaluator used by the renderer.
double Curve(double t)
{
    if (t <= 0) return 0;
    if (t >= 1) return 1;
    double lo = 0, hi = 1;
    for (int j = 0; j < 21; j++)
    {
        double s = (lo + hi) / 2, v = 1 - s;
        if (3 * s * v * (.16 * v + .3 * s) + s * s * s > t) hi = s;
        else lo = s;
    }
    return 1 - Math.Pow(1 - (lo + hi) / 2, 3);
}
double value = 0, speed = 0, error = 0;
const int hz = 12000;
var reference = new List<(double Time, double Value)>();
for (int i = 0; i < hz * 1.522575; i++)
{
    double t = i / (double)hz;
    if (i % (hz / 60) == 0) reference.Add((t, value));
    double goal = Curve(t / 1.522575);
    speed += (100 * (goal - value) - 21 * speed) / hz;
    value += speed / hz;
}
// The reference and renderer must both end at exactly the selected scale.
foreach (var (t, amplitude) in reference)
{
    error = Math.Max(error, Math.Abs(At(standard, 2 + t).Scale - 1 - amplitude / value));
    error = Math.Max(error, Math.Abs(At(standard, 6 - 1.01505 + t * 2 / 3).Scale - 2 + amplitude / value));
}
Check(error < .001, $"Damped zoom differs from reference by {error:F6}");
foreach (float transition in new[] { .20f, .57f, 1.522575f })
{
    var pulse = stage with { Zooms = [new(2, 3, 2, Follow: false, Transition: transition)] };
    var samples = Enumerable.Range(0, 300).Select(i => At(pulse, i / 60d).Scale).ToArray();
    Check(samples.Max() is > 1.94f and <= 2.00001f, "Weak or overshooting short zoom");
    var (a, b) = pulse.Zooms[0].Timing;
    var fullLength = (pulse.Zooms[0] with { End = 8 }).Timing;
    Check((a, b) == fullLength && samples[0] == 1 && samples[^1] == 1, "Short zoom changed the clock");
    int peakFrame = Array.IndexOf(samples, samples.Max());
    Check(Enumerable.Range(1, samples.Length - 1).All(i =>
        i <= peakFrame ? samples[i] >= samples[i - 1] : samples[i] <= samples[i - 1]), "Short zoom reversed");
}
var chain = stage with { Zooms = [new(1, 3, 2, Follow: false), new(4.35, 7, 3, Follow: false)] };
Check(At(chain, 3.675).Scale is > 2.49f and < 2.51f && At(chain, 3.75).Scale > At(chain, 3.6).Scale,
    "Connected shutter advances through the middle of the gap");
Check(At(chain with { Camera = new(Connect: false) }, 3.65).Scale < 1.05, "Connection toggle");
var separated = chain with { Zooms = [chain.Zooms[0], chain.Zooms[1] with { Start = 4.351 }] };
Check(At(separated, 3.65).Scale < 1.05, "Connection gap limit");
var dense = chain with
{
    Camera = new(Connect: false),
    Zooms = Enumerable.Range(0, 100).Select(i => new ZoomClip(i * .04, (i + 1) * .04, 3, Transition: .06f)).ToArray()
};
Check(Enumerable.Range(0, 400).All(i => At(dense, i * .01).Scale is >= 1 and <= 3.001f), "Short cuts");
var actions = stage with
{
    Pointer = new([], [new(1, .4f, .5f), new(3.5, .6f, .5f), new(6.001, .2f, .4f)], [])
};
var suggested = Camera.Suggest(actions);
Check(suggested.Length == 1 && suggested[0] is { Start: .5, End: 6.501, Scale: 1.5f }, "No one-second tail after a click cluster");
var sparse = stage with
{
    Clips = [new(0,26.44875)], SourceDuration = 26.44875,
    Pointer = new([new(1.814,.1f,.1f,Down:true), new(6.99,.7f,.3f)],
        new[]{1.814,12.2589,13.5809,14.1079,14.4635,16.5575,19.9052,22.5432,25.3799}
            .Select(t => new ClickEvent(t,.1f,.1f)).ToArray(), [])
};
var shots = Camera.Suggest(sparse);
Check(shots.Length == 3 && Math.Abs(shots[^1].Start-19.4052)<1e-5 && Math.Abs(shots[^1].End-25.8799)<1e-5,
    "Sparse tail clicks should produce one continuous follow shot");
foreach (var mode in Enum.GetValues<MotionMode>())
{
    var p = (sparse with {Zooms=shots}).WithMotion(mode);
    var signal = new ZoomCurve(p);
    Check(Enumerable.Range(0,180).All(i => signal.At(21.4+i/60d)==1.5 && At(p,21.4+i/60d).Scale==1.5),
        "Zoom briefly reset between sparse clicks");
    var pinned = asymmetric.Zooms[0];
    Check(pinned.TimingFor(mode)==pinned.Timing, "Preset moved manual durations");
    var z = standard.Zooms[0];
    var timings = z.TimingFor(mode);
    Check(z.WithTiming(true,.29,mode).TimingFor(mode).Out==timings.Out, "Dragging entry moved exit");
}
var edgeClicks = stage with { Pointer = new([], [new(.01,.15f,.4f), new(3.17,.2f,.45f), new(9.97,.3f,.2f)], []) };
var windows = Camera.Suggest(edgeClicks);
Check(windows.Length==2 && windows.All(z=>z.Start>=0 && z.End<=10 && z.End-z.Start>=3.19) &&
    windows[0].End<windows[1].Start, "Padding must not shorten boundary shots or create overlapping ramps");
var soft = standard.WithMotion(MotionMode.LegacySmooth);
var fast = standard.WithMotion(MotionMode.Responsive);
Check(At(soft,2.36).Scale < At(standard,2.36).Scale && At(standard,2.36).Scale < At(fast,2.36).Scale &&
    soft.Cursor.Smooth > standard.Cursor.Smooth && standard.Cursor.Smooth > fast.Cursor.Smooth,
    "Presets must change camera and pointer together");
Check(standard.WithMotion(MotionMode.Smooth)==standard, "Renamed preset must keep former Focused parameters");
var quick = standard.WithMotion(MotionMode.Fast);
var direct = (stage with
{
    Zooms = [new(0, 3, 2.22f, .41f, .36f, false), new(3, 6, 1.61f, .57f, .62f, false)]
}).WithMotion(MotionMode.Fast);
var quickSignal = new ZoomCurve(quick);
var directSignal = new ZoomCurve(direct);
Check(quick.Zooms[0].TimingFor(MotionMode.Fast) == (1d, 1d), "Fast uses equal one-second ramps");
var firstPose = At(direct, 2.5);
var secondPose = At(direct, 4.1);
double HalfTime(ZoomCurve signal, double start)
{
    double lo = 0, hi = 2;
    for (int i = 0; i < 30; i++)
    {
        double mid = (lo + hi) * .5;
        if (signal.At(start + mid) >= 1.5) hi = mid;
        else lo = mid;
    }
    return hi;
}
double panStart = 3 - HalfTime(quickSignal, 2);
// Independent measurements of progress from three 60 fps transitions.
(double Time, double Progress)[] readings = [(0,0),(.05,.0652),(.10,.2593),(.15,.5068),
    (.20,.6960),(.25,.8126),(.30,.8840),(.40,.9557),(.50,.9832),(.60,.9931),(.75,.9984),(1,1)];
double peak = 0;
foreach (var (t, expected) in readings)
{
    var entering = At(quick, 2 + t);
    var leaving = At(quick, 5 + t);
    var bridge = At(direct, panStart + t);
    var progress = (firstPose.Scale - bridge.Scale) / (firstPose.Scale - secondPose.Scale);
    peak = Math.Max(peak, Math.Max(Math.Abs(entering.Scale - 1 - expected),
        Math.Max(Math.Abs(2 - leaving.Scale - expected), Math.Abs(progress - expected))));
    Check(entering.Scale == quickSignal.At(2 + t) && leaving.Scale == quickSignal.At(5 + t) &&
        bridge.Scale == directSignal.At(panStart + t), "Fast timing, joined pan and render agree");
    var offset = new SKPoint(float.Lerp(firstPose.Offset.X, secondPose.Offset.X, progress),
        float.Lerp(firstPose.Offset.Y, secondPose.Offset.Y, progress));
    Check((bridge.Offset - offset).Length < .00001, "Pan and zoom must arrive together");
}
Check(peak < .0025, $"Fast calibration drifted by {peak}");
Console.WriteLine($"Fast reference timing: maximum absolute progress error {peak:F6}");
foreach (double length in new[] {.04, .12, .30, .50, .73, 1.38, 1.9, 2.49, 2.5})
{
    var z = new ZoomClip(0, length, 2);
    var testCurve = new ZoomCurve(quick with { Zooms=[z] });
    var (rise, fall) = z.TimingFor(MotionMode.Fast);
    float previous = 1;
    for(int j=0; j<=200; j++)
    {
        var next = testCurve.At(j * rise / 200);
        Check(next >= previous - .000001 && next <= 2.000001 &&
            Math.Abs(next - quickSignal.At(2 + j * rise / 200)) < .00001 &&
            Math.Abs(next + testCurve.At(Math.Max(rise, length - fall) + j * fall / 200) - 3) < .00001,
            "Layer length changed Fast response or the direction of travel");
        previous = next;
    }
}
var last = 1f;
for (int i = 0; i <= 1000; i++)
{
    float scale = quickSignal.At(2 + i / 1000d);
    Check(scale >= last && scale <= 2, "Fast entry reversed or overshot");
    last = scale;
}
foreach (double t in new[]{.001,5,9.99})
{
    var single = stage with {Pointer=new([], [new(t,.2f,.5f)], [])};
    var z = Camera.Suggest(single).Single();
    Check(z.Start >= 0 && z.End <= 10 && z.Start <= t && z.End >= t && z.End-z.Start >= 3.19,
        "Short isolated action near recording edge");
    Check(Camera.Suggest(single with {Clips=[new(0,1)]}).Length==0,"No automatic zoom burst in a one-second recording");
}

// A narrow bright target moving under a pure pan must expose one continuous
// streak. Count any dark holes and reject an anomalously sharp middle sample.
var pan = stage with
{
    Zooms = [new(0, 6, 2)],
    Pointer = new([new(0, .5f, .5f), new(2.999, .5f, .5f), new(3, .74f, .5f)], [], [])
};
const int width = 960, height = 540;
var pose = lens.At(pan, 3.1, width, height);
using var shutter = new CameraShutter();
using var dst = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
using var ink = new SKPaint { Color = SKColors.White };
int MeasurePan(float amount)
{
    var surface = shutter.Begin(lens, pose, 3.1, width, height, amount) ?? throw new Exception("Missing shutter");
    surface.Clear(SKColors.Black);
    surface.DrawRect(width / 2, 0, 2, height, ink);
    shutter.Resolve(dst);
    var row = Enumerable.Range(0, width).Select(x => (int)dst.GetPixel(x, height / 2).Red).ToArray();
    int start = Array.FindIndex(row, a => a > 3), end = Array.FindLastIndex(row, a => a > 3);
    Check(end - start > 10 && row[start..end].Min() > 2, "Blur is discontinuous");
    Check(row.Max() < 70 && Math.Abs(row.Sum() - 510) < 40, "Sharp core or energy loss");
    return end - start + 1;
}
int normal = MeasurePan(2), medium = MeasurePan(3.5f), extended = MeasurePan(CameraStyle.MaxBlur);
Check(extended > normal * 1.6 && normal < medium && medium < extended, "Exposure does not extend above 2x");
Check(shutter.Begin(lens, pose, 3.1, width, height, 0) == null, "Shutter bypass");
Console.WriteLine($"MioStudio camera: {passed} passed, peak zoom error {error:F6}, pan width 2x {normal}px, 5x {extended}px");
