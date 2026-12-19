using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using MioStudio.Core;
using SkiaSharp;
using static System.Math;

// Shared by the standalone generator and UiSmoke. This fixture never goes in
// the application's Tour directory. The cached video is synthetic and read-only.
internal static class TourFixture
{
    private const string Name = "Studio Tour";
    private static readonly string Folder = Path.GetFullPath(".tools/fixtures/studio-tour-v1");
    internal static string FileName => Path.Combine(Folder, Name + ".miostudio");

    internal static void Ensure()
    {
        if (File.Exists(FileName)) return;
        string temp = Folder + "-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(temp);
        Generate(temp);
        // Only expose a complete movie, project and pointer track to other runs.
        Directory.Move(temp, Folder);
    }

    private static void Generate(string dest)
    {
        const int W = Studio.W, H = Studio.H, rate = 60, seconds = 11;
        string ffmpeg = Path.GetFullPath(".tools/ffmpeg/ffmpeg.exe");
        if (!File.Exists(ffmpeg)) throw new FileNotFoundException("Run build/Get-FFmpeg.ps1 first.", ffmpeg);
        string output = Path.Combine(dest, Name + ".mp4");
        string pointer = Path.Combine(dest, Name + ".miopointer");
        string path = Path.Combine(dest, Name + ".miostudio");
        string sound = Path.Combine(dest, "sound.wav");

        (double T, float X, float Y)[] anchors = [
            (0,1094,650),(.4,1094,650),(1.25,1272,527),(1.75,1272,527),
            (2.65,1719,715),(3.68,1719,715),(4.46,1714,844),(4.65,1714,844),
            (5.61,1820,844),(5.9,1820,844),(6.52,1557,766),(7.36,1667,715),
            (7.92,1667,715),(8.53,1586,924),(8.94,1586,924),(9.66,1538,997),(11,1538,997)];
        double[] clicksAt = [1.35, 2.8, 4.65, 7.55, 8.7];
        PointerSample At(double t)
        {
            int i = Array.FindIndex(anchors, k => k.T > t);
            if (i < 0) i = anchors.Length - 1;
            var a = anchors[i - 1]; var b = anchors[i];
            float f = (float)((t - a.T) / (b.T - a.T));
            float phase = f * f * (3 - 2 * f);
            float x = a.X + (b.X - a.X) * phase;
            float y = a.Y + (b.Y - a.Y) * phase;
            if (i is 2 or 4 or 6 or 10 or 11 or 13 or 15) y -= MathF.Sin(MathF.PI * f) * 26;
            bool down = clicksAt.Any(c => t >= c && t < c + .11) || t >= 4.65 && t < 5.61;
            string shape = t >= 4.49 && t < 5.68 ? "custom" : (y > 698 && y < 734 && x >= 1646 ? "hand" : "arrow");
            return new(t, x / W, y / H, shape, down, shape switch { "arrow" => 0, "hand" => 1, _ => 2 });
        }

        // Original 32px sample icons stand in for three captured HCURSORs, so the
        // tour exercises role matching, hotspot alignment and custom tool replacement.
        CursorAsset ToolIcon(int x, int y, string path, SKColor fill)
        {
            using var bitmap = new SKBitmap(32, 32, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Transparent);
            using var outline = SKPath.ParseSvgPathData(path);
            using var paint = new SKPaint { Style=SKPaintStyle.Stroke, Color=new SKColor(24,17,44), StrokeWidth=2.8f, StrokeJoin=SKStrokeJoin.Round, IsAntialias=true };
            canvas.DrawPath(outline,paint);
            paint.Style=SKPaintStyle.Fill;
            paint.Color=fill;
            canvas.DrawPath(outline,paint);
            using var encoded=bitmap.Encode(SKEncodedImageFormat.Png,100);
            return new(32,32,x,y,encoded.ToArray());
        }
        var track = new PointerTrack(Enumerable.Range(0, seconds * 120 + 1).Select(i => At(i / 120d)).ToArray(),
            clicksAt.Select(t => new ClickEvent(t, At(t).X, At(t).Y)).ToArray(), [new KeyEvent(9.12, "Ctrl + S")])
        {
            Taps = [9.12],
            Assets = [
                ToolIcon(4,3, "M4 3 L25 18 L16 19 L21 28 L16 30 L11 20 L4 26 Z", SKColors.White),
                ToolIcon(11,2, "M9 16 V5 Q9 1 12 2 Q14 2 14 5 V12 Q16 9 19 12 Q21 10 23 13 Q28 12 28 17 V20 Q28 24 24 29 H12 L4 18 Q1 11 9 16 Z", SKColors.White),
                ToolIcon(16,16,"M2 16 L10 8 V14 H22 V8 L30 16 L22 24 V18 H10 V24 Z",new SKColor(255,222,136))
            ]
        };
        var project = new Project
        {
            Source = output,
            Width = W,
            Height = H,
            Fps = rate,
            SourceDuration = seconds,
            HasAudio = true,
            Clips = [new(0, seconds)],
            PointerPath = pointer,
            Pointer = track,
            Scene = new SceneStyle { Padding = .061f, Radius = 24, Color = "#653BF1", Color2 = "#FF506E", Shadow = .72f },
            Cursor = new CursorStyle { Style = "black", ShowKeys = true },
            Camera = new(Connect: false),
            Sounds = new(true, true, MouseVolume: .75f),
            Shortcuts = new("island"),
            CaptionStyle = new CaptionStyle(38, "#FFFFFF", .9f, .81f),
            Captions = [
                new(.84,2.22,"先选中海报上的丝带"),
                new(2.48,4.15,"试试暖色材质"),
                new(4.36,6.18,"拖动滑块，调整旋转角度"),
                new(7.12,8.98,"换回冷色，看看整体效果")
            ]
        };
        // Preserve the legacy edit rather than deriving new intervals from evolving
        // zoom suggestions. The insert/undo scenario uses the gap at 6.5 seconds.
        project = project.WithMotion(MotionMode.Fast) with
        {
            Zooms = [
                new(.8500000000000001, 6.116666666666666, 1.5f, .89270836f, .7033333f),
                new(7.05, 9.2, 1.5f, .86822915f, .59583336f)
            ]
        };
        void Music()
        {
            const int hz = 48000;
            int n = seconds * hz;
            using var writer = new BinaryWriter(File.Create(sound));
            writer.Write("RIFF"u8); writer.Write(36 + n * 2); writer.Write("WAVEfmt "u8); writer.Write(16);
            writer.Write((short)1); writer.Write((short)1); writer.Write(hz); writer.Write(hz * 2); writer.Write((short)2); writer.Write((short)16);
            writer.Write("data"u8); writer.Write(n * 2);
            int[] notes = [52, 59, 66, 71, 67, 64, 59, 62, 50, 57, 64, 69, 66, 62, 57, 61, 48, 55, 62, 67, 64, 60, 55, 59, 43, 50, 57, 62, 59, 55, 50, 55, 48, 55, 62, 64, 67, 71, 74, 79];
            var mix = new double[n];
            void Tone(double at, double freq, double gain, double decay, double attack)
            {
                int start = (int)(at * hz);
                for (int i = start; i < Math.Min(n, start + 6 * decay * hz); i++)
                {
                    double t = (i - start) / (double)hz, envelope = Min(1, t / attack) * Exp(-t / decay);
                    double a = Tau * freq * t;
                    mix[i] += gain * envelope * (Sin(a) + .27 * Sin(2.003 * a) + .14 * Sin(3.01 * a));
                }
            }
            for (int i = 0; i < notes.Length; i++)
            {
                double freq = 440 * Pow(2, (notes[i] - 69) / 12d);
                Tone(i * .245, freq, .06, .36, .012);
                Tone(i * .245 + .38, freq * 1.002, .021, .33, .035);
                if (i % 8 == 0) Tone(i * .245, freq * .5, .055, 1.12, .06);
            }
            for (int i = 0; i < n; i++)
            {
                double fade = Min(1, (n - i) / (.6 * hz));
                writer.Write((short)(Math.Clamp(mix[i] * fade, -1, 1) * short.MaxValue));
            }
        }
        Music();
        var psi = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true
        };
        foreach (string arg in new[]{"-v","error","-n","-f","rawvideo","-pix_fmt","bgra","-s",$"{W}x{H}","-framerate",rate.ToString(),"-i","pipe:0","-i",sound,
            "-c:v","libx264","-pix_fmt","yuv420p","-vf","scale=out_color_matrix=bt709","-colorspace","bt709","-color_primaries","bt709","-color_trc","bt709",
            "-threads","6","-g","60","-crf","14","-preset","veryfast","-c:a","aac","-b:a","160k","-movflags","+faststart",output}) psi.ArgumentList.Add(arg);
        using var studio = new Studio();
        using var frame = new SKBitmap(W, H, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(frame);
        using var proc = Process.Start(psi)!;
        for (int i = 0; i < seconds * rate; i++)
        {
            double t = i / (double)rate;
            studio.Draw(canvas, t);
            if (i % rate == 0) Console.WriteLine($"Encoding second {t + 1} / {seconds}");
            proc.StandardInput.BaseStream.Write(frame.GetPixelSpan());
        }
        proc.StandardInput.Close();
        proc.WaitForExit();
        if (proc.ExitCode != 0) throw new Exception("Demo encoding failed");
        ProjectStore.SavePointer(pointer, track);
        ProjectStore.Save(path, project);
        File.Delete(sound);
        // Legacy projects omit FilterChanges. Exercise the reader's default.
        var document = JsonNode.Parse(File.ReadAllBytes(path))!;
        document["Cursor"]!.AsObject().Remove("FilterChanges");
        ProjectStore.Atomic(path, stream => JsonSerializer.Serialize(stream, document));
        _ = ProjectStore.Load(path);
    }
}
