using System.Diagnostics;
using MioStudio.Core;
using MioStudio.Rendering;
using SkiaSharp;

static class WebcamTests
{
    static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception("Webcam: " + what);
    }

    internal static void Run(Project plain)
    {
        var corner = new WebcamPlacement(0,1,.5f);
        var normal = new WebcamLayout(1920,1080,.5f);
        var zoom = normal with { Progress = 1 };
        Check(normal.Box(corner) == SKRect.Create(60,480,540,540), "resting bounds");
        Check(zoom.Box(corner) == SKRect.Create(32,616,432,432), "compact bounds");
        Check((zoom with { Shrink=0 }).Box(corner) == normal.Box(corner), "zero shrink must not drift");
        foreach (var inset in new[] { 0f, 88f, WebcamTrack.MaxMargin })
        {
            var layout = new WebcamLayout(1920, 1080, WebcamPlacement.Maximum, BaseMargin: inset);
            var box = layout.Box(corner);
            Check(box.Left == inset && box.Bottom == 1080 - inset, "two-edge margin");
            Check(layout.Place(box.Left, box.Top) is { X: 0, Y: 1 }, "custom margin drag inversion");
            var compact = layout with { Progress = 1 };
            Check(Math.Abs(compact.Margin - inset * 32 / 60) < .001f, "margin scales with the zoom");
        }
        foreach (var p in new[]{corner,new(1,0,.5f),new(.34f,.56f,.5f),new(0,0,.5f),new(1,1,.5f)})
        {
            var layout = new WebcamLayout(720,1280,p.Size,.61f,.46f);
            var b = layout.Box(p);
            var q = layout.Place(b.Left,b.Top);
            Check(Math.Abs(q.X-p.X)+Math.Abs(q.Y-p.Y)<.00001f && Math.Abs(b.Width-720*.5*(1-.61*.46))<.002,"drag inversion");
        }
        var lens = new ZoomClip(.2,4,1.5f,Follow:false,Transition:.75f,ExitTransition:.68);
        foreach (MotionMode mode in Enum.GetValues<MotionMode>())
        {
            var p = plain with { Zooms=[lens],Camera=new(Motion:mode) };
            var curve = new ZoomCurve(p);
            var joined = new ZoomCurve(p with { Zooms=[lens,new(4.3,7.8,2.1f)] });
            for (int f=0;f<=300;f++)
            {
                double t=f/60d;
                Check(Math.Abs(curve.WebcamProgress(t)-(curve.At(t)-1)*2)<.00001,"shutter and zoom timing");
                if (t>=2) Check(joined.WebcamProgress(t)==1,"no pulse between zooms");
            }
        }
        var track = new WebcamTrack("test",8,[new(0,new(.5f,.5f,.4f))]) {LightAngle=270};
        using var video = new SKBitmap(720,720,SKColorType.Bgra8888,SKAlphaType.Opaque);
        video.Erase(SKColors.SeaGreen);
        using var source = new SKBitmap(960,540);
        source.Erase(SKColors.White);
        using var output = new SKBitmap(960,540);
        using var canvas = new SKCanvas(output);
        using var renderer = new SceneRenderer();
        using var opaque = new SKBitmap(960,540,SKColorType.Bgra8888,SKAlphaType.Opaque);
        using var exporter = new SceneRenderer();
        using var exportCanvas = new SKCanvas(opaque);
        var scene = plain with { Zooms=[lens], Camera=new(Blur:0) };
        void Draw(WebcamTrack camera, double t=0, bool preview=false) =>
            renderer.Draw(canvas,source,output,scene with { Webcam=camera },t,preview,video);
        int Luma(int x) => output.GetPixel(x,270).Red;
        Draw(track);
        Check(Luma(605)<243 && Luma(355)>250 && Luma(480)==SKColors.SeaGreen.Red,"rightward shadow");
        int right=Luma(605);
        Draw(track with {Shadow=.9f});
        Check(Luma(605)<right,"strength");
        Draw(track with {LightAngle=90});
        Check(Luma(355)<243 && Luma(605)>250,"light angle");
        byte[] sharp=output.GetPixelSpan().ToArray();
        Draw(track with {LightAngle=90,Softness=1.7f});
        Check(!output.GetPixelSpan().SequenceEqual(sharp),"penumbra");
        Draw(track with {Roundness=1});
        Check(Luma(605)<243 && output.GetPixel(382,172).Red>245,"circular image and directional shadow");
        Draw(track with {Roundness=0});
        Check(output.GetPixel(382,172).Red==SKColors.SeaGreen.Red,"square switches clip and shadow");
        Draw(track with {PhysicalShadow=false,Roundness=1});
        Check(Math.Abs(Luma(605)-Luma(355))<4 && Luma(605)<255,"symmetric ordinary shadow");
        using (var split=new SKCanvas(video))
        using (var ink=new SKPaint {Color=SKColors.Coral})
        {
            split.DrawRect(0,0,360,720,ink);
            Draw(track with {Mirror=true,Roundness=1});
            Check(Luma(420)==SKColors.SeaGreen.Red && Luma(540)==SKColors.Coral.Red && Luma(605)<243,
                "mirror leaves light direction unchanged");
        }
        video.Erase(SKColors.SeaGreen);
        var outline = new FrameBorder { Enabled = true, Width = 6, Color = "#DA52AB" };
        var framed = track with { Outline = outline, Roundness = 0, Shadow = 0 };
        Draw(framed);
        var line = SKColor.Parse(outline.Color);
        Check(output.GetPixel(374,270) == line && output.GetPixel(585,270) == line &&
            output.GetPixel(480,164) == line && output.GetPixel(480,375) == line &&
            output.GetPixel(375,270) == SKColors.SeaGreen && output.GetPixel(371,270) == SKColors.White,
            "three inside pixels at 540p with no bleed");
        Draw(framed with { Outline = outline with { Opacity = .5f } });
        Check(Math.Abs(2 * Luma(373) - line.Red - SKColors.SeaGreen.Red) <= 2, "half opacity");
        Draw(framed with { Outline = outline with { Opacity = 0 } });
        Check(Luma(373) == SKColors.SeaGreen.Red, "zero opacity");
        Draw(framed with { Roundness = 1, Mirror = true });
        Check(output.GetPixel(382,172) == SKColors.White && output.GetPixel(373,270) == line,
            "mirrored circular contour");
        Draw(framed with { Outline = FrameBorder.Off });
        Check(Luma(373) == SKColors.SeaGreen.Red, "no stale border");
        Console.WriteLine("PASS webcam border width, alpha, clipping and shape");
        Draw(track with {Visible=false});
        Check(Luma(480)==255 && Luma(605)==255,"hidden");
        var moving = track with {Keys=[new(0,new(0,1,.36f)),new(1,new(0,1,.36f)),new(2,new(1,0,.36f))]};
        foreach (double t in new[]{0,.32,1.5,2.7,3.47,4.2})
        {
            var outlined = moving with { Outline = outline };
            Draw(outlined,t,true);
            byte[] preview=output.GetPixelSpan().ToArray();
            exporter.Draw(exportCanvas,source,opaque,scene with {Webcam=outlined},t,webcam:video);
            Check(opaque.GetPixelSpan().SequenceEqual(preview),"preview and export");
            Draw(outlined with {Blur=0},t);
            Check(output.GetPixelSpan().SequenceEqual(preview)==(t is 0 or 2.7 or 4.2),"blur only during motion");
        }
        // A horizontal sweep over white must not leave a staircase of hard
        // replicas. Measure coverage at the straight edge, away from corners.
        Draw(moving with { Shadow=0, Blur=2 },1.5);
        int shades = Enumerable.Range(375,50).Select(Luma).Where(l=>l>50 && l<250).Distinct().Count();
        Check(shades>=18 && Math.Abs(Luma(480)-SKColors.SeaGreen.Red)<3,"continuous edge exposure");
        Avoidance(plain, track, source, video, canvas, output, renderer, exporter, exportCanvas, opaque);
        var still = moving with {Keys=[moving.Keys[0]]};
        using var painter=new WebcamPainter();
        var cam = new Camera();
        cam.At(scene,0,1280,720);
        using var dest=new SKBitmap(1280,720);
        using var c=new SKCanvas(dest);
        foreach (var test in new[]{still,moving})
        {
            void Frame(double t) => painter.Draw(c,video,test,cam,t,t,plain.Clips[0],dest);
            Frame(1.5);
            var watch=Stopwatch.StartNew();
            for(int i=0;i<48;i++) Frame(1.1+i/60d);
            Console.WriteLine($"Webcam at 720p ({(test==still?"hold":"travel")}): {watch.Elapsed.TotalMilliseconds/48:0.00} ms/frame");
        }
        Console.WriteLine("PASS webcam placement, timing, shadows, motion blur, preview/export parity");
    }

    private static void Avoidance(Project plain, WebcamTrack sourceTrack, SKBitmap source, SKBitmap video,
        SKCanvas canvas, SKBitmap output, SceneRenderer renderer, SceneRenderer exporter, SKCanvas exportCanvas, SKBitmap opaque)
    {
        var track = sourceTrack with { AvoidCursor = true, Roundness = 1 };
        var scene = plain with { Webcam = track, Cursor = new() { Smooth = 0, Blur = 0 },
            Pointer = new([new(0, .5f, .5f, "hidden"), new(1, .5f, .5f),
                new(1.5, .5f, .5f, "hidden"), new(1.6, .5f, .5f), new(2, .5f, .5f, "hidden")], [], []) };
        var camera = new Camera();
        var pointer = new EditedPointer();
        using var painter = new WebcamPainter();
        float At(Project p, double t, int w = 960, int h = 540)
        {
            camera.At(p, t, w, h);
            return painter.Opacity(p, p.Webcam!, camera, pointer, t, w, h);
        }
        Project Fixed(float x, float y) => scene with { Pointer = new([new(0, x, y)], [], []) };
        Check(At(scene, .7) == 1 && At(scene, .91) is > .45f and < .55f && At(scene, 1.1) == 0, "anticipate contact");
        Check(At(scene, 1.56) == 0 && At(scene, 2.1) == 0 && At(scene, 2.3) is > 0 and < 1 && At(scene, 2.5) == 1,
            "brief exits do not flash, longer exits ease back");
        Check(At(scene with { Cursor = scene.Cursor with { Visible = false } }, 1.2) == 1 &&
            At(scene with { Webcam = sourceTrack }, 1.2) == 1 && At(plain with { Webcam = track }, 1.2) == 1,
            "off switch, invisible cursor or absent track bypass avoidance");
        var corner = Fixed(.397f, .32f);
        Check(At(Fixed(.613f, .5f), 1) == 1 && At(Fixed(.612f, .5f), 1) == 0,
            "resting near the edge never leaves the inset half dissolved");
        Check(At(corner, 1) == 1 && At(corner with { Webcam = track with { Roundness = 0 } }, 1) == 0,
            "clear circle corners do not trigger");
        var zoom = Fixed(.59f, .5f);
        Check(At(zoom, 1) == 0 && At(zoom with { Zooms = [new(0, 5, 2, Follow: false)] }, 2) == 1,
            "check overlap after camera projection");
        Check(At(Fixed(.5f, .5f) with { Scene = plain.Scene with { CropLeft = .6f } }, 1) == 1,
            "cropped pointers cannot trigger");
        Check(At(scene with { Clips = [new(0, .8), new(2.1, 4)] }, .8) == 1, "skip removed visits");
        Check(At(scene with { Clips = [new(0, 4, 2)] }, .6) == 0, "retimed visit");
        Check(At(scene, .91) == At(scene, .91, 1920, 1080), "resolution-independent envelope");
        foreach (double t in new[] { 1.1, .91, 2.3, .76, 1.56, .91 })
        {
            renderer.Draw(canvas, source, output, scene, t, true, video);
            exporter.Draw(exportCanvas, source, opaque, scene, t, webcam: video);
            Check(opaque.GetPixelSpan().SequenceEqual(output.GetPixelSpan()), "scrub and export at " + t);
            if (t == 1.1) Check(output.GetPixel(420,270).Red == 255 && output.GetPixel(605,270).Red == 255,
                "inset and shadow vanish together");
            if (t == .91)
            {
                Check(output.GetPixel(480,270).Red is > 130 and < 175, "transparent dissolve");
                int levels = Enumerable.Range(145, 34).Select(y => output.GetPixel(480,y).Red).Distinct().Count();
                Check(levels > 12, "Gaussian defocus softens the silhouette");
                Check(output.GetPixel(480,162).Red < 202, "small expansion about the center");
            }
        }
        Console.WriteLine("PASS webcam avoidance, margins, projection, dissolve, seeks and export parity");
    }
}
