using System.Diagnostics;
using System.Security.Cryptography;
using MioStudio.Core;
using MioStudio.Media;
using MioStudio.Rendering;
using NAudio.Wave;
using SkiaSharp;
using static AudioPlayback;

static void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
}

// Explicit opt-in, since this test fetches the two real, pinned release archives.
if (args is ["--components"])
{
    var root = Path.GetFullPath(Path.Combine(".tools", "runtime-test-" + Guid.NewGuid().ToString("N")));
    AppContext.SetData("MioStudio.Profile", Path.Combine(root, "profile"));
    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
    var token = timeout.Token;
    Check(!RuntimeComponents.IsReady(root), "Empty component cache");
    try
    {
        await RuntimeComponents.EnsureAsync(root, null, new CancellationToken(true));
        throw new Exception("Cancelled component download completed");
    }
    catch (OperationCanceledException) { Check(!Directory.Exists(root), "Cancellation before download writes nothing"); }
    await Task.WhenAll(RuntimeComponents.EnsureAsync(root, null, token), RuntimeComponents.EnsureAsync(root, null, token));
    Check(RuntimeComponents.IsReady(root), "Concurrent first run produces a single verified cache");
    var file = Path.Combine(root, "vc", "msvcp140_1.dll");
    var timestamp = File.GetLastWriteTimeUtc(file);
    await RuntimeComponents.EnsureAsync(root, null, token);
    Check(File.GetLastWriteTimeUtc(file) == timestamp, "Second run reuses cache");
    var bytes = File.ReadAllBytes(file);
    bytes[0] ^= 1;
    File.WriteAllBytes(file, bytes);
    Check(!RuntimeComponents.IsReady(root), "Reject a modified DLL of unchanged length");
    await RuntimeComponents.EnsureAsync(root, null, token);
    Check(RuntimeComponents.IsReady(root), "Repair corrupted package");
    File.WriteAllText(Path.Combine(root, "ffmpeg", "extra.dll"), "unexpected");
    Check(!RuntimeComponents.IsReady(root), "Unexpected neighbouring binaries block activation");
    Directory.Delete(root, recursive: true);
    return;
}

var ramp=Enumerable.Repeat(1f,960).ToArray();
PreviewPlayer.ApplyMonitorGain(ramp,1,0);
Check(ramp[0]<1 && ramp[0]>.99f && ramp[0]==ramp[1] && ramp[478]==0 && ramp[959]==0,"Monitor mute applies stereo ramp");
Array.Fill(ramp,1f);
PreviewPlayer.ApplyMonitorGain(ramp,0,.75f);
Check(ramp[0]>0 && ramp[0]<.01f && ramp[478]==.75f && ramp[959]==.75f, "Continuous monitor gain recovery");

static void Generate(string path, int duration, string size, int fps)
{
    using var proc = new MediaProcess([
        "-f", "lavfi", "-i", $"testsrc2=duration={duration}:size={size}:rate={fps}",
        "-f", "lavfi", "-i", $"sine=duration={duration}:frequency=440:sample_rate=48000",
        "-c:v", "libx264", "-preset", "ultrafast", "-g", "60", "-threads", "4", "-c:a", "aac", path
    ], default);
    proc.Finish(default);
}

static async Task<Project> Open(string path)
{
    var info = await MediaProbe.ReadAsync(path);
    return new Project
    {
        Source = path, Width = info.Width, Height = info.Height, SourceDuration = info.Duration,
        Fps = info.Fps, HasAudio = info.HasAudio, Clips = [new(0, info.Duration)]
    };
}

