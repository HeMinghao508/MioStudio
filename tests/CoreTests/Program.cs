using System.Globalization;
using MioStudio.Core;
using static MioStudio.Core.Editing;

if (args.Contains("--pointer-benchmark")) return PointerBenchmark.Run();

int passed = 0, failed = 0;
Run("Settings and menu options use the same limits", () =>
{
    var p = new Preferences { CaptureFps = 12, PreviewRate = -1, PreviewDivisor = 3, PreviewWidth = 0,
        InterfaceScale = 400, Countdown = 19, Theme = "unknown" };
    p.Normalize();
    Check(p is { CaptureFps: 60, PreviewRate: 60, PreviewDivisor: 0, PreviewWidth: 160,
        InterfaceScale: 135, Countdown: 3, Theme: "dark" });
    foreach (int fps in Preferences.PreviewRates)
    {
        p.PreviewRate = fps;
        p.Normalize();
        Check(p.PreviewRate == fps);
    }
});
void Run(string name, Action test)
{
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
static void Near(double actual, double expected) =>
    Check(Math.Abs(actual - expected) < 1e-8, $"Expected {expected}, got {actual}");
static void Throws<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}");
}

// All generated assets live under this test's bin directory. Never touch the
// application settings, recent items, recovery file, or a user's recording.
string folder = Path.Combine(AppContext.BaseDirectory, $"core-{Guid.NewGuid():N}");
AppContext.SetData("MioStudio.Profile", folder);
AppContext.SetData("MioStudio.Videos", Path.Combine(folder, "Videos"));
Run("Portable recordings and recovery use the isolated profile", () =>
{
    Check(ProjectStore.Home == folder && ProjectStore.Videos == Path.Combine(folder, "Videos"));
    Check(ProjectStore.Recovery == Path.Combine(folder, "recovery.miostudio"));
});
string media = Path.Combine(folder, "片段 1.mp4");
string pointer = Path.Combine(folder, "位置.gz");
string saved = Path.Combine(folder, "示例.miostudio");
var p = new Project
{
    Source = media, SourceDuration = 25, Width = 1920, Height = 1080, Fps = 60,
    // Output spans are 0–4, 4–8 and 8–14. Source seconds have gaps.
    Clips = [new(1, 5), new(8, 16, 2), new(20, 23, .5)],
    Captions = [new(1, 3, "甲"), new(4.5, 6, "B"), new(7, 8.5, "C"), new(9, 11, "D")],
    Zooms = [new(2, 6), new(9, 11)],
    Annotations = [new(5, 7, "arrow")],
    Audio = [new(media, 3, 2, 14, .75, 2)]
};
Item middle = new(Lane.Video, 1), label = new(Lane.Caption, 1), sound = new(Lane.Sound, 0);