static async Task Playback(Project project, int maxWidth)
{
    using var player = new PreviewPlayer(project, maxWidth);
    using (var end = await player.FrameAsync(project.Duration))
        Check(end.Width == maxWidth, "Direct seek to exclusive timeline end");
    var watch = Stopwatch.StartNew();
    var hashes = new Dictionary<int, string>();
    var frames = (int)Math.Min(project.Duration * project.Fps, 240);
    for (int i = 0; i < frames; i++)
    {
        using var image = await player.FrameAsync(i / project.Fps);
        if (i % 13 == 0 || i == frames - 1)
            hashes[i] = Convert.ToHexString(SHA256.HashData(image.GetPixelSpan()));
    }
    Console.WriteLine($"Sequential {project.Width}x{project.Height} → {maxWidth}px / {frames} frames in {watch.ElapsedMilliseconds} ms");
    watch.Restart();
    foreach (var (index, hash) in hashes.Reverse())
    {
        using var image = await player.FrameAsync(index / project.Fps);
        if (Convert.ToHexString(SHA256.HashData(image.GetPixelSpan())) != hash)
            throw new InvalidDataException("Seek and sequential playback differ at frame " + index);
    }
    Check(true, $"Sequential and reverse seeks match at {hashes.Count} samples in {watch.ElapsedMilliseconds} ms");
    using var cancel = new CancellationTokenSource();
    var abandoned = player.FrameAsync(project.Duration * .9, cancel.Token);
    cancel.Cancel();
    try { (await abandoned).Dispose(); }
    catch (OperationCanceledException) { }
    using var frame = await player.FrameAsync(0);
    Check(frame.Width == maxWidth, "Playback recovers after a cancelled seek");
}

static async Task Compare(Project edit, string output, double time)
{
    var exported = await Open(output);
    using var p = new PreviewPlayer(edit, edit.Width);
    using var video = new PreviewPlayer(exported, exported.Width);
    using var decoded = await p.FrameAsync(time);
    using var frame = await video.FrameAsync(time);
    using var bitmap = new SKBitmap(exported.Width, exported.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
    using var canvas = new SKCanvas(bitmap);
    using var renderer = new SceneRenderer();
    renderer.Draw(canvas, decoded, bitmap, edit, time, preview: true);
    var src = bitmap.GetPixelSpan();
    var dst = frame.GetPixelSpan();
    long total = 0;
    for (int i = 0; i < src.Length; i++) total += Math.Abs(src[i] - dst[i]);
    double delta = total / (bitmap.Width * bitmap.Height * 3.0);
    Check(delta < 9, $"Preview/export RGB mean absolute error at {time}s = {delta:F3} / 255");
}

var dir = Directory.CreateTempSubdirectory("MioStudio.MediaSmoke.");
AppContext.SetData("MioStudio.Profile", dir.FullName);
string FileInTest(string file) => Path.Combine(dir.FullName, file);
var src = FileInTest("视频 clip.mp4");
var wav = FileInTest("voice.wav");
var movie = FileInTest("edit.mp4");
var gif = FileInTest("edit.gif");
try
{
    MicrophoneTrack GenerateMic() => VoiceTests.GenerateMicrophone(FileInTest("独立麦克风.mic.flac"));
    if (args.Contains("--decode-benchmark"))
    {
        Generate(src, 2, "3840x2160", 60);
        DecodeBenchmark.Run(await Open(src));
        return;
    }
    if (args.Contains("--studio-benchmark"))
    {
        Generate(src, 4, args.Contains("--uhd") ? "3840x2160" : "1920x1080", 30);
        await StudioBenchmark.Run(await Open(src), movie, args.Contains("--hardware"));
        return;
    }
    if (args.Contains("--audio-preview"))
    {
        Generate(src, 4, "640x360", 30);
        await AudioPlayback.Run(await Open(src), GenerateMic(), realtime: true);
        return;
    }
    if (args.Contains("--cuts"))
    {
        Generate(src, 5, "1920x1080", 60);
        await CutPlayback.Run(await Open(src));
        return;
    }
    if (args.Contains("--audio-cuts"))
    {
        await RecordedAudioEdits.Run(dir.FullName);
        return;
    }
    if (args.Contains("--video-pipe"))
    {
        Generate(src, 4, "640x360", 30);
        await VideoPipeTests.Run(await Open(src), dir.FullName);
        return;
    }
    if (args.Contains("--ducking"))
    {
        Generate(src, 4, "320x180", 30);
        await DuckingTests.Run(await Open(src), GenerateMic(), dir.FullName);
        return;
    }
    if (args.Contains("--speech-audio"))
    {
        Generate(src, 4, "160x90", 30);
        SpeechAudioTests.Run(await Open(src), GenerateMic());
        await SpeechAudioTests.CheckProgress(await Open(src), wav);
        return;
    }
    if (args is ["--speech-progress", var model, var recording])
    {
        await SpeechAudioTests.CheckWhisper(await Open(recording), wav, model);
        return;
    }
    await CaptureTiming.Run(dir.FullName);
    if (args.Contains("--capture-timing")) return;
    Generate(src, 4, "640x360", 30);
    var original = await Open(src);
    Check(original is { Width: 640, Height: 360, HasAudio: true, Fps: 30, Duration: 4 }, "Probe AV metadata");
    await VideoPipeTests.Run(original, dir.FullName);
    await WebcamMediaTests.Run(original, dir.FullName);
    if (args.Contains("--webcam-media")) return;
    var mic = GenerateMic();
    await DuckingTests.Run(original, mic, dir.FullName);
    SpeechAudioTests.Run(original, mic);
    await SpeechAudioTests.CheckProgress(original, wav);
    await AudioPlayback.Run(original, mic);
    await RecordedAudioEdits.Run(dir.FullName);
    var thumbnails = await MediaProbe.ThumbnailsAsync(src, 12);
    Check(thumbnails.Length == 12 && thumbnails.All(i => i.IsFrozen && i.PixelWidth == 128), "Frozen thumbnails");
    var peaks = await MediaProbe.WaveformAsync(src, 128);
    Check(peaks.Length == 128 && peaks.Max() is > .05f and < .2f, "Bounded waveform peaks");
    var edit = original with
    {
        Clips = [new(.5, 1.5), new(2, 4, 2)],
        Volume = .55, SystemAudio = true, Microphone = mic with { Voice = new(true), Volume = MicrophoneTrack.MaxVolume },
        Audio = [new(src, .5, 1, 1.5, .8)],
        Captions = [new(.25, 1.8, "字幕 · MioStudio")],
        Zooms = [new(.25, 1.9, 1.5f, .7f, .4f, false)],
        Annotations = [new(.3, 1.8, "arrow")],
        Pointer = new([new(0, .2f, .3f), new(3, .8f, .75f)], [new(1.25, .45f, .4f)], [])
    };
    await Playback(edit, 480);
    var bottomLeft = StylePreset.Take(original with
    {
        Scene = new() { Aspect = 4d/3, CropAspect = 4d/3, CropRight = .625f, CropTop = .5f, Padding = 0 }
    }).Apply(edit);
    var framedPath = FileInTest("lower-left.mp4");
    var (width, height) = bottomLeft.OutputSize(360);
    await Exporter.ExportAsync(bottomLeft, framedPath, width, height, 30, 1, new ProgressLog(), default, false);
    Check((await MediaProbe.ReadAsync(framedPath)) is { Width: 480, Height: 360 }, "Preset changes MP4 canvas to 4:3");
    await Compare(bottomLeft, framedPath, .1);
    await Compare(bottomLeft, framedPath, 1.5);
    // No source audio. Two 1s slices, the second at 2x speed. Include one
    // removed key and a long drag with a real release in the first slice.
    var fx = edit with
    {
        Volume = 0, Audio = [], HasAudio = false, SystemAudio = false, Microphone = null, Captions = [], Annotations = [],
        Cursor = new() { Visible = false, ShowKeys = true },
        Shortcuts = new("island"),
        Sounds = new(true, true),
        Pointer = new([new(.65, .2f, .3f, Down: true), new(.95, .4f, .3f)],
            [new(.65, .2f, .3f)], [new(.62, "Ctrl + S"), new(2.5, "Ctrl + S")])
            { Taps = [1.71, 2.5, 3.2] }
    };
    static float Peak(float[] samples, double a, double b) =>
        samples[(int)(a * 96000)..(int)(b * 96000)].Max(v => Math.Abs(v));
    var fast = original with { Clips = [new(0, 4, 20)] };
    var fastAudio = MixSamples(fast, 0, 1920);
    Check(fastAudio.Length == 19200 && Peak(fastAudio, .025, .15) > .01, "20x source audio is audible and 200 ms long");
    using (var live = new VideoDecoder(fast, 480))
    using (var export = new VideoDecoder(fast, 480, 30))
    using (var exact = new VideoDecoder(original, 480))
    {
        for (int i = 0; i < 12; i++)
        {
            var time = VideoDecoder.PreviewTime(fast, i / 60d + .002);
            using var frame = live.Frame(time, default, true);
            using var expected = exact.Frame(i / 3d, default);
            Check(frame.GetPixelSpan().SequenceEqual(expected.GetPixelSpan()), $"20x live source frame {i * 10}");
            if (i % 2 != 0) continue;
            using var output = export.Frame(i / 60d, default);
            Check(output.GetPixelSpan().SequenceEqual(expected.GetPixelSpan()), $"20x export source frame {i * 10}");
        }
        using var paused = live.Frame(.075, default);
        using var expectedPause = exact.Frame(1.5, default);
        Check(paused.GetPixelSpan().SequenceEqual(expectedPause.GetPixelSpan()), "20x scrub retains exact frame precision");
    }
    var fastMovie = FileInTest("20x.mp4");
    await Exporter.ExportAsync(fast, fastMovie, 640, 360, 30, 1, new ProgressLog(), default, false);
    var fastInfo = await MediaProbe.ReadAsync(fastMovie);
    Check(fastInfo.HasAudio && Math.Abs(fastInfo.Duration - .2) < .03, $"20x MP4 with sound, duration {fastInfo.Duration}");
    await Compare(fast, fastMovie, .1);
    float[] full = MixSamples(fx, 0, 8192);
    Check(full.Length == 192000 && full.SequenceEqual(MixSamples(fx, 0, 131)) &&
        full.AsSpan(122880).SequenceEqual(MixSamples(fx, 1.28, 401)), "One-shot PCM identical across buffer sizes and mid-note seeks");
    Check(Peak(full,0,.15)==0 && Peak(full,.15,.3)>.005 && Peak(full,.45,.61)>.005 &&
        Peak(full,.7,1.25)==0 && Peak(full,1.25,1.6)>.005 && Peak(full,1.6,1.95)>.005,
        "Distinct down, delayed up, cropped taps and 2x keyboard timing");
    var mechanical = MixSamples(fx with { Sounds = new(true, false, "mechanical") }, 0, 777);
    foreach (var click in new[] { full, mechanical })
        Check(Peak(click, .14, .15) == 0 && Peak(click, .15, .16) > .005 &&
              Peak(click, .44, .45) == 0 && Peak(click, .45, .46) > .005,
            "Mouse down and up are audible within 10 ms of each edge and never early");
    Check(Peak(mechanical,.15,.3)>.005 && Peak(mechanical,.45,.61)>.005 && Peak(mechanical,1,2)==0 &&
        !mechanical.AsSpan(0,96000).SequenceEqual(full.AsSpan(0,96000)), "Mechanical preset and independent keyboard mute");
    var repeat = fx with { Clips=[new(2,4,2), new(2,4,2)] };
    var repeated = MixSamples(repeat,0,500);
    Check(repeated.AsSpan(0,96000).SequenceEqual(repeated.AsSpan(96000)), "Duplicate clips replay the same keyboard samples");
    var split = fx with { Clips = [new(.5,.65), new(.65,1.5),new(2,4,2)] };
    Check(full.SequenceEqual(MixSamples(split,0,1600)), "Half-open split plays click exactly once");
    using (var speechMix = new AudioMix(fx, 0, default, includeEffects:false))
        Check(!speechMix.HasAudio,"No simulated keystrokes sent to transcription");
    var fxPath = FileInTest("events.mp4");
    var savedStyle = StylePreset.Take(fx with { Sounds = new(true, true, "mechanical", .6f, .45f) });
    var restored = savedStyle.Apply(fx with { Sounds = new() });
    Check(MixSamples(restored, 0, 777).SequenceEqual(MixSamples(fx with { Sounds = new(true, true, "mechanical", .6f, .45f) }, 0, 777)),
        "Preset restores mechanical click, release, typing and independent volumes in the mix");
    await Exporter.ExportAsync(restored, fxPath,640,360,30,1,new ProgressLog(),default,false);
    Check((await MediaProbe.ReadAsync(fxPath)).HasAudio, "Action audio alone creates the MP4 track");
    var audio = DecodeAudio(fxPath);
    Check(Peak(audio,.15,.3)>.004 && Peak(audio,.45,.61)>.004 && Peak(audio,.7,1.20)<.0001 &&
        Peak(audio,1.25,1.6)>.004 && Peak(audio,1.6,1.95)>.004, "Decoded AAC matches click and typing windows");
    await Compare(fx,fxPath,.5);
    await Compare(fx,fxPath,1.5);

    // Measure the visible hand on the encoded frames, independently of the
    // pressure formula. Solid black isolates the hand's coverage from the video.
    var black = FileInTest("black.mp4");
    using (var fixture = new MediaProcess(["-f", "lavfi", "-i", "color=black:s=640x360:r=60:d=0.65",
        "-c:v", "libx264", "-an", black], default)) fixture.Finish(default);
    var tap = (await Open(black)) with
    {
        Scene = new() { Padding = 0, Radius = 0, Shadow = 0, Background = "solid", Color = "#000000" },
        Pointer = new([new(0, .5f, .5f, "hand"), new(.2, .5f, .5f, "hand", true),
            new(.4, .5f, .5f, "hand")], [new(.2, .5f, .5f)], []),
        Cursor = new() { Size = 10, Blur = 2, Shadow = false },
        Sounds = new(Mouse: true)
    };
    foreach (int fps in new[] { 30, 60 })
    {
        var path = FileInTest($"press-{fps}.mp4");
        await Exporter.ExportAsync(tap, path, 640, 360, fps, 2, new ProgressLog(), default, false);
        using var reader = new VideoDecoder(await Open(path), 640);
        double Ink(double time)
        {
            using var frame = reader.Frame(time, default);
            var bytes = frame.GetPixelSpan();
            long sum = 0;
            for (int i = 0; i < bytes.Length; i += 4) if (bytes[i] > 12) sum += bytes[i];
            return sum;
        }
        double idle = Ink(0);
        double Scale(double time) => Math.Sqrt(Ink(time) / idle);
        double start = Scale(.1), early = Scale(.1 + 1d / 30);
        double before = Scale(.2 - 1d / fps), down = Scale(.2), held = Scale(.4);
        double rising = Scale(.5), up = Scale(.6);
        Check(Math.Abs(start - 1) < .01 && Math.Abs(early - .959) < .015 &&
            before < early && before > down + .005 && Math.Abs(down - .84) < .015 &&
            Math.Abs(held - down) < .01 && rising > held && rising < up && Math.Abs(up - 1) < .02,
            $"MP4 at {fps} fps: start {start:P1}, early {early:P1}, before {before:P1}, down {down:P1}, held {held:P1}, rising {rising:P1}, restored {up:P1}");
        var clicks = DecodeAudio(path);
        Check(Peak(clicks, .125, .195) < .001 && Peak(clicks, .2, .213) > .005 &&
            Peak(clicks, .35, .395) < .001 && Peak(clicks, .4, .413) > .005,
            $"Mouse sounds stay on the physical down and up edges at {fps} fps");
    }
    var sparse = FileInTest("variable.mp4");
    using (var fixture = new MediaProcess([
        "-f", "lavfi", "-i", "testsrc2=size=320x240:rate=60:duration=8",
        "-vf", "select='if(between(t,2,4),not(mod(n,60)),not(mod(n,2)))'",
        "-fps_mode", "vfr", "-c:v", "libx264", "-g", "240", "-an", sparse
    ], default)) fixture.Finish(default);
    await Playback(await Open(sparse), 320);
    var independent = edit with { Volume = 0, Microphone = mic with { Volume = 0 } };
    await Exporter.MixWaveAsync(independent, wav, default);
    using (var wave = new WaveFileReader(wav))
        Check(wave.WaveFormat is { Channels: 1, SampleRate: 16000, BitsPerSample: 16 } && wave.SampleCount == 32000,
            "Two seconds of mono 16kHz speech input");
    var waveform = await MediaProbe.WaveformAsync(wav, 20);
    Check(waveform[2] == 0 && waveform[6] > .03 && waveform[12] == 0, "Independent clip timing and original mute");
    await Exporter.MixWaveAsync(edit with { Volume = 0, Audio = [] }, wav, default);
    var speech = DecodeAudio(wav);
    Check(VoiceTests.Tone(speech, .25, 960) > .03 && Peak(speech, 1.1, 1.3) < .001 &&
        VoiceTests.Tone(speech, 1.7, 1640) > .03, "Speech WAV uses solo microphone after trim and speed change");
    try
    {
        await Exporter.MixWaveAsync(edit, mic.Path, default);
        throw new Exception("Microphone overwrite was allowed");
    }
    catch (IOException) { Check(true, "Refuse to overwrite the microphone sidecar"); }
    double boosted = VoiceTests.Tone(MixSamples(edit), .25, 960);
    foreach (bool hardware in new[] { false, true })
    {
        var progress = new ProgressLog();
        await Exporter.ExportAsync(edit, movie, 640, 360, 30, 1, progress, default, hardware);
        var info = await MediaProbe.ReadAsync(movie);
        Check(info is { Duration: 2, Fps: 30, HasAudio: true } && progress.Last == 1,
            $"MP4 after cuts, variable speeds and mix (hardware preference = {hardware})");
        var soundtrack = DecodeAudio(movie);
        Check(boosted > .15 && Math.Abs(VoiceTests.Tone(soundtrack, .25, 960) / boosted - 1) < .08,
            "MP4 retains the full amplified microphone level of the preview mix");
        Check(VoiceTests.Tone(soundtrack, .25, 440) > .015 && VoiceTests.Tone(soundtrack, .25, 960) > .03 &&
            VoiceTests.Tone(soundtrack, 1.7, 1640) > .03, "Decoded MP4 contains system and microphone after edits");
        await Compare(edit, movie, .8);
        await Compare(edit, movie, 1.5);
    }
    await Exporter.ExportAsync(edit, gif, 320, 180, 10, 1, new ProgressLog(), default);
    Check((await MediaProbe.ReadAsync(gif)) is { Duration: 2, HasAudio: false, Width: 320, Height: 180 }, "Animated GIF");
    var old = SHA256.HashData(File.ReadAllBytes(movie));
    using var cts = new CancellationTokenSource();
    try
    {
        await Exporter.ExportAsync(edit, movie, 1280, 720, 60, 1, new ProgressLog(cts), cts.Token, false);
        throw new Exception("Cancellation was ignored");
    }
    catch (OperationCanceledException) { }
    Check(SHA256.HashData(File.ReadAllBytes(movie)).SequenceEqual(old) && !dir.EnumerateFiles(".mio-*").Any(),
        "Cancellation keeps previous output and removes staging files");
    // Inject a failure on the render worker while both pipes can be active.
    try
    {
        await Exporter.ExportAsync(edit, movie, 1280, 720, 60, 1, new FaultProgress(), default, false)
            .WaitAsync(TimeSpan.FromSeconds(15));
        throw new Exception("Failed worker reported success");
    }
    catch (InvalidOperationException e) when (e.Message == FaultProgress.Message) { }
    Check(SHA256.HashData(File.ReadAllBytes(movie)).SequenceEqual(old) && !dir.EnumerateFiles(".mio-*").Any(),
        "Pipeline failure joins both pipes, removes staging and preserves the previous result");
    try
    {
        await Exporter.ExportAsync(edit, src, 320, 180, 30, 0, new ProgressLog(), default);
        throw new Exception("Original media overwrite was allowed");
    }
    catch (IOException) { Check(true, "Refuse to overwrite originals"); }

    if (args.Contains("--stress"))
    {
        var hd = FileInTest("hd.mp4");
        Generate(hd, 4, "1920x1080", 60);
        await Playback(await Open(hd), 1280);
        var longer = FileInTest("long.mp4");
        Generate(longer, 300, "640x360", 30);
        var fiveMinutes = await Open(longer);
        var watch = Stopwatch.StartNew();
        await Exporter.ExportAsync(fiveMinutes, movie, 640, 360, 30, 1, new ProgressLog(), default, false);
        Check((await MediaProbe.ReadAsync(movie)) is { Duration: 300, HasAudio: true }, "5-minute MP4 audio + video");
        Console.WriteLine($"9000 frames in {watch.Elapsed.TotalSeconds:F2}s, app peak working set " +
                          $"{Process.GetCurrentProcess().PeakWorkingSet64 / 1048576} MiB (excludes codec processes)");
    }
}
finally
{
    // Preview disposal is asynchronous; the codec may still be releasing the fixture.
    foreach (var file in dir.EnumerateFiles())
    {
        for (int attempt = 0; ; attempt++)
        {
            try { file.Delete(); break; }
            catch (IOException) when (attempt < 40) { await Task.Delay(25); }
        }
    }
    dir.Delete();
}

sealed class ProgressLog(CancellationTokenSource? cancel = null) : IProgress<double>
{
    public double Last { get; private set; }
    public void Report(double value)
    {
        if (value < Last || value > 1) throw new Exception("Invalid progress");
        Last = value;
        if (value is > .1 and < 1) cancel?.Cancel();
    }
}

sealed class FaultProgress : IProgress<double>
{
    internal const string Message = "Injected render progress error";
    public void Report(double value)
    {
        if (value is > .1 and < 1) throw new InvalidOperationException(Message);
    }
}