Run("Speech review protects clicks, ongoing drags, ordinary taps and shortcuts in edited time", () =>
{
    var source = p with
    {
        Pointer = new([new(8.2,.1f,.1f, Down:true), new(10,.2f,.1f)],
            [new(1.5,.2f,.2f), new(4,.1f,.2f)], [new(21.5,"Ctrl")]) { Taps = [13] }
    };
    var plan = new SpeechReview(source, [(.4, .7), (2, 3), (4.5, 4.9), (5, 5.2), (6, 7), (11, 12)]);
    Check(plan.Protected == 4 && plan.Count == 2);
    Check(plan.Chosen().SequenceEqual([(2d,3d),(5d,5.2)]));
    Near(plan.Removed, 1.2);
    plan.Select(0, true);
    plan.Select(1, false);
    Check(plan.Protected == 3 && plan.Count == 2 && !plan.Trims(1));
    Near(plan.Removed, .5);
    Check(plan.Matches(source with { Volume = 0 }) && !plan.Matches(source with { Clips = [new(0, 5)] }));
    Throws<InvalidOperationException>(() => plan.Listen(p, 0, true));
    var all = plan.Listen(source, null, true);
    var before = plan.Listen(source, 1, false);
    var after = plan.Listen(source, 1, true);
    Check(ReferenceEquals(before.Model, source) && ReferenceEquals(all.Model.Audio, source.Audio));
    Near(before.Start, .75);
    Near(before.End, 4.25);
    Near(all.Model.Duration, 13.5);
    Near(after.Model.Duration, 12.5);
    Near(after.OriginalTime(1.7), 3);
    Near(all.OriginalTime(4.7), 5.2);
    Near(all.OriginalTime(.1), .1);
    Near(all.OriginalTime(.4), .7);
    Check(plan.Count == 2 && !plan.Trims(1));
    var repeat = source with { Clips = [new(1,2), new(1,2,.5)] };
    Check(new SpeechReview(repeat, [(.4,.6), (1.9,2.1)]).Protected == 2);
});
Run("Validate source-time voice regions and music reduction", () =>
{
    var valid = new MusicDucking(true, false, [new(0,1),new(1,4)]);
    ProjectValidation.Validate(p with { Ducking = valid });
    foreach (var bad in new[] { valid with { Regions = null! }, valid with { Regions = [] },
        valid with { Regions = [new(0,2),new(1,3)] }, valid with { Regions = [new(0,26)] },
        valid with { Regions = [new(double.NaN,4)] }, valid with { ReductionDb = -3 }, valid with { ReductionDb = 31 } })
        Throws<InvalidDataException>(() => ProjectValidation.Validate(p with { Ducking = bad }));
});
Run("Clip boundaries and endpoint clamping", () =>
{
    Near(p.Duration, 14);
    Near(p.StartOf(2), 8);
    Check(p.Locate(-2) == (0, 1) && p.Locate(4) == (1, 8) && p.Locate(8) == (2, 20));
    Near(p.SourceTime(5), 10);
    Near(p.SourceTime(11), 21.5);
    Near(p.SourceTime(99), 23);
});
Run("Long timelines preserve exact boundaries across seeks, style changes and speed edits", () =>
{
    var longEdit = p with { Clips = Enumerable.Range(0, 12_000)
        .Select(i => new VideoClip(i % 8, i % 8 + .25, i % 2 == 0 ? 1 : 2)).ToArray() };
    var styled = longEdit with { Volume = .5 };
    double at = 0;
    for (int i = 0; i < longEdit.Clips.Length; i++)
    {
        Near(styled.StartOf(i), at);
        Check(longEdit.Locate(at) == (i, longEdit.Clips[i].In));
        if (i > 0) Check(longEdit.Locate(at - 1d / 48000).Index == i - 1);
        at += longEdit.Clips[i].Duration;
    }
    var edited = Speed(longEdit, 0, 2);
    Near(edited.Duration, at - .125);
    Near(longEdit.Duration, at);
    Near(styled.StartOf(12_000), at);
    Near(longEdit.StartOf(-1), 0);
    Check(longEdit.Locate(.125).Index == 0 && edited.Locate(.125).Index == 1);
});
Run("Every lane has unique identities", () =>
{
    var spans = p.Spans().ToArray();
    Check(spans.Length == 11 && spans.DistinctBy(s => s.Id).Count() == spans.Length);
    Check(spans.All(s => s.Start >= 0 && s.End <= p.Duration && s.End > s.Start));
});
Run("Cropping never changes the original or chosen output aspect", () =>
{
    var portrait = p with { Width = 1080, Height = 1920 };
    foreach (var source in new[] { p, portrait })
    foreach (var ratio in new[] { 0d, 1, 9d / 16, 4d / 3 })
    {
        var canvas = source with { Scene = new() { Aspect = ratio } };
        Near(canvas.Aspect, ratio == 0 ? (double)source.Width / source.Height : ratio);
        foreach (var scene in new[]
        {
            canvas.Scene with { CropLeft = .25f, CropRight = .25f },
            canvas.Scene with { CropTop = .13f, CropBottom = .29f, CropRight = .02f },
            canvas.Scene with { CropTop = .75f, CropLeft = .8f }
        })
        {
            var cropped = source with { Scene = scene };
            Near(cropped.Aspect, canvas.Aspect);
            Check(cropped.OutputSize(720) == canvas.OutputSize(720));
            Check(cropped.OutputSize(1080) == canvas.OutputSize(1080));
        }
    }
    Check(p.OutputSize(1080) == (1920, 1080) && portrait.OutputSize(1080) == (1080, 1920));
});
Run("Aspect changes preserve shape, video-relative position and the editable bounds", () =>
{
    var drawing = p with
    {
        Scene = p.Scene with { CropLeft = .2f, CropTop = .09f, Padding = .12f },
        Annotations = [
            new(1, 3, "ellipse", X: .62f, Y: .39f, Width: .09f, Height: .16f),
            new(1, 4, "arrow", X: .44f, Y: .64f, Width: .23f, Height: .11f) { ReverseY = true },
            new(2, 5, "rect", X: .36f, Width: .17f, Height: .19f),
            new(2, 5, "text", "Label"), new(2, 5, "blur"), new(2, 5, "spotlight")
        ]
    };
    var next = drawing;
    foreach (var ratio in new[] { 1d, 9d/16, 4d/3, 21d/9, .8, 0 })
    {
        next = next.WithAspect(ratio);
        foreach (var (a, b) in drawing.Annotations.Zip(next.Annotations))
        {
            Check(Math.Abs(a.Width * drawing.Aspect / a.Height - b.Width * next.Aspect / b.Height) < 1e-6);
            Check(Math.Abs((a.X - .5) / a.Width - (b.X - .5) / b.Width) < 1e-5);
            Check(Math.Abs((a.Y - .5) / a.Height - (b.Y - .5) / b.Height) < 1e-5);
            Check(b.ReverseY == a.ReverseY && b.Size == a.Size && b.Start == a.Start && b.End == a.End);
        }
    }
    Check(next.Annotations.SequenceEqual(drawing.Annotations), "Returning to Original lost precision");
    var square = drawing.WithAspect(1);
    var moved = square.Annotations[0] with { X = .45f, Height = .1f };
    var edited = square with { Annotations = [moved] };
    Check(edited.WithAspect(0).Annotations[0].X < .5f, "A later move was discarded");
    var pasted = Editing.Paste(square, drawing, [new(Lane.Mark, 1)], 6, out var added);
    Check(added.Length == 1 && pasted.Annotations[^1] == (square.Annotations[1] with { Start = 6, End = 9 }));
});
Run("Padding, aspect, presets and paste keep marks aligned with the fitted recording", () =>
{
    var original = p with
    {
        Scene = p.Scene with { Padding = .08f, CropLeft = .2f, CropTop = .09f },
        Annotations = [
            new(1, 3, "arrow", X: .65f, Y: .39f, Width: .16f, Height: .1f) { ReverseX = true },
            new(2, 5, "blur", X: .4f, Y: .6f), new(1, 4, "spotlight", X: .36f, Y: .45f)
        ]
    };
    var first = original.Annotations.ToArray();
    var from = original.FittedVideo(original.Aspect, 1);
    var padded = original.WithPadding(.24f);
    Check(padded.Scene == (original.Scene with { Padding = .24f }) && padded.Annotations != original.Annotations);
    Check(padded.WithPadding(.24f).Annotations == padded.Annotations && first.SequenceEqual(original.Annotations));
    foreach (var next in new[] { padded, padded.WithAspect(9d / 16), original.WithAspect(1).WithPadding(.18f) })
    {
        var to = next.FittedVideo(next.Aspect, 1);
        double sx = to.Width / next.Aspect / (from.Width / original.Aspect), sy = to.Height / from.Height;
        foreach (var (a, b) in first.Zip(next.Annotations))
        {
            Check(Math.Abs(b.X - .5 - (a.X - .5) * sx) < 1e-6 && Math.Abs(b.Y - .5 - (a.Y - .5) * sy) < 1e-6);
            Check(Math.Abs(b.Width - a.Width * sx) < 1e-6 && Math.Abs(b.Height - a.Height * sy) < 1e-6);
            Check((b with { X = a.X, Y = a.Y, Width = a.Width, Height = a.Height, OriginalFrame = null }) == a);
        }
        Check(StylePreset.Take(next).Apply(original).Annotations.SequenceEqual(next.Annotations));
        var pasted = Paste(next, original, [new(Lane.Mark, 0)], 6, out var added);
        Check(added.Length == 1 && pasted.Annotations[^1] == (next.Annotations[0] with { Start = 6, End = 8 }));
    }
    var history = new History(original);
    history.Commit(padded, "padding");
    history.Undo();
    Check(history.Current == original && history.Current.Annotations.SequenceEqual(first));
    history.Redo();
    Check(history.Current == padded);
});
Run("Padding reverses precisely after repeated drags, clamping and later mark edits", () =>
{
    var original = p with { Scene = p.Scene with { Padding = .28f },
        Annotations = [new(1, 4, "rect", X: .09f, Y: .91f, Width: .14f, Height: .12f)] };
    var next = original.WithPadding(0);
    var edge = next.Annotations[0];
    Check(edge.X >= edge.Width / 2 && edge.Y + edge.Height / 2 <= 1.000001);
    for (int i = 0; i < 100; i++) next = next.WithPadding((i * 17 % 28) / 100f);
    Check(next.WithPadding(.28f).Annotations.SequenceEqual(original.Annotations));
    var moved = next.Annotations[0] with { X = .6f, Y = .45f, Width = .11f };
    var edited = next with { Annotations = [moved] };
    var result = edited.WithPadding(.28f);
    Check(result.Annotations[0].X > .5f && result.Annotations[0].Y < .5f, "A later move was discarded");
    Check(result.WithPadding(next.Scene.Padding).Annotations[0] == (moved with { OriginalFrame = null }));
});
Run("Legacy appearances leave framing alone, explicit original and full frame clear it", () =>
{
    var preset = new StylePreset(Scene: new() { Background = "wallpaper", Wallpaper = "NightDunes" });
    var target = p with { Scene = new() { Background = "image", ImagePath = media, Aspect = 1, CropLeft = .2f } };
    Check(preset.Apply(target).Scene is { Background: "wallpaper", Wallpaper: "NightDunes", ImagePath: null, Aspect: 1, CropLeft: .2f });
    var reset = StylePreset.Take(p).Apply(target);
    Check(reset.Scene is { Aspect: 0, CropLeft: 0, CropAspect: null } && reset.Aspect == p.Aspect);
    foreach (var invalid in new[] { p.Scene with { Aspect = -2 }, p.Scene with { CropRight = .8f, CropLeft = .2f },
        p.Scene with { CropTop = -.1f }, p.Scene with { CropAspect = 500 } })
        Check(StylePreset.Take(p with { Scene = invalid }).Apply(target).Scene is { Aspect: 1, CropLeft: .2f });
});
Run("Fixed crops preserve the lower left, relative size and lock on different recordings", () =>
{
    const double fourThree = 4d / 3;
    var scene = new SceneStyle { Aspect = fourThree, CropAspect = fourThree, CropRight = .5f, CropTop = .4f };
    var source = p with { Width = 2560, Height = 1600, Scene = scene };
    var preset = StylePreset.Take(source, "左下角");
    var same = preset.Apply(p with { Width = 1280, Height = 800 });
    Check(same.Scene == scene && same.OutputSize(1080) == (1440, 1080));
    foreach (var target in new[] { p, p with { Width = 1080, Height = 1920 } })
    {
        var result = preset.Apply(target);
        var s = result.Scene;
        Check(s is { CropLeft: 0, CropBottom: 0, CropAspect: fourThree } && s.ValidCrop);
        Check(Math.Abs(1 - Math.Min(s.CropTop, s.CropRight) - .6) < 1e-6);
        Check(Math.Abs(target.Width * (1d - s.CropRight) / (target.Height * (1d - s.CropTop)) - fourThree) < 1e-6);
        Check(result.Aspect == fourThree && result.Clips == target.Clips && result.Source == target.Source);
        var before = target.Annotations[0];
        var after = result.Annotations[0];
        Check(Math.Abs(before.Width * target.Aspect / before.Height - after.Width * result.Aspect / after.Height) < 1e-6);
        Check(preset.Apply(result).Scene == result.Scene);
    }
    var free = scene with { CropAspect = null, CropTop = .31f, CropLeft = .04f, CropBottom = .12f };
    Check(StylePreset.Take(source with { Scene = free }).Apply(p).Scene == free);
    var max = scene with { CropRight = 1f / 6, CropTop = 0 };
    Check(StylePreset.Take(source with { Scene = max }).Apply(p).Scene is
        { CropLeft: 0, CropRight: .25f, CropTop: 0, CropBottom: 0 });
});
Run("Only legacy ratio names recover the largest lower-left rectangle", () =>
{
    var legacy = new StylePreset(Scene: new(), Name: "4比3");
    var recovered = legacy.RestoreLegacyFraming();
    var wide = recovered.Apply(p with { Width = 2560, Height = 1600 });
    var tall = recovered.Apply(p with { Width = 1080, Height = 1920 });
    Check(wide.Scene is { CropLeft: 0, CropRight: 1f / 6, CropTop: 0, CropBottom: 0 } && wide.Aspect == 4d / 3);
    Check(tall.Scene is { CropLeft: 0, CropRight: 0, CropBottom: 0 } && Math.Abs(tall.Scene.CropTop - .578125) < 1e-6);
    Check(recovered.RestoreLegacyFraming() == recovered);
    Check(!(legacy with { Name = "4比3 演示" }).RestoreLegacyFraming().IncludesFraming);
    var original = StylePreset.Take(p, "4比3");
    Check(original.RestoreLegacyFraming() == original);
    var explicitCrop = StylePreset.Take(wide with { Scene = wide.Scene with
        { CropLeft = 1f/6, CropRight = 0 } }, "4比3");
    Check(explicitCrop.RestoreLegacyFraming().Apply(wide).Scene is { CropLeft: 1f/6, CropRight: 0 });
});
Run("Export dimensions are even and bounded", () =>
{
    foreach (var aspect in new[] { .05, .75, 1, 1.333, 2.39, 20 })
    {
        var (w, h) = (p with { Scene = new() { Aspect = aspect } }).OutputSize(8191);
        Check(w is >= 2 and <= 8192 && h is >= 2 and <= 8192 && w % 2 == 0 && h % 2 == 0);
        Near(Math.Max(w, h), 8192);
    }
});
Run("Annotation styles transfer stroke or font size without moving or resizing marks", () =>
{
    var arrow = new Annotation(0, 2, "arrow", Size: 8) { Glow = .64f, Shadow = .72f, ReverseX = true };
    var text = new Annotation(3, 4, "text", "Caption", .14f, .23f, .17f, .1f, Size: 91);
    var shape = new Annotation(6, 7, "rect", Size: 3) { Rounded = true };
    var lineLook = AnnotationLook.Take(arrow);
    var typeLook = AnnotationLook.Take(text);
    Check(lineLook.Apply(shape) == (shape with { Size = 8, Glow = .64f, Shadow = .72f }));
    Check(lineLook.Apply(text) == (text with { Glow = .64f, Shadow = .72f }));
    Check(typeLook.Apply(shape) == shape);
    var title = new Annotation(5, 9, "text", "A", Size: 30);
    Check(typeLook.Apply(title) == (title with { Size = 91 }));
    Check(AnnotationLook.Take(shape).Apply(new(0, 1, "dashed")) is { Rounded: true, Size: 3 });
    var legacy = new AnnotationLook("#FFFFFF", .6f, .7f, false);
    Check(legacy.Apply(arrow).Size == 8 && legacy.Apply(text).Size == 91);
});
Run("Legacy marks and styles preserve shadow geometry and limit extreme values", () =>
{
    var old = System.Text.Json.JsonSerializer.Deserialize<Annotation>("""{"Kind":"arrow","Start":0,"End":2}""")!;
    var look = System.Text.Json.JsonSerializer.Deserialize<AnnotationLook>("""{"Color":"#FFFFFF","Shadow":0.5}""")!;
    Check(old is { ShadowSoftness:6, ShadowDistance:6 });
    Check(look.Apply(old with { ShadowSoftness=0, ShadowDistance=0 }) is { ShadowSoftness:6, ShadowDistance:6 });
    Check((old with { ShadowSoftness=-1, ShadowDistance=999 }) is
        { ShadowSoftness:0, ShadowDistance:Annotation.MaxShadowDistance });
    Check((old with { ShadowSoftness=float.NaN, ShadowDistance=float.PositiveInfinity }) == old);
});
Run("Legacy caption styles retain word timing and new slides start with whole cues", () =>
{
    var old = System.Text.Json.JsonSerializer.Deserialize<CaptionStyle>("""{"WordSlide":true}""")!;
    Check(old is { IsSliding: true, WordSlide: true, Card.BackgroundColor: null });
    Check(new CaptionStyle() is { IsSliding: false, WordSlide: false });
    var slide = new CaptionStyle { Slide = true };
    Check(slide.IsSliding && !slide.WordSlide);
    var tinted = old with { Slide = false, Card = old.Card with { BackgroundColor = "6a7Bac", Background = .55f } };
    Check(!tinted.IsSliding && tinted.WordSlide && tinted.Card.BackgroundColor == "#6A7BAC");
    Check((tinted.Card with { BackgroundColor = "#bad" }).BackgroundColor == null);
    var json = System.Text.Json.JsonSerializer.Serialize(tinted);
    Check(!json.Contains("IsSliding") && System.Text.Json.JsonSerializer.Deserialize<CaptionStyle>(json) == tinted);
    Check((tinted with { Slide = true }) is { IsSliding: true, WordSlide: true, Card.Background: .55f });
});
Run("Video splits preserve every source timestamp", () =>
{
    var split = Split(p, middle, 5.75);
    Check(split.Clips.Length == 4 && p.Clips.Length == 3);
    Near(split.Clips[1].Out, 11.5);
    Near(split.Clips[2].In, 11.5);
    for (int i = 0; i <= 840; i++) Near(split.SourceTime(i / 60d), p.SourceTime(i / 60d));
});
Run("Invalid or tiny splits leave history unchanged", () =>
{
    foreach (double time in new[] { -1, 4, 4.01, 7.999, 8, 30 })
        Check(ReferenceEquals(p, Split(p, middle, time)));
    Check(ReferenceEquals(p, Split(p, new(Lane.Mark, 7), 6)));
});
Run("Independent music edits leave production tracks alone", () =>
{
    var clip = p.Audio[0] with { SourceDuration = 20 };
    var source = p with { HasAudio = true, SystemAudio = true, Microphone = new("mic.flac") { Voice = new(true, .84f) }, Audio = [clip] };
    var split = Split(source, sound, 6);
    Check(split.Audio is [{ In: 2, Out: 8, End: 6 }, { In: 8, Out: 14, Start: 6, End: 9, Volume: .75 }]);
    Check(split.Microphone == source.Microphone && split.SystemAudio);
    Check(Drag(split, [sound], Grip.Left, 1).Audio[0] == (clip with { Start = 4, In = 4, Out = 8 }));
});
Run("Recorded channels use video spans exclusively, including after cuts", () =>
{
    var recording = p with { HasAudio = true, SystemAudio = true, Microphone = new("mic.flac") };
    foreach (var model in new[] { recording, Speed(recording, 0, 3), Delete(recording, [middle]),
                 Reorder(recording, [middle], 0, out _), Split(recording, middle, 6), RemoveRange(recording, 2, 7) })
    {
        Check(model.SystemAudio && model.Microphone == recording.Microphone);
        var noCapture = model with { Microphone = null, SystemAudio = false, HasAudio = false };
        Check(model.Spans().SequenceEqual(noCapture.Spans()));
        Check(model.Rows().Select(r => r.Lane).SequenceEqual(noCapture.Rows().Select(r => r.Lane)));
        Check(model.Audio.SequenceEqual(recording.Audio));
    }
});
Run("An exact frame boundary after a fractional trim starts the next source slice", () =>
{
    var source = p with { Clips = [new(0, 6)], Fps = 30 };
    var cut = Drag(RemoveRange(source, .2, 2.5), [new(Lane.Video, 0)], Grip.Left, 1d / 30);
    Check(cut.Locate(5d / 30) == (1, 2.5));
    Check(cut.Locate(5d / 30 - 1d / 48000).Index == 0);
});
Run("Split visual spans preserve content and join precisely", () =>
{
    foreach (var span in p.Spans().Where(s => s.Id.Lane is Lane.Zoom or Lane.Mark or Lane.Caption))
    {
        var time = (span.Start + span.End) / 2;
        var split = Split(p, span.Id, time).Spans().Where(s => s.Id.Lane == span.Id.Lane).ToArray();
        Near(split[span.Id.Index].End, time);
        Near(split[span.Id.Index + 1].Start, time);
        Near(split[span.Id.Index + 1].End, span.End);
    }
});
Run("Delete ripples visual lanes and keeps independent sound", () =>
{
    var q = Delete(p, [middle]);
    Near(q.Duration, 10);
    Near(q.SourceTime(4), 20);
    Check(q.Captions is [{ Text: "甲" }, { Start: 4, End: 4.5 }, { Start: 5, End: 7 }]);
    Check(q.Annotations.Length == 0 && q.Zooms is [{ End: 4 }, { Start: 5 }]);
    Check(q.Audio.SequenceEqual(p.Audio));
});
Run("Multi-delete uses original indices and disallows empty video", () =>
{
    var q = Delete(p, [label, label, new(Lane.Caption, 3), new(Lane.Mark, 0)]);
    Check(q.Captions is [{ Text: "甲" }, { Text: "C" }] && q.Annotations.Length == 0);
    Check(Delete(p, p.Spans().Select(s => s.Id)).Clips.Length == 1);
});
Run("Speed changes retime spans across both edges", () =>
{
    var q = Speed(p, 1, 4);
    Near(q.Duration, 12);
    Near(q.SourceTime(5.5), p.SourceTime(7));
    Check(q.Captions[1] == new Caption(4.25, 5, "B") && q.Captions[2] == new Caption(5.5, 6.5, "C"));
    Near(q.Zooms[0].End, 5);
    Near(q.Annotations[0].Start, 4.5);
    Check(q.Audio.SequenceEqual(p.Audio));
});
Run("Speed clamps", () =>
{
    Near(Speed(p, 1, 0).Clips[1].Speed, .25);
    Near(Speed(p, 1, 10).Clips[1].Speed, 10);
    Near(Speed(p, 1, 25).Clips[1].Speed, 20);
    var fast = Speed(p, 1, 20);
    Near(fast.Duration, 10.4);
    Near(fast.SourceTime(4.2), 12);
    Near(fast.SourceTime(4.5), 20.05);
});
Run("Trim video left and right at 2x", () =>
{
    var q = Drag(p, [middle], Grip.Left, 1);
    Near(q.Clips[1].In, 10);
    Near(q.SourceTime(4), 10);
    Near(q.Annotations[0].Start, 4);
    var end = Drag(q, [middle], Grip.Right, -1);
    Near(end.Clips[1].Out, 14);
    Near(end.StartOf(2), 6);
    Check(p.Clips[1] == new VideoClip(8, 16, 2));
});
Run("Trim cannot reverse or overrun the source", () =>
{
    Near(Drag(p, [middle], Grip.Left, -100).Clips[1].In, 0);
    Near(Drag(p, [middle], Grip.Right, 100).Clips[1].Out, 25);
    Near(Drag(p, [middle], Grip.Left, 100).Clips[1].Duration, Minimum);
    Near(Drag(p, [middle], Grip.Right, -100).Clips[1].Duration, Minimum);
});
Run("Reorder master clip", () =>
{
    var q = Drag(p, [middle], Grip.Body, 20);
    Check(q.Clips.SequenceEqual([p.Clips[0], p.Clips[2], p.Clips[1]]));
    Near(q.Duration, p.Duration);
});
Run("Reordered visuals still cover exactly the same source frames", () =>
{
    var original = p with { Zooms = [.. p.Zooms, new(0, p.Duration)] };
    for (int from = 0; from < p.Clips.Length; from++)
    for (int to = 0; to < p.Clips.Length; to++)
    {
        double Center(int i) => p.StartOf(i) + p.Clips[i].Duration * .5;
        var q = Drag(original, [new(Lane.Video, from)], Grip.Body, Center(to) - Center(from));
        Check(q.Clips[to] == p.Clips[from] && q.Audio.SequenceEqual(p.Audio));
        Check(q.Zooms.Count(z => z.Start == 0 && z.End == q.Duration) == 1);
        for (int frame = 0; frame < q.Duration * 30; frame++)
        {
            double t = frame / 30d;
            int i = q.Locate(t).Index;
            double old = p.StartOf(Array.IndexOf(p.Clips, q.Clips[i])) + (t - q.StartOf(i));
            static IEnumerable<Lane> Active(Project project, double t) => project.Spans()
                .Where(s => s.Id.Lane is not (Lane.Video or Lane.Sound) && s.Start <= t && s.End > t)
                .Select(s => s.Id.Lane);
            Check(Active(q, t).SequenceEqual(Active(original, old)), $"Moved {from} to {to} at {t}");
        }
    }
});
Run("Cut-aligned cues stay with their own clips when inserting frames", () =>
{
    var original = p with { Captions = [new(1, 4, "left"), new(4, 8, "middle"), new(8, 10, "right")] };
    var duplicated = Duplicate(original, middle);
    Check(duplicated.Captions is [{ End: 4 }, { Start: 4, End: 8 }, { Start: 12, End: 14 }]);
    var left = Drag(original, [middle], Grip.Left, -1);
    Check(left.Captions is [{ End: 4 }, { Start: 5, End: 9 }, { Start: 9, End: 11 }]);
    var right = Drag(original, [middle], Grip.Right, 1);
    Check(right.Captions is [{ End: 4 }, { Start: 4, End: 8 }, { Start: 9, End: 11 }]);
});
Run("Dragging across lanes keeps relative positions at limits", () =>
{
    Item[] ids = [new(Lane.Zoom, 0), label, sound];
    foreach (var (move, allowed) in new[] { (-20, -2), (1, 1), (20, 5) })
    {
        var q = Drag(p, ids, Grip.Body, move);
        foreach (var before in p.Spans())
        {
            var after = q.Spans().Single(s => s.Id == before.Id);
            double expected = ids.Contains(before.Id) ? allowed : 0;
            Near(after.Start - before.Start, expected);
            Near(after.End - before.End, expected);
        }
    }
});
Run("Audio trims preserve timeline and source mapping", () =>
{
    var left = Drag(p, [sound], Grip.Left, 1).Audio.Single();
    Check(left is { Start: 4, In: 4, Out: 14, End: 9 });
    var right = Drag(p, [sound], Grip.Right, -1).Audio.Single();
    Check(right is { Start: 3, In: 2, Out: 12, End: 8 });
    Near(Drag(p with { Audio = [right] }, [sound], Grip.Right, 5).Audio[0].Out, 14);
});
Run("Visual span trims enforce duration and outer bounds", () =>
{
    Near(Drag(p, [label], Grip.Left, -30).Captions[1].Start, 0);
    Near(Drag(p, [label], Grip.Right, 30).Captions[1].End, 14);
    Near(Drag(p, [label], Grip.Left, 30).Captions[1].Start, 6 - Minimum);
    Near(Drag(p, [label], Grip.Right, -30).Captions[1].End, 4.5 + Minimum);
});
Run("Duplicate video and captions without touching input", () =>
{
    var q = Duplicate(p, middle);
    Check(q.Clips[1] == q.Clips[2] && q.Clips.Length == 4);
    Near(q.Duration, 18);
    Near(q.Captions[^1].Start, 13);
    Check(Duplicate(p, label).Captions[2] == new Caption(6, 7.5, "B"));
    Check(p.Captions[2].Text == "C");
});
Run("Zoom row stays available and overlaps reuse free rows", () =>
{
    var single = p with { Zooms = [], Captions = [], Annotations = [], Audio = [] };
    Check(single.Rows() is [{ Lane: Lane.Video, Items.Length: 3 }, {Lane: Lane.Zoom, Items.Length: 0}]);
    var packed = (single with
    {
        Captions = [new(5, 7, "after"), new(0, 5, "long"), new(1, 2, "inside"), new(2, 5, "touching")],
        Annotations = [new(3, 4, "rect"), new(3, 4, "text")],
        Audio = [new(media, 4, 0, 3), new(media, 5, 0, 4)]
    }).Rows();
    Check(packed.Length == 8);
    Check(packed[2].Items.Select(s => s.Id.Index).SequenceEqual([1, 0]));
    Check(packed[3].Items.Select(s => s.Id.Index).SequenceEqual([2, 3]));
    Check(packed.SelectMany(r => r.Items).Select(s => s.Id).Distinct().Count() == 11);
});
Run("Large overlapping timelines allocate exactly the required rows", () =>
{
    var large = p with { Captions = Enumerable.Range(0, 5000).Select(i => new Caption(i * .002, i * .002 + .008, "cue")).ToArray() };
    var tracks = large.Rows().Where(r => r.Lane == Lane.Caption).ToArray();
    Check(tracks.Length == 4 && tracks.Sum(r => r.Items.Length) == 5000);
    foreach (var r in tracks)
        for (int i = 1; i < r.Items.Length; i++) Check(r.Items[i].Start + 1e-8 >= r.Items[i-1].End);
});
Run("Frame boundaries support a one-frame cut and fractional source rates", () =>
{
    Near(p.FrameTime(.011), 1d / 60);
    Near(p.FrameTime(-1), 0);
    Near(p.FrameTime(100), p.Duration);
    var one = SplitAt(p, [], 1d / 60, out var right);
    Near(one.Clips[0].Duration, 1d / 60);
    Check(right is [{ Lane: Lane.Video, Index: 1 }]);
    var ntsc = p with { Fps = 30000d / 1001 };
    Near(ntsc.FrameTime(.5002), .5005);
});
Run("Multi-split retains selected right pieces in the same and other lanes", () =>
{
    var original = p with { Captions = [.. p.Captions, new(4.8, 7.1, "also")] };
    var split = SplitAt(original, [label, new(Lane.Caption, 4), new(Lane.Mark, 0), sound], 5.5, out var selected);
    Check(split.Captions.Length == 7 && split.Annotations.Length == 2 && split.Audio.Length == 2);
    Check(selected.Length == 4 && selected.Contains(new(Lane.Caption, 2)) && selected.Contains(new(Lane.Caption, 6)));
    foreach (var id in selected) Near(split.Spans().Single(s => s.Id == id).Start, 5.5);
    Check(split.Clips == p.Clips);
});
Run("Bulk splits copy untouched runs and preserve right-side selection indices", () =>
{
    var items = Enumerable.Range(0, 5000).Select(i => new Caption(1, 3, i.ToString())).ToArray();
    var edit = p with { Captions = items };
    var targets = Enumerable.Range(0, items.Length).Where(i => i % 3 == 1)
        .Select(i => new Item(Lane.Caption, i)).Reverse().ToArray();
    var cut = SplitAt(edit, targets, 2, out var right);
    Check(right.Length == targets.Length && cut.Captions.Length == items.Length + right.Length);
    for (int i = 0, j = 0; i < items.Length; i++)
    {
        if (i % 3 != 1) Check(ReferenceEquals(cut.Captions[i + j], items[i]));
        else
        {
            Check(cut.Captions[i + j] == (items[i] with { End = 2 }));
            Check(right[j] == new Item(Lane.Caption, i + j + 1));
            Check(cut.Captions[i + j + 1] == (items[i] with { Start = 2 }));
            j++;
        }
    }
});
Run("Shared trim limits preserve relative edges and original in-points", () =>
{
    var next = Drag(p, [label, sound], Grip.Left, -5);
    Near(next.Audio[0].Start, 2);
    Near(next.Audio[0].In, 0);
    Near(next.Captions[1].Start, 3.5);
    Near(next.Captions[1].End, 6);
    Check(Drag(p, [label, sound], Grip.Right, 2) == p);
    Check(Drag(p, [middle], Grip.Body, 0) == p);
    Check(p.Audio[0].Start == 3 && p.Captions[1].Start == 4.5);
});
Run("Ripple range cuts preserve both speed maps and independent audio", () =>
{
    foreach (var (a,b) in new[] { (0d, 1d), (3d, 9d), (5d, 6.75), (4d, 8d), (7d, 14d) })
    {
        var edit = RemoveRange(p, a, b);
        Near(edit.Duration, p.Duration - b + a);
        Check(edit.Audio == p.Audio);
        for (int i = 0; i < edit.Duration * 60; i++)
        {
            double t = i / 60d;
            Near(edit.SourceTime(t), p.SourceTime(t < a ? t : t + (b - a)));
        }
    }
    Check(RemoveRange(p, 4, 4) == p && RemoveRange(p, 0, p.Duration) == p);
});
Run("Removing a pause preserves absolute times of words on both sides of the cut", () =>
{
    var cue = new Caption(1, 11, "a b c d") { Beats = [new(0, 0), new(2, .1), new(4, .6), new(6, .8)] };
    var edit = RemoveRange(p with { Captions = [cue] }, 3, 7);
    var result = edit.Captions.Single();
    Check(result.Text == cue.Text && result.Start == 1 && result.End == 7);
    Check(result.Beats!.Select(b => b.Offset).SequenceEqual([0, 2, 4, 6]));
    Near(result.Beats![1].Fraction, 1d / 6);
    Near(result.Beats[2].Fraction, 2d / 6);
    Near(result.Beats[3].Fraction, 4d / 6);
    Near(cue.Beats![1].Fraction, .1);
});
Run("Batch cuts use original time, collapse overlaps and keep all captured tracks synchronized", () =>
{
    var take = p with
    {
        HasAudio = true, SystemAudio = true, Microphone = new("mic.flac"),
        Webcam = new("cam.mp4", 25, [new(0, WebcamPlacement.Default)]),
        Pointer = new([], [.. new[] { 1.5, 3, 10, 14, 20.75, 22.25 }.Select(t => new ClickEvent(t, .5f, .5f))], [])
    };
    (double Start, double End)[] cuts = [(7, 9), (12.5, 99), (2, 4), (-2, .5), (8, 9.5), (4, 5), (2, 3)];
    var copy = cuts.ToArray();
    var edit = RemoveRanges(take, cuts, 8.25, out double playhead);
    ProjectValidation.Validate(edit);
    Near(playhead, 3.5);
    Near(edit.Duration, 6.5);
    Check(edit.Clips.SequenceEqual(new VideoClip[] { new(1.5, 3), new(10, 14, 2), new(20.75, 22.25, .5) }));
    Check(edit.Locate(playhead) == (2, 20.75) && edit.Locate(1.5) == (1, 10));
    Check(edit.Captions is [{ Start: .5, End: 1.5 }, { Start: 1.5, End: 2.5 }, { Text: "D", Start: 3.5, End: 5 }]);
    Check(edit.Zooms is [{ Start: 1.5, End: 2.5 }, { Start: 3.5, End: 5 }]);
    Check(edit.Annotations is [{ Start: 1.5, End: 3.5 }]);
    Check(edit.Audio == take.Audio && edit.SystemAudio && edit.Microphone == take.Microphone &&
        edit.Webcam == take.Webcam && edit.Pointer == take.Pointer && edit.Source == take.Source);
    var hits = edit.Events(edit.Pointer.Clicks, click => click.Time).ToArray();
    Check(hits.SequenceEqual([(0d, 0, 0), (1.5, 2, 1), (3.5, 4, 2)]));
    Check(cuts.SequenceEqual(copy) && take.Duration == 14 && take.Captions[2].Text == "C");
    var history = new History(take);
    history.Commit(edit);
    history.Undo();
    Check(ReferenceEquals(history.Current, take) && !history.CanUndo && history.Current.SourceTime(4) == 8);
    history.Redo();
    Check(ReferenceEquals(history.Current, edit) && !history.CanRedo && history.Current.SourceTime(3.5) == 20.75);
});
Run("Batch cuts keep short islands and never erase the entire video", () =>
{
    Check(RemoveRanges(p, []) == p);
    Check(RemoveRanges(p, [(0, 3), (2, 10), (10, 14)], 3, out double original) == p && original == 3);
    Check(RemoveRanges(p, [(double.NaN, 2), (4, double.PositiveInfinity), (5, 5), (7, 6), (15, 16), (-3, 0)]) == p);
    var tiny = RemoveRanges(p, [(0, 4), (4.004, 14)], 9, out double final);
    Near(tiny.Duration, .004);
    Near(final, tiny.Duration);
    Check(tiny.Clips is [{ In: 8, Speed: 2 }]);
    Near(tiny.Clips[0].Out, 8.008);
    var cue = new Caption(1, 11, "a b c d e f") { Beats = [new(0, 0), new(2, .1), new(4, .2),
        new(6, .5), new(8, .6), new(10, .9)] };
    var timed = RemoveRanges(p with { Captions = [cue] }, [(2, 3), (5, 7), (9, 10)], 7.5, out double position);
    Near(position, 4.5);
    var result = timed.Captions.Single();
    Check(result.Text == cue.Text && result.Beats!.Select(b => b.Offset).SequenceEqual([0, 4, 8, 10]));
    Near(result.Beats![1].Fraction, 1d / 6);
    Near(result.Beats[2].Fraction, 3d / 6);
    Near(result.Beats[3].Fraction, 5d / 6);
});
Run("Twelve thousand pauses preserve repeated source slices and random seeks", () =>
{
    const int count = 12_000;
    var sequence = p with { Clips = [.. Enumerable.Range(0, count).Select(i =>
        new VideoClip(i % 8, i % 8 + .5, i % 2 == 0 ? 1 : 2))] };
    var cuts = Enumerable.Range(0, count).Select(i => (sequence.StartOf(i) + .0625, sequence.StartOf(i) + .125)).ToArray();
    var edit = RemoveRanges(sequence, cuts);
    Near(edit.Duration, sequence.Duration - count * .0625);
    Check(edit.Clips.Length == 2 * count);
    for (int i = count - 1; i >= 0; i--)
    {
        var start = sequence.StartOf(i) - i * .0625;
        Check(edit.Locate(start) == (2 * i, sequence.Clips[i].In));
        Near(edit.SourceTime(start + .0625), sequence.SourceTime(sequence.StartOf(i) + .125));
    }
});
Run("Playhead and overlays snap to the exact join after many fractional retimes", () =>
{
    var repeated = p with
    {
        SourceDuration = 100_003,
        Clips = [.. Enumerable.Repeat(new VideoClip(100_000, 100_003, 3), 5_000)],
        Annotations = [new(4_998.65, 4_999.42, "arrow")]
    };
    var pauses = Enumerable.Range(0, repeated.Clips.Length).Select(i => (i + .55, i + 1d)).ToArray();
    var edit = RemoveRanges(repeated, pauses, 4_998.72, out double at);
    Check(at == edit.StartOf(4_999) && at == edit.Annotations.Single().Start);
    Check(edit.Locate(at) == (4_999, 100_000));
});
Run("Grouped master trims match independent trims without repeated ripples", () =>
{
    var project = p with { Captions = [.. p.Captions, new(0, 4, "A"), new(4, 8, "B"), new(8, 14, "C")] };
    Item[] chosen = [new(Lane.Video, 0), middle, new(Lane.Video, 2)];
    foreach (var edge in new[] { Grip.Left, Grip.Right })
    foreach (double amount in new[] { -.5, .5 })
    {
        var single = project;
        foreach (var id in chosen.Reverse()) single = Drag(single, [id], edge, amount);
        var group = Drag(project, chosen, edge, amount);
        Check(group.Clips.SequenceEqual(single.Clips) && group.Captions.SequenceEqual(single.Captions));
        Check(group.Zooms.SequenceEqual(single.Zooms) && group.Annotations.SequenceEqual(single.Annotations));
        Check(group.Audio == p.Audio);
    }
});
Run("Reorder disjoint video selections as one block in original order", () =>
{
    Item[] group = [new(Lane.Video, 2), new(Lane.Video, 0)];
    var result = Reorder(p, group, 3, out var moved);
    Check(result.Clips.SequenceEqual([p.Clips[1], p.Clips[0], p.Clips[2]]));
    Check(moved.SequenceEqual([new Item(Lane.Video, 1), new Item(Lane.Video, 2)]));
    Check(result.Annotations[0] is { Start: 1, End: 3 } && result.Audio == p.Audio);
    Near(result.Duration, p.Duration);
    Check(Reorder(p, [middle], 2, out _) == p);
});
Run("Inserting multiple clips into a retimed clip preserves source continuity", () =>
{
    var edit = Paste(p, p, [new(Lane.Video, 0), new(Lane.Video, 2)], 5.5, out var ids);
    Check(ids is [{ Index: 2 }, { Index: 3 }]);
    Near(edit.Duration, 24);
    Near(edit.Clips[1].Out, 11);
    Near(edit.Clips[4].In, 11);
    Near(edit.SourceTime(5.5), 1);
    Near(edit.SourceTime(9.5), 20);
    Near(edit.SourceTime(15.5), p.SourceTime(5.5));
    Check(edit.Audio == p.Audio);
});
Run("Pasting an independent group against the end preserves offsets", () =>
{
    var next = Paste(p, p, [label, sound], 13, out var ids);
    Check(ids is [{ Lane: Lane.Caption, Index: 4 }, { Lane: Lane.Sound, Index: 1 }]);
    Near(next.Audio[1].End, 14);
    Near(next.Audio[1].Start, 8);
    Near(next.Audio[1].In, 2);
    Near(next.Captions[4].Start, 9.5);
    Check(next.Clips == p.Clips);
});
Run("Ripple deleting separated clips retains exact remaining cues", () =>
{
    var result = Delete(p, [new(Lane.Video, 0), new(Lane.Video, 2)]);
    Check(result.Clips.Length == 1 && result.Clips[0] == p.Clips[1]);
    Check(result.Captions is [{ Start: .5, End: 2, Text: "B" }, { Start: 3, End: 4, Text: "C" }]);
    Check(result.Annotations[0] is { Start: 1, End: 3 });
    Check(result.Zooms is [{ Start: 0, End: 2 }]);
});
Run("History coalescing, undo, redo and branching", () =>
{
    var h = new History(p);
    h.Commit(p);
    Check(!h.CanUndo);
    h.Commit(p with { Volume = .3 }, "volume");
    h.Commit(p with { Volume = .5 }, "volume");
    h.Undo();
    Check(h.Current == p && h.CanRedo && !h.CanUndo);
    h.Redo();
    Near(h.Current.Volume, .5);
    h.Undo();
    h.Commit(p with { Volume = .75 });
    Check(!h.CanRedo && h.CanUndo);
});
Run("History stays bounded", () =>
{
    var h = new History(p);
    for (int i = 1; i <= 250; i++) h.Commit(p with { Volume = i / 500d });
    int depth = 0;
    while (h.CanUndo) { h.Undo(); depth++; }
    Check(depth == 100);
    while (h.CanRedo) h.Redo();
    Near(h.Current.Volume, .5);
});

foreach (bool vtt in new[] { false, true })
    Run(vtt ? "WebVTT round-trip" : "SRT round-trip", () =>
    {
        Caption[] cues = [new(1.125, 2.5, "你好\n世界"), new(90000, 90002.75, "Caption 🎬")];
        string text = Subtitles.Format(cues.Reverse(), vtt);
        Check(text.StartsWith(vtt ? "WEBVTT\n\n00:00:01.125" : "1\n00:00:01,125"));
        Check(Subtitles.Parse(text.Replace("\n", "\r\n"), 100000).SequenceEqual(cues));
    });
Run("Subtitle clipping and cue settings", () =>
{
    string input = "WEBVTT\n\n00:02.000 --> 00:06.000 align:start\nOne\n\n00:09.000 --> 00:10.000\nTwo";
    Check(Subtitles.Parse(input, 5) is [{ Start: 2, End: 5, Text: "One" }]);
    Check(Subtitles.Parse("invalid subtitle text", 5).Length == 0);
});
Run("Empty SRT cues do not swallow the next cue", () =>
{
    string text = "1\n00:00:01,000 --> 00:00:02,000\n\n2\n00:00:02,000 --> 00:00:03,000\nKept";
    Check(Subtitles.Parse(text, 5) is [{ Start: 2, End: 3, Text: "Kept" }]);
    Check(Subtitles.Parse("\uFEFF00:01.100 --> 00:03.500\rText", 5) is [{ Text: "Text" }]);
    Check(Subtitles.Parse("00:68.000 --> 00:80.000\nInvalid", 100).Length == 0);
});
Run("Segmentation preserves graphemes and has no time gaps", () =>
{
    string text = string.Concat(Enumerable.Repeat("这是一个测试👨‍👩‍👧‍👦e\u0301。", 16));
    var cues = Subtitles.Segment(text, 7, 18).ToArray();
    Check(cues.Length > 1 && string.Concat(cues.Select(c => c.Text)) == text);
    Check(cues.All(c => StringInfo.ParseCombiningCharacters(c.Text).Length <= 20));
    Near(cues.First().Start, 7);
    Near(cues.Last().End, 18);
    for (int i = 1; i < cues.Length; i++) Near(cues[i].Start, cues[i - 1].End);
});
Run("Word timings follow trimmed UTF-16 text, not punctuation, model markers or subwords", () =>
{
    var cue = Subtitles.Segment("  Welcome to MioStudio!  ", 17, 20,
        [("[_BEG_]", 17), (" Welcome", 17.12), (" to", 17.6), (" Mio", 18.8), ("Studio", 19),
         ("!", 19.8), ("[_TT_224]", 20)]).Single();
    Check(cue.Text == "Welcome to MioStudio!" && cue.Beats is [{ Offset: 0 }, { Offset: 8 }, { Offset: 11 }]);
    Near(cue.Beats![0].Fraction, .04);
    Near(cue.Beats[1].Fraction, .2);
    Near(cue.Beats[2].Fraction, .6);
    Check(Subtitles.Format([cue], true) == Subtitles.Format([cue with { Beats = null }], true));
});
Run("Broken UTF-8 token fragments do not displace later Chinese word offsets", () =>
{
    var cue = Subtitles.Segment("大家好,欢迎使用视频编辑器。", 0, 4,
        [("大家好", .15), (",", 1.08), ("欢", 1.25), ("迎", 1.43), ("使用", 1.64),
         ("视频", 2.18), ("�", 2.74), ("�", 2.92), ("�", 2.99), ("�", 3.26), ("器", 3.27), ("。", 3.54)]).Single();
    Check(cue.Beats!.Select(b => b.Offset).SequenceEqual([0, 4, 5, 6, 8, 12]));
    Near(cue.Beats![^1].Fraction, 3.27 / 4);
});
Run("Long recognition segments keep cue boundaries and rebase their word timings", () =>
{
    string ten = "一二三四五六七八九十";
    string text = ten + ten + "  今天好";
    var cues = Subtitles.Segment(text, 100, 125,
        [(ten, 100), (ten, 110), (" 今", 121), ("天", 122), ("好", 124)]).ToArray();
    Check(cues.Select(c => c with { Beats = null }).SequenceEqual(Subtitles.Segment(text, 100, 125)));
    Check(cues[0].Beats is [{ Offset: 0, Fraction: 0 }, { Offset: 10, Fraction: .5 }]);
    Check(cues[1].Beats is [{ Offset: 0, Fraction: .2 }, { Offset: 1, Fraction: .4 }, { Offset: 2, Fraction: .8 }]);
});
Run("Mismatched tokens and unusable or duplicate times fall back to untimed text", () =>
{
    Check(Subtitles.Segment("four words", 0, 2, [("for", .1), (" words", .6)]).Single().Beats == null);
    Check(Subtitles.Segment("A B C D E", 10, 12,
        [("A", double.NaN), (" B", 10.5), (" C", 10.5), (" D", 10.2), (" E", 12)]).Single().Beats == null);
});
Run("Long transcripts preserve token times across every cue", () =>
{
    const int count = 20_000;
    var tokens = Enumerable.Range(0, count).Select(i => ((string?)"字", i * .125));
    var cues = Subtitles.Segment(new string('字', count), 0, count * .125, tokens).ToArray();
    Check(cues.Length == count / 20);
    foreach (var cue in cues)
    {
        var beats = cue.Beats ?? throw new Exception("Missing word timings");
        Check(beats.Length == 20);
        for (int i = 0; i < 20; i++)
        {
            Check(beats[i].Offset == i);
            Near(beats[i].Fraction, i / 20d);
        }
    }
});

Directory.CreateDirectory(folder);
try
{
    Run("Imports retain their previous styling and all profiles start recordings without padding", () =>
    {
        var fresh = ProjectStore.LoadPreferences();
        Check(fresh.UseDefaultPreset && fresh.Motion == MotionMode.Smooth && fresh.Styles.Count == 0);
        // Saving a preference on the home screen can precede the very first recording.
        fresh.Theme = "light";
        ProjectStore.SavePreferences(fresh);
        var restored = ProjectStore.LoadPreferences();
        var styled = restored.ApplyToNewProject(p);
        Check(styled.Scene is { Wallpaper: "Midnight", Padding: .059577662f, Radius: 15,
            Shadow: .7602996f, PhysicalShadow: true, ShadowLength: 35, Softness: 1.9203496f, LightAngle: 317,
            Border: true, BorderWidth: 1.3f, BorderOpacity: 1, BorderColor: "#5C5C5C" });
        Check(styled.Cursor is { Size: 2, Smooth: .63f, Sway: 1, Blur: .3f, Press: .62f,
            Sharpness: .75f, PressDurationMs: 335 } && styled.Cursor.UseReal == p.Cursor.UseReal);
        Check(styled.Camera == new CameraStyle(Blur: 3) && styled.CaptionStyle.Card == new CaptionLook(56, "#19191B", .8772853f, 1));
        Check(styled.Sounds == new ActionSounds(Mouse: true, MouseVolume: .5f) && styled.Clips == p.Clips);
        Check(styled.Shortcuts is { Size: .9f, Hold: .8f });
        Check(restored.Webcam == new WebcamPlacement(0, 1, .3f) && restored.WebcamMargin == 35 &&
            restored.WebcamRoundness == .45f && !restored.WebcamMirror);
        Check(styled.Webcam == null && styled.PendingWebcamStyle is
        {
            Fixed: { X: 0, Y: 1, Size: .36f }, Size: .3f, Margin: 35, Roundness: 1, Mirror: false,
            Outline: { Enabled: true, Width: 1, Opacity: .1f, Color: "#FFFFFF" },
            AvoidCursor: true, Shrink: .3f, Blur: 2, PhysicalShadow: true, LightAngle: 325, Softness: 1, Shadow: .5f
        });
        var recording = restored.ApplyToNewProject(p, recording: true);
        Check(recording.Scene == (styled.Scene with { Padding = 0, Border = false, BorderWidth = .5f }));
        Check(recording.Camera == new CameraStyle(Blur: 3, SafeArea: .32f, Motion: MotionMode.Responsive)
            { Tuning = new(Enabled: true, Tracking: .5f) });
        Check(recording.Cursor == (styled.Cursor with { Smooth = .37f }) && recording.Pointer == p.Pointer);
        Check(recording.PendingWebcamStyle == (styled.PendingWebcamStyle! with { Roundness = .45f }));
        Check(recording.CaptionStyle == styled.CaptionStyle && recording.Sounds == styled.Sounds &&
            recording.Shortcuts == styled.Shortcuts && recording.Clips == p.Clips && recording.Audio == p.Audio);
        var moving = new WebcamTrack(media, 25, [new(0, restored.Webcam), new(2, new(1, 0, .43f))]);
        var take = restored.ApplyToNewProject(p with { Webcam = moving }, recording: true);
        Check(take.Webcam!.At(2) == moving.At(2) && take.Webcam.Keys == moving.Keys &&
            take.Webcam.Style == (recording.PendingWebcamStyle! with { Fixed = null, Size = null }));
        Check(StylePreset.NoPadding.Apply(take).Webcam!.At(2) == restored.Webcam);
        restored.Styles["All1"] = new(Name: "默认", Scene: new() { Radius = 99 });
        restored.MotionOverridden = true;
        foreach (var mode in MotionProfile.Presets)
        {
            restored.Motion = mode;
            ProjectStore.SavePreferences(restored);
            var loaded = ProjectStore.LoadPreferences();
            var reapplied = loaded.ApplyToNewProject(p);
            Check(reapplied.Annotations.SequenceEqual(styled.Annotations) &&
                (reapplied with { Annotations = styled.Annotations }) == styled.WithMotion(mode));
            var capture = loaded.ApplyToNewProject(p, recording: true);
            var expected = mode == recording.Camera.Motion ? recording : recording.WithMotion(mode);
            Check(capture.Scene == expected.Scene && capture.Cursor == expected.Cursor && capture.Camera == expected.Camera);
        }

        var settings = Path.Combine(folder, "settings.json");
        File.WriteAllText(settings, """{"Motion":2,"Styles":{"All1":{"Name":"默认"}}}""");
        var existing = ProjectStore.LoadPreferences();
        Check(existing.Styles["All1"].Name == "默认" && existing.ApplyToNewProject(p) == p.WithMotion(MotionMode.Responsive));
        Check(existing.ApplyToNewProject(p, recording: true).Scene == recording.Scene && existing.Styles.Count == 1);
        foreach (var json in new[] { "{}", "{" })
        {
            File.WriteAllText(settings, json);
            var loaded = ProjectStore.LoadPreferences();
            Check(loaded.ApplyToNewProject(p) == p.WithMotion(MotionMode.Fast));
            var capture = loaded.ApplyToNewProject(p, recording: true);
            Check(capture.Scene == recording.Scene && capture.Cursor == recording.Cursor && capture.Camera == recording.Camera);
        }
        File.Delete(settings);
    });
    Run("Recordings prefer an editable personal No padding style by name in either language", () =>
    {
        var settings = Path.Combine(folder, "settings.json");
        foreach (bool legacy in new[] { true, false })
        foreach (string name in new[] { "无留白", "  No PaDding " })
        {
            var prefs = legacy ? new Preferences() : Preferences.ForNewUser();
            prefs.MotionOverridden = true;
            prefs.Motion = MotionMode.Responsive;
            var custom = StylePreset.NoPadding with
            {
                Name = name, SavedOrder = 2,
                Scene = StylePreset.NoPadding.Scene! with { Radius = 12 },
                Cursor = StylePreset.NoPadding.Cursor! with { Sway = .71f, Smooth = .41f, Blur = .2f },
                Camera = StylePreset.NoPadding.Camera! with { SafeArea = .56f }
            };
            prefs.Styles["Other"] = new(Name: "默认", Scene: new() { Padding = .17f });
            prefs.Styles["All2"] = new(Name: "无留白 2", Scene: new() { Padding = .13f }) { SavedOrder = 3 };
            prefs.Styles["All18"] = custom;
            ProjectStore.SavePreferences(prefs);
            var loaded = ProjectStore.LoadPreferences();
            var take = loaded.ApplyToNewProject(p, recording: true);
            Check(take.Scene == custom.Scene && take.Camera == custom.Camera && take.Cursor is
                { Sway: .71f, Smooth: .41f, Blur: .2f });
            Check(loaded.Styles.Count == 3 && loaded.Styles["All18"].Name == name && loaded.Styles["Other"].Name == "默认");
            Check(loaded.ApplyToNewProject(p).Scene == (legacy ? p.Scene : StylePreset.ForImports.Scene));
            loaded.Styles["All18"] = custom with { Name = "原样" };
            Check(loaded.ApplyToNewProject(p, recording: true).Scene == StylePreset.NoPadding.Scene);
            loaded.Styles["Elsewhere"] = custom;
            loaded.Styles["First"] = custom with { SavedOrder = 1, Scene = new() { Radius = 90 } };
            Check(loaded.PersonalRecordingStyle() == custom);
            loaded.Styles.Remove("Elsewhere");
            Check(loaded.PersonalRecordingStyle() == loaded.Styles["First"]);
        }
        File.Delete(settings);
    });
    Run("Optional offline Whisper models", () => ModelTests.Run(folder).GetAwaiter().GetResult());
    File.WriteAllText(media, "synthetic media placeholder");
    Run("Off-center source crops survive reopening while crossed or negative edges fail", () =>
    {
        var corner = p.Scene with { CropLeft = .76f, CropRight = .04f, CropTop = .82f, CropBottom = .05f };
        ProjectStore.Save(saved, p with { Scene = corner });
        Check(ProjectStore.Load(saved).Scene == corner);
        foreach (var invalid in new[] { corner with { CropRight = .24f }, corner with { CropBottom = .3f },
                                       corner with { CropLeft = -.01f }, corner with { CropTop = -.2f } })
        {
            ProjectStore.Save(saved, p with { Scene = invalid });
            Throws<InvalidDataException>(() => ProjectStore.Load(saved));
        }
    });
    Run("Reframed margin annotations stay reversible across a project save", () =>
    {
        var vertical = p with { Scene = p.Scene with { Aspect = 9d/16 },
            Annotations = [new(1, 3, "rect", Y: .16f, Width: .31f, Height: .2f),
                           new(2, 4, "dashed", Width: .8f, Height: .9f)] };
        var wide = vertical.WithAspect(21d/9) with { Camera = new(Blur: CameraStyle.MaxBlur) };
        ProjectStore.Save(saved, wide);
        var loaded = ProjectStore.Load(saved);
        Check(loaded.Camera.Blur == 5 && loaded.Annotations.All(a => a.Height <= 1 && a.Y >= a.Height / 2));
        Check(loaded.WithAspect(vertical.Aspect).Annotations.SequenceEqual(vertical.Annotations));
    });
    Run("Padding survives a save and upgrades old aspect-only reference frames", () =>
    {
        var original = p with { Scene = p.Scene with { Padding = .21f },
            Annotations = [new(1, 3, "rect", X: .08f, Width: .14f)] };
        var square = original.WithAspect(1);
        var legacy = square.Annotations[0] with { OriginalFrame = square.Annotations[0].OriginalFrame! with { Padding = null } };
        ProjectStore.Save(saved, square with { Annotations = [legacy] });
        var loaded = ProjectStore.Load(saved);
        Check(loaded.Annotations[0] == legacy);
        ProjectStore.Save(saved, loaded.WithPadding(.04f));
        var changed = ProjectStore.Load(saved);
        Check(changed.Annotations[0].OriginalFrame?.Padding == original.Scene.Padding);
        Check(changed.WithAspect(0).WithPadding(original.Scene.Padding).Annotations.SequenceEqual(original.Annotations));
    });
    Run("Short recording titles preserve custom project names and avoid sidecar collisions", () =>
    {
        var when = new DateTime(2026, 12, 17, 23, 51, 12);
        string video = RecentProjects.NewRecording(folder, when);
        Check(Path.GetFileName(video) == "20261217-235112.mp4");
        Check(RecentProjects.Title(video) == RecentProjects.Title("Mio 2026-12-17 23-51-12-454.miostudio"));
        Check(RecentProjects.Title("Mio 演示.miostudio") == "Mio 演示");
        File.WriteAllText(Path.ChangeExtension(video, ".camera.mp4"), "sidecar");
        var another = RecentProjects.NewRecording(folder, when);
        Check(another != video && RecentProjects.Title(another).EndsWith("(2)"));
        File.Delete(Path.ChangeExtension(video, ".camera.mp4"));
        File.WriteAllText(Path.ChangeExtension(video, ".mic.flac"), "sidecar");
        Check(RecentProjects.NewRecording(folder, when) == another);
        File.Delete(Path.ChangeExtension(video, ".mic.flac"));
    });
    Run("Pinned projects, rename, conflict, list-only removal and settings persistence", () =>
    {
        var prefs = new Preferences();
        var first = Path.Combine(folder, "first.miostudio");
        ProjectStore.Save(first, p);
        RecentProjects.Remember(prefs, first);
        RecentProjects.Pin(prefs, first, true);
        for (int i = 1; i <= 20; i++) RecentProjects.Remember(prefs, Path.Combine(folder, i + ".miostudio"));
        Check(RecentProjects.Entries(prefs).First() == first && prefs.Recent.Length == 12);
        Throws<ArgumentException>(() => RecentProjects.Rename(prefs, first, @"..\outside"));
        Throws<ArgumentException>(() => RecentProjects.Rename(prefs, media, "原始素材"));
        File.WriteAllText(Path.Combine(folder, "taken.miostudio"), "unchanged");
        Throws<IOException>(() => RecentProjects.Rename(prefs, first, "taken"));
        string renamed = RecentProjects.Rename(prefs, first, "新版");
        Check(!File.Exists(first) && ProjectStore.Load(renamed).Source == media);
        ProjectStore.SavePreferences(prefs);
        prefs = ProjectStore.LoadPreferences();
        Check(prefs.Pinned.Single() == renamed);
        RecentProjects.Pin(prefs, renamed, false);
        Check(prefs.Pinned.Length == 0 && prefs.Recent[0] == renamed);
        RecentProjects.Replace(prefs, renamed, null);
        Check(!RecentProjects.Entries(prefs).Contains(renamed) && File.Exists(renamed));
        File.Delete(renamed);
        File.Delete(Path.Combine(folder, "taken.miostudio"));
        File.Delete(Path.Combine(folder, "settings.json"));
    });
    Run("Save and reopen 20x video, reject out-of-range speeds", () =>
    {
        ProjectStore.Save(saved, Speed(p, 1, 20));
        Near(ProjectStore.Load(saved).Clips[1].Speed, 20);
        ProjectStore.Save(saved, p with { Clips = [new(0, 25, 20.001)] });
        Throws<InvalidDataException>(() => ProjectStore.Load(saved));
    });
    Run("Project and compressed cursor round-trip", () =>
    {
        PointerTrack track = new([new(0, .1f, .4f), new(1, .3f, .5f, "hand", true)],
            [new(1, .3f, .5f)], [new(3, "Ctrl + S")]);
        ProjectStore.SavePointer(pointer, track);
        ProjectStore.Save(saved, p with { PointerPath = pointer, Pointer = track });
        Check(!File.ReadAllText(saved).Contains("Ctrl + S"));
        var q = ProjectStore.Load(saved);
        Check(q.Clips.SequenceEqual(p.Clips) && q.Audio.SequenceEqual(p.Audio) && q.Captions.SequenceEqual(p.Captions));
        Check(q.Pointer.Samples.SequenceEqual(track.Samples) && q.Pointer.Clicks.SequenceEqual(track.Clicks)
            && q.Pointer.Keys.SequenceEqual(track.Keys));
    });
    Run("Split recording round-trip, sibling references and legacy mixed audio", () =>
    {
        var file = Path.ChangeExtension(media, ".mic.flac");
        var edit = p with
        {
            HasAudio = true, SystemAudio = true, Volume = .4, SourceMuted = true,
            Microphone = new(file, MicrophoneTrack.MaxVolume) { Voice = new(true, .45f), Muted = true }
        };
        File.WriteAllText(file, "audio");
        try
        {
            ProjectStore.Save(saved, edit);
            var restored = ProjectStore.Load(saved);
            Check(restored.Microphone == edit.Microphone && restored.Volume == .4 && restored.SystemAudio);
            Check(restored.SourceGain == 0 && restored.Microphone!.Gain == 0);
            Check((restored.Microphone! with { Muted = false }).Gain == 4);
            Check(restored.Audio.SequenceEqual(p.Audio));
            var legacy = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(saved))!.AsObject();
            Check(legacy["Microphone"]!["Path"]!.GetValue<string>() == "./" + Path.GetFileName(file));
            File.Delete(file);
            Throws<FileNotFoundException>(() => ProjectStore.Load(saved));
            Check(legacy.Remove("Microphone") && legacy.Remove("SystemAudio") && legacy.Remove("SourceMuted"));
            legacy["Voice"] = System.Text.Json.JsonSerializer.SerializeToNode(new VoiceEnhancement(true));
            legacy["Audio"]![0]!["Voice"] = legacy["Voice"]!.DeepClone();
            File.WriteAllText(saved, legacy.ToJsonString());
            restored = ProjectStore.Load(saved);
            Check(restored.HasAudio && !restored.SystemAudio && restored.Microphone == null && restored.Volume == .4);
            Check(restored.Audio.SequenceEqual(p.Audio));
        }
        finally { File.Delete(file); }
    });
    Run("Voice presets change microphone processing only, never file references or gains", () =>
    {
        var source = p with { Microphone = new("first.flac") { Voice = new(true, .67f) } };
        var target = p with { HasAudio = true, SystemAudio = true, Volume = .45, Microphone = new("second.flac", 1.3) };
        var json = System.Text.Json.JsonSerializer.Serialize(StylePreset.Take(source));
        var preset = System.Text.Json.JsonSerializer.Deserialize<StylePreset>(json)!;
        var applied = preset.Apply(target);
        Check(applied.Microphone == (target.Microphone with { Voice = source.Microphone.Voice }));
        Check(applied.SystemAudio && applied.Volume == target.Volume && applied.Audio.SequenceEqual(target.Audio));
        Check(StylePreset.Take(target).Apply(source).Microphone!.Voice == VoiceEnhancement.Off);
        Check(preset.Apply(p).Microphone == null && StylePreset.Take(p).Apply(source).Microphone == source.Microphone);
        Check(new StylePreset().Apply(source).Microphone == source.Microphone);
        Check((preset with { Voice = new(true, 1.1f) }).Apply(target).Microphone == target.Microphone);
    });
    Run("Named presets remember action sounds independently of the edit and captured events", () =>
    {
        var source = p with
        {
            Sounds = new(true, true, "mechanical", .62f, .26f),
            Cursor = p.Cursor with { ShowKeys = true },
            Shortcuts = new("island", "top", 1.1f, .8f, false, "#1F2460"),
            Camera = new(Blur: 5),
            Scene = new() { Aspect = 4d / 3, CropAspect = 4d / 3, CropRight = .625f, CropTop = .5f }
        };
        var prefs = ProjectStore.LoadPreferences();
        prefs.Styles["All1"] = StylePreset.Take(source, "演示");
        prefs.Styles["All2"] = StylePreset.Take(p);
        ProjectStore.SavePreferences(prefs);
        var stored = ProjectStore.LoadPreferences().Styles;
        var target = p with { Volume = .23, Scene = new() { Aspect = 1 }, Cursor = new() { Visible = false } };
        var result = stored["All1"].Apply(target);
        Check(stored["All1"].Name == "演示" && result.Sounds == source.Sounds && result.Shortcuts == source.Shortcuts);
        Check(result.Camera.Blur == 5 && result.Scene == source.Scene && result.Volume == .23 && !result.Cursor.ShowKeys);
        Check(result.Pointer == target.Pointer && result.Audio == target.Audio && result.Clips == target.Clips);
        Check(stored["All2"].Apply(source).Sounds == p.Sounds, "An explicitly disabled sound must stay disabled");
        var legacy = System.Text.Json.JsonSerializer.Deserialize<StylePreset>("{}")!.Apply(source);
        Check(legacy.Sounds == source.Sounds && legacy.Shortcuts == source.Shortcuts);
        Check(new StylePreset(Sounds: new(true, MouseVolume: 2)).Apply(target).Sounds == target.Sounds);
    });
    Run("Drawing memory and saved slots survive reload independently, with no text or placement", () =>
    {
        var text = new Annotation(2, 3, "text", "PrivateLabel", X: .2f, Y: .4f, Size: 87, Animate: false);
        var box = new Annotation(4, 6, "rect", Color: "#649DFF", Size: 9)
            { Rounded = true, Glow = .85f, ShadowSoftness = 12.5f, ShadowDistance = 21 };
        var prefs = ProjectStore.LoadPreferences();
        prefs.AnnotationStyles[1] = AnnotationLook.Take(box);
        prefs.DrawingTools["text"] = new(AnnotationLook.Take(text));
        prefs.DrawingTools["rect"] = new(AnnotationLook.Take(box), .33f, .12f);
        prefs.DrawingTools["spotlight"] = new(AnnotationLook.Take(new(0, 2, "spotlight")), .48f, .36f,
            new("rect", true, .8f, .4f, 1.2f));
        ProjectStore.SavePreferences(prefs);
        Check(!File.ReadAllText(Path.Combine(ProjectStore.Home, "settings.json")).Contains("PrivateLabel"));
        var restored = ProjectStore.LoadPreferences();
        var fresh = new Annotation(9, 11, "text", "New", X: .74f, Y: .52f);
        Check(restored.DrawingTools["text"].Apply(fresh) == (fresh with { Size = 87, Animate = false }));
        Check(restored.DrawingTools["rect"].Apply(new(3, 6, "rect")) is
            { Width: .33f, Height: .12f, Size: 9, Rounded: true, Glow: .85f, Color: "#649DFF", ShadowSoftness: 12.5f, ShadowDistance: 21 });
        Check(restored.AnnotationStyles[1].Apply(fresh) is
            { Size: 56, Width: .25f, Height: .18f, Text: "New", ShadowSoftness: 12.5f, ShadowDistance: 21 });
        var spot = restored.DrawingTools["spotlight"].Apply(new(1, 2, "spotlight") { Spot = new(Follow: false) });
        Check(spot.Light is { Shape: "rect", Follow: false, Speed: 1.2f } && spot.Width == .48f);
    });
    Run("Legacy canvas and invalid border colors use the default grey", () =>
    {
        var legacy = System.Text.Json.JsonSerializer.Deserialize<SceneStyle>("""{"Highlight":0.6}""")!;
        Check(legacy is { Border:false, BorderColor:"#67676B", BorderWidth:1.5f, BorderOpacity:1 });
        var oldBorder = System.Text.Json.JsonSerializer.Deserialize<SceneStyle>("""{"Border":true,"BorderColor":"#8DAABF"}""")!;
        Check(oldBorder is { Border:true, BorderColor:"#8DAABF", BorderWidth:1.5f, BorderOpacity:1 });
        Check((legacy with { BorderWidth=-1, BorderOpacity=2 }) is { BorderWidth:.5f, BorderOpacity:1 });
        Check((legacy with { BorderWidth=30, BorderOpacity=-1 }) is { BorderWidth:12, BorderOpacity:0 });
        Check((legacy with { BorderColor = "#12xx" }) == legacy);
        Check((legacy with { BorderColor = "0abC09" }).BorderColor == "#0ABC09");
        Check(!System.Text.Json.JsonSerializer.Serialize(legacy).Contains("Highlight"));
    });
    Run("A webcam preset transfers the edited inset but keeps the receiver's take, keyframes and visibility", () =>
    {
        var original = new WebcamTrack("camera.mp4", 8, [new(0, new(0, 1, .4f))])
        {
            Replacement = new("private.jpg"), Fixed = new(.25f, .85f, .24f), Size = .37f,
            Roundness = .93f, Margin = 24, Mirror = true, PhysicalShadow = false, AvoidCursor = true,
            Shrink = .27f, Blur = 1.9f, LightAngle = 305, Softness = 1.7f, Shadow = .46f,
            Outline = new() { Enabled = true, Color = "#C073F8", Width = 4, Opacity = .65f }
        };
        var target = new WebcamTrack("other.mp4", 17, [new(0, new(1, 0, .42f)), new(4, new(0, 1, .24f))])
            { Visible = false, Replacement = new("other.png") };
        var json = System.Text.Json.JsonSerializer.Serialize(StylePreset.Take(p with { Webcam = original }));
        Check(!json.Contains("camera.mp4") && !json.Contains("private.jpg") && !json.Contains("\"Keys\""));
        var preset = System.Text.Json.JsonSerializer.Deserialize<StylePreset>(json)!;
        var receiving = p with { Webcam = target };
        var result = preset.Apply(receiving);
        Check(result.Webcam == (original with { Path = target.Path, Duration = target.Duration, Keys = target.Keys,
            Visible = target.Visible, Replacement = target.Replacement }), "A saved preset lost webcam parameters");
        var history = new History(receiving);
        history.Commit(result);
        history.Undo();
        Check(history.Current == receiving);
        history.Redo();
        Check(history.Current.Webcam!.At(4) == new WebcamPlacement(.25f, .85f, .37f));
        var follow = StylePreset.Take(p with { Webcam = original with { Fixed = null, Size = null } }).Apply(result);
        foreach (double t in new[] { 3.5, .5, 4, 0, 8 })
            Check(follow.Webcam!.At(t) == target.At(t));
    });
    Run("Webcam border is independent, portable and compatible with older presets", () =>
    {
        var camera = new WebcamTrack("camera.mp4", 8, [new(0, new(0, 1, .4f))]);
        Check(!camera.Outline.Enabled && camera.Outline.Color == "#67676B");
        var look = new FrameBorder { Enabled = true, Color = "c073f8", Width = 4, Opacity = .65f };
        var styled = p with { Webcam = camera with { Outline = look } };
        var json = System.Text.Json.JsonSerializer.Serialize(StylePreset.Take(styled));
        Check(!json.Contains("camera.mp4") && json.Contains("\"WebcamBorder\""));
        var preset = System.Text.Json.JsonSerializer.Deserialize<StylePreset>(
            """{"WebcamBorder":{"Enabled":true,"Width":4,"Color":"#C073F8","Opacity":0.65}}""")!;
        var target = camera with { Path = "other.mp4", Mirror = true, Margin = 43 };
        var result = preset.Apply(p with { Webcam = target });
        Check(result.Webcam == (target with { Outline = look }) && result.Scene == p.Scene);
        Check(result.Webcam!.Outline.Color == "#C073F8" && preset.Apply(p).Webcam == null);
        Check(StylePreset.Take(p).Apply(styled).Webcam == styled.Webcam);
    });
    Run("An inset preset survives save and reload before the first inset is added", () =>
    {
        var style = new WebcamStyle { Margin = 34, Mirror = true, Fixed = new(.8f, .5f, .42f), Blur = 1.1f };
        var history = new History(p);
        history.Commit(new StylePreset { Webcam = style }.Apply(p));
        Check(history.Current.Webcam == null && history.Current.PendingWebcamStyle == style);
        history.Undo();
        Check(history.Current == p);
        history.Redo();
        ProjectStore.Save(saved, history.Current);
        var loaded = ProjectStore.Load(saved);
        Check(loaded.Webcam == null && StylePreset.Take(loaded).Webcam == style);
        var added = loaded.WithWebcamReplacement(new(media));
        Check(added.PendingWebcamStyle == null && added.Webcam!.Style == style && added.Webcam.Path == null);
        ProjectStore.Save(saved, added);
        var reopened = ProjectStore.Load(saved);
        Check(reopened.Webcam!.Replacement!.Path == media && reopened.Webcam.Style == style);
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(saved));
        var track = doc.RootElement.GetProperty("Webcam");
        Check(track.GetProperty("Margin").GetSingle() == 34 && !track.TryGetProperty("Style", out _) &&
            !doc.RootElement.TryGetProperty("PendingWebcamStyle", out _));
    });
    Run("Invalid inset presets never corrupt an active or future webcam track", () =>
    {
        var take = p with { Webcam = new(media, 25, [new(0, WebcamPlacement.Default)]) };
        WebcamStyle[] invalid = [new() { Margin = 161 }, new() { Roundness = -.01f }, new() { Blur = float.NaN },
            new() { Fixed = new(2, 0, .32f) }, new() { Size = .7f }, new() { Softness = 0 }, new() { LightAngle = 361 }];
        foreach (var look in invalid)
        {
            var broken = new StylePreset { Webcam = look };
            Check(broken.Apply(take) == take && broken.Apply(p) == p);
        }
        ProjectStore.Save(saved, p with { PendingWebcamStyle = invalid[0] });
        Throws<InvalidDataException>(() => ProjectStore.Load(saved));
    });
    Run("Lighting, border, lens and drawing edits persist, presets carry scene appearance", () =>
    {
        var styled = p with
        {
            Annotations = [
                new Annotation(1, 2, "arrow") { ReverseX=true, ReverseY=true, Glow=.8f, Shadow=.5f, ShadowSoftness=0, ShadowDistance=60 },
                new Annotation(3, 4, "spotlight") { Spot=new("rect",true,.65f,.3f,.7f) }
            ],
            Scene = p.Scene with { PhysicalShadow=true, LightAngle=235, ShadowLength=175, Softness=.8f,
                Border=true, BorderColor="#E3498B", BorderWidth=5.8f, BorderOpacity=.38f },
            Zooms=[new(1, 3, 2, .7f, .5f, false)]
        };
        ProjectStore.Save(saved, styled);
        var q = ProjectStore.Load(saved);
        Check(q.Annotations.SequenceEqual(styled.Annotations) && q.Scene==styled.Scene && q.Zooms.SequenceEqual(styled.Zooms));
        var applied = StylePreset.Take(q).Apply(p);
        Check(applied.Scene==styled.Scene && applied.Annotations==p.Annotations && applied.Zooms==p.Zooms);
        ProjectStore.Save(saved, p with { Annotations=[new(0,1,"rect",Width:-.1f)] });
        Throws<InvalidDataException>(() => ProjectStore.Load(saved));
    });
    Run("Portable references stay inside the project folder", () =>
    {
        ProjectStore.Save(saved, p);
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(saved));
        Check(doc.RootElement.GetProperty("Source").GetString() == "./" + Path.GetFileName(media));
        Check(ProjectStore.Load(saved).Source == media);
        ProjectStore.Save(saved, p with { Source = "./../not-a-sibling.mp4" });
        Throws<InvalidDataException>(() => ProjectStore.Load(saved));
    });
    Run("Atomic save rollback and cleanup", () =>
    {
        ProjectStore.Save(saved, p);
        var snapshot = File.ReadAllBytes(saved);
        Throws<IOException>(() => ProjectStore.Atomic(saved, stream =>
        {
            stream.WriteByte(0);
            throw new IOException("Simulated interruption");
        }));
        Check(File.ReadAllBytes(saved).SequenceEqual(snapshot));
        Check(!Directory.EnumerateFiles(folder, "*.tmp").Any());
    });
    Run("Oversize save and asset collisions preserve pre-existing files", () =>
    {
        ProjectStore.Save(saved, p);
        var snapshot = File.ReadAllBytes(saved);
        var mediaContents = File.ReadAllBytes(media);
        Throws<IOException>(() => ProjectStore.Save(media, p));
        Throws<IOException>(() => ProjectStore.Save(saved, p with { Microphone = new(saved) }));
        var caption = new Caption(0, 1, new string('x', 4096));
        var large = p with { Captions = Enumerable.Repeat(caption, ProjectStore.MaxProjectBytes / 4096).ToArray() };
        Throws<InvalidDataException>(() => ProjectStore.Save(saved, large));
        Check(File.ReadAllBytes(saved).SequenceEqual(snapshot) && File.ReadAllBytes(media).SequenceEqual(mediaContents));
        Check(!Directory.EnumerateFiles(folder, "*.tmp").Any());
    });
    Run("Only absolute local paths are accepted", () =>
    {
        Check(ProjectStore.Local(media));
        foreach (string path in new[] { "relative.mp4", "https://invalid.test/media", @"\\server\media", media + ":extra", media + "\0" })
            Check(!ProjectStore.Local(path));
    });
    Run("Missing source", () =>
    {
        ProjectStore.Save(saved, p with { Source = media + ".missing" });
        Throws<FileNotFoundException>(() => ProjectStore.Load(saved));
    });
    Run("Motion identifiers survive preset reordering and project round trips", () =>
    {
        Check(new Preferences().Motion == MotionMode.Fast);
        Check(MotionProfile.Presets.SequenceEqual([MotionMode.Fast, MotionMode.Smooth, MotionMode.Responsive]));
        Check((int)MotionMode.Smooth == 0 && (int)MotionMode.LegacySmooth == 1 && (int)MotionMode.Responsive == 2);
        foreach (var mode in Enum.GetValues<MotionMode>())
        {
            var model = p.WithMotion(mode);
            ProjectStore.Save(saved, model);
            var restored = ProjectStore.Load(saved);
            Check(restored.Camera == model.Camera && restored.Cursor.Blur == model.Cursor.Blur);
            Check(restored.Zooms[0].TimingFor(restored.Camera.Motion) == model.Zooms[0].TimingFor(mode));
            Check(restored.Camera.Tuning is null && !File.ReadAllText(saved).Contains("\"Tuning\""));
        }
    });
    Run("Global timing, pinning either side, then restoring the preset", () =>
    {
        var original = new ZoomClip(1, 4);
        var adjusted = new CameraTuning(true, .75, 1.25, 2, .33f, .8, -.3f);
        foreach (var preset in Enum.GetValues<MotionMode>())
        {
            var style = p.WithMotion(preset).Camera;
            var basis = original.TimingFor(preset);
            var neutral = style with { Tuning = new(true) };
            Check(original.TimingFor(neutral) == basis && neutral.EffectiveSafeArea == style.SafeArea &&
                neutral.TrackingRate == MotionProfile.For(preset).Tracking);
            var active = style with { Tuning = adjusted };
            Check(active is { ConnectionGap: .8, EffectiveSafeArea: .33f, CurveBias: -.3f });
            Check(active.TrackingRate == 2 * neutral.TrackingRate);
            var (enter, exit) = original.TimingFor(active);
            Near(enter, basis.In * .75);
            Near(exit, basis.Out * 1.25);
            foreach (bool left in new[] { false, true })
            {
                var edit = original.WithTiming(left, .375, active);
                Check(edit.TimingFor(active) == edit.TimingFor(style));
                Check(edit.TimingFor(style) == (left ? (.375, exit) : ((double)(float)enter, .375)));
                Check(edit.UsePresetTiming() == original && original.ExitTransition == null);
            }
        }
    });
    Run("Appearance slots and projects preserve active and dormant motion parameters", () =>
    {
        CameraSpring?[] springs = [null, new(), new(.25, 25, 2), new(4, 400, 80), new(1.6, 191, 12)];
        foreach (var spring in springs)
        foreach (bool use in new[] { false, true })
        {
            var values = new CameraTuning(use, .25, 2.5, 2.5f, .92f, 0, .9f) { Spring = spring };
            var camera = p.Camera with { Tuning = values };
            ProjectStore.Save(saved, p with { Camera = camera });
            var loaded = ProjectStore.Load(saved);
            Check(loaded.Camera.Tuning == values);
            var prefs = ProjectStore.LoadPreferences();
            prefs.Styles["All1"] = StylePreset.Take(loaded);
            ProjectStore.SavePreferences(prefs);
            var model = ProjectStore.LoadPreferences().Styles["All1"].Apply(p);
            Check(model.Camera == camera && model.Zooms == p.Zooms);
            Check(model.Camera.ActiveTuning == (use ? values : null));
            if (use) continue;
            Check(model.Camera.TrackingRate == p.Camera.TrackingRate &&
                model.Camera.EffectiveSafeArea == p.Camera.EffectiveSafeArea &&
                model.Camera.ConnectionGap == 1.35 && model.Camera.CurveBias == 0);
            Check(model.Zooms[0].TimingFor(model.Camera) == p.Zooms[0].Timing);
            Check((camera with { Tuning = values with { Enabled = true } }).ActiveTuning?.Spring == spring);
        }
    });
    Run("Corrupt overrides fall back at the narrowest valid boundary", () =>
    {
        var baseCamera = p.WithMotion(MotionMode.Fast).Camera;
        var values = new CameraTuning(true, 1.8, .25, .25f, .1f, 3, -.9f);
        Check(values.Valid && !(values with { Bias = float.NaN }).Valid);
        ProjectStore.Save(saved, p with { Camera = baseCamera });
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(saved))!;
        CameraStyle Read(CameraTuning tune, CameraSpring? spring = null)
        {
            var node = System.Text.Json.JsonSerializer.SerializeToNode(tune)!;
            if (spring != null) node["Spring"] = System.Text.Json.JsonSerializer.SerializeToNode(spring);
            json["Camera"]!["Tuning"] = node;
            File.WriteAllText(saved, json.ToJsonString());
            return ProjectStore.Load(saved).Camera;
        }
        Check(Read(values).Tuning == values);
        Check(Read(values, new()).ActiveTuning?.Spring == CameraSpring.Default);
        foreach (var bad in new CameraSpring[] { new(.249), new(4.01), new(Stiffness: 24.9),
            new(Stiffness: 401), new(Damping: 1.9), new(Damping: 81) })
            Check(Read(values, bad) == (baseCamera with { Tuning = values }));
        foreach (var bad in new[] { values with { Tracking = .24f }, values with { SafeArea = .95f },
            values with { Bias = -.91f }, values with { ExitScale = 0 }, values with { EnterScale = 2.6 },
            values with { ConnectionGap = -.2 }, values with { ConnectionGap = 3.01 } })
            Check(!bad.Valid && Read(bad, new()) == baseCamera);
    });
    Run("Glass settings survive reframe, undo, reopen and coexist with legacy magnify", () =>
    {
        var lens = new Annotation(2, 4, "loupe", Width: .36f, Height: .64f) { Loupe = new(3, .4f, .6f, true) };
        var marked = p with { Annotations = [lens, new(4, 5, "magnify")] };
        var history = new History(marked);
        history.Commit(marked.WithAspect(1));
        Check(history.Current.Annotations != marked.Annotations && history.Current.Annotations[0].Glass == lens.Glass);
        history.Undo();
        Check(history.Current == marked);
        ProjectStore.Save(saved, marked);
        Check(ProjectStore.Load(saved).Annotations.SequenceEqual(marked.Annotations));
        var prefs = ProjectStore.LoadPreferences();
        prefs.DrawingTools["loupe"] = new(AnnotationLook.Take(lens), lens.Width, lens.Height, Loupe: lens.Glass);
        ProjectStore.SavePreferences(prefs);
        var fresh = ProjectStore.LoadPreferences().DrawingTools["loupe"].Apply(new(8, 10, "loupe"));
        Check(fresh.Glass == lens.Glass && fresh.Width == lens.Width && fresh.Start == 8);
        foreach (var invalid in new LoupeStyle[] { new(.9f), new(6.01f), new(Shadow: -.01f), new(Refraction: 2) })
        {
            ProjectStore.Save(saved, p with { Annotations = [lens with { Loupe = invalid }] });
            Throws<InvalidDataException>(() => ProjectStore.Load(saved));
        }
    });
    Run("Legacy shortcut transition migration and saved motion profile", () =>
    {
        var legacy = p.WithMotion(MotionMode.Responsive) with
        {
            Shortcuts = new("elastic", "right", 1.3f, 2, false, "#649DFF")
        };
        ProjectStore.Save(saved, legacy);
        var restored = ProjectStore.Load(saved);
        Check(restored.Shortcuts == (legacy.Shortcuts with { Animation="fade" }));
        Check(restored.Camera == legacy.Camera && restored.Cursor.Smooth == legacy.Cursor.Smooth);
    });
    Run("Invalid projects are rejected", () =>
    {
        Project[] invalid =
        [
            p with { Version = 999 }, p with { Width = 0 }, p with { SourceDuration = -1 },
            p with { Clips = [] }, p with { Clips = [new(5, 1)] }, p with { Clips = [new(1, 26)] },
            p with { Clips = [new(1, 5, 0)] }, p with { Scene = new() { CropBottom = 1 } },
            p with { Audio = [new(media, -1, 0, 1)] }, p with { Captions = [new(3, 3, "bad")] },
            p with { SystemAudio = true, HasAudio = false }, p with { Microphone = new(media, -1) },
            p with { Microphone = new(media, MicrophoneTrack.MaxVolume + .01) }, p with { Microphone = new("") },
            p with { Microphone = new(media) { Voice = null! } },
            p with { Microphone = new(media) { Voice = new(false, -.01f) } },
            p with { Source = "relative.mp4" }, p with { Source = null! }, p with { Fps = 0 },
            p with { Clips = [null!] }, p with { Captions = [null!] }, p with { Audio = [null!] },
            p with { Annotations = [null!] }, p with { Zooms = [null!] }, p with { Audio = [new(null!, 0, 0, 1)] }
        ];
        foreach (var malformed in invalid)
        {
            ProjectStore.Save(saved, malformed);
            Throws<InvalidDataException>(() => ProjectStore.Load(saved));
        }
    });
    Run("Pointer loading shares standard shapes and preserves legacy defaults and extensions", () =>
    {
        ProjectStore.Save(saved, p with { PointerPath = pointer });
        using (var file = File.Create(pointer))
        using (var gzip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionLevel.Fastest))
            gzip.Write("""
                {"Samples":[{},{"Shape":"arrow","Y":0.25,"Time":1,"Extra":{"items":[1,2]}},
                  {"Sh\u0061pe":"\u0061rrow","Time":1,"X":1,"Down":true},{"Time":1,"Shape":"🖊️ 外部样式"},
                  {"Shape":"hidden","Time":2},{"Shape":"hidden","Time":3}],"Clicks":[],"Keys":[]}
                """u8);
        var samples = ProjectStore.Load(saved).Pointer.Samples;
        Check(samples.SequenceEqual(new PointerSample[] { new(0, 0, 0), new(1, 0, .25f),
            new(1, 1, 0, Down: true), new(1, 0, 0, "🖊️ 外部样式"), new(2, 0, 0, "hidden"), new(3, 0, 0, "hidden") }));
        Check(ReferenceEquals(samples[1].Shape, samples[2].Shape) && ReferenceEquals(samples[4].Shape, samples[5].Shape),
            "Repeated shape names allocated separate strings");
        string external = new('形', 100);
        PointerTrack custom = new([new(0, 0, 0, "Arrow"), new(1, 0, 0, external)], [], []);
        ProjectStore.SavePointer(pointer, custom);
        Check(ProjectStore.Load(saved).Pointer.Samples.SequenceEqual(custom.Samples));
    });
    Run("Pointer ordering and normalized bounds", () =>
    {
        ProjectStore.Save(saved, p with { PointerPath = pointer });
        PointerTrack[] invalid =
        [
            new([new(2, .4f, .7f), new(1, .5f, .5f)], [], []),
            new([new(0, .2f, .4f, null!)], [], []),
            new([new(0, .2f, .4f, Asset: 0)], [], []),
            new([], [new(1, .4f, 1.5f)], []),
            new([], [], [new(3, "Ctrl + V"), new(2, "Ctrl + C")])
        ];
        foreach (var track in invalid)
        {
            ProjectStore.SavePointer(pointer, track);
            Throws<InvalidDataException>(() => ProjectStore.Load(saved));
        }
    });
    Run("Inflated pointer data budget follows recording length, not compressed length", () =>
    {
        using (var file = File.Create(pointer))
        using (var gzip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionLevel.Fastest))
        {
            System.Text.Json.JsonSerializer.Serialize(gzip, PointerTrack.Empty);
            var blank = new byte[64 * 1024];
            Array.Fill(blank, (byte)' ');
            for (int i = 0; i < 640; i++) gzip.Write(blank);
        }
        ProjectStore.Save(saved, p with { PointerPath = pointer });
        Throws<InvalidDataException>(() => ProjectStore.Load(saved));
        ProjectStore.Save(saved, p with { PointerPath = pointer, SourceDuration = 3600 });
        Check(ProjectStore.Load(saved).Pointer.Samples.Length == 0);
    });
    Run("Broken pointer file is rejected", () =>
    {
        File.WriteAllText(pointer, "not a gzip stream");
        ProjectStore.Save(saved, p with { PointerPath = pointer });
        Throws<InvalidDataException>(() => ProjectStore.Load(saved));
    });
}
finally
{
    File.Delete(saved);
    File.Delete(pointer);
    File.Delete(media);
    File.Delete(Path.Combine(folder, "settings.json"));
    Directory.Delete(folder);
}
Console.WriteLine($"MioStudio core: {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
