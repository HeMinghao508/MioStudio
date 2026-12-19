using MioStudio.Core;
using MioStudio.Rendering;
using SkiaSharp;
using System.Diagnostics;

// Reproducible comparison of real SceneRenderer output, using only synthetic
// samples. The two splices remove four source seconds apiece.
internal static class MotionCompare
{
    const int W = 1536, H = 864, Rate = 60, Seconds = 8;
    const int Strip = 1140, Tall = 168;
    static PointerTrack Trace()
    {
        (double Time, float X, float Y)[] points = [
            (0,.1f,.45f),(.43,.1f,.45f),(.9,.46f,.28f),(1.2,.38f,.58f),
            (1.45,.5f,.31f),(1.84,.19f,.51f),(2.35,.19f,.51f),(3,.19f,.51f),
            (7,.84f,.51f),(7.75,.84f,.51f),(8.23,.5f,.27f),(8.5,.64f,.55f),
            (8.82,.76f,.36f),(9.45,.76f,.36f),(13.45,.11f,.54f),(14.1,.11f,.54f),
            (14.76,.5f,.26f),(15.22,.88f,.47f),(16.1,.88f,.47f)];
        double[] taps = [1.05,2.977,7.055,8.32,13.465,15.28];
        PointerSample Sample(double t)
        {
            int i = Array.FindIndex(points,a=>a.Time>t);
            var a=points[i-1]; var b=points[i];
            float u = PointerMotion.Ease((t-a.Time)/(b.Time-a.Time));
            return new(t,float.Lerp(a.X,b.X,u),float.Lerp(a.Y,b.Y,u), Down:taps.Any(s=>t>=s && t<s+.132));
        }
        return new(Enumerable.Range(0,16*120+1).Select(i=>Sample(i/120d)).ToArray(),
            taps.Select(t=>new ClickEvent(t,Sample(t).X,Sample(t).Y)).ToArray(),[]);
    }

    internal static void Export()
    {
        Directory.CreateDirectory("artifacts");
        string file = Path.GetFullPath("artifacts/MioStudio-0.6.0-Motion.mp4");
        var psi = new ProcessStartInfo(Path.GetFullPath(".tools/ffmpeg/ffmpeg.exe")) {
            UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true,
            ArgumentList={"-v","error","-y","-f","rawvideo","-s",$"{W}x{H}","-pix_fmt","bgra","-r","60",
                "-i","pipe:0","-an","-c:v","libx264","-threads","4","-crf","15","-preset","veryfast",
                "-pix_fmt","yuv420p","-movflags","+faststart", file}
        };
        using var frame = new SKBitmap(W,H,SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var draw = new SKCanvas(frame);
        using var plate = new SKBitmap(Strip,Tall,SKColorType.Bgra8888,SKAlphaType.Opaque);
        using var pixels = new SKBitmap(plate.Info);
        using var output = new SKCanvas(pixels);
        using var brush = new SKPaint { IsAntialias=true };
        using var face = SKTypeface.FromFamilyName("Microsoft YaHei UI", SKFontStyle.Bold);
        using var type = new SKFont(face,30);
        using var latin = SKTypeface.FromFamilyName("Segoe UI Semibold");
        void Text(string text, float x, float y, float size, string color, bool zh=false)
        {
            type.Typeface=zh?face:latin;
            type.Size=size;
            brush.Color=SKColor.Parse(color);
            draw.DrawText(text,x,y,type,brush);
        }
        using (var grid = new SKCanvas(plate))
        {
            using var shader=SKShader.CreateLinearGradient(new(0,0),new(Strip,Tall),[SKColor.Parse("#253254"),SKColor.Parse("#363566"),SKColor.Parse("#253254")],null,SKShaderTileMode.Clamp);
            using var fill=new SKPaint {Shader=shader};
            grid.DrawPaint(fill);
            brush.Color=SKColor.Parse("#387994D9");
            for(int x=12;x<Strip;x+=24)
                for(int y=12;y<Tall;y+=24) grid.DrawCircle(x,y,1.4f,brush);
        }
        using var render = new SceneRenderer();
        var video = new Project
        {
            Source="synthetic", Width=Strip,Height=Tall,Fps=Rate,SourceDuration=16,
            Clips=[new(0,3),new(7,9.45),new(13.45,16)],Pointer=Trace(),
            Scene=new() {Padding=0,Radius=0,Shadow=0},
            Cursor=new() {Style="tahoe-inverted",Size=3.8f,Effect="ripple"}
        };
        var styles=MotionProfile.Presets.Select(video.WithMotion).ToArray();
        string[] labels=["快速","平滑","灵敏"], names=["Fast","Smooth","Responsive"];
        using var ff = Process.Start(psi)!;
        for(int n=0;n<Rate*Seconds;n++)
        {
            double t=n/(double)Rate;
            draw.Clear(SKColor.Parse("#0F1119"));
            Text("MioStudio    /    0.6",62,54,22,"#A2B7F6");
            Text("光标运动预设",60,117,41,"#F4F6FF",true);
            string chapter = t is >=2.47 and <=3.53 or >=4.92 and <=5.98 ? "跨剪辑点" : "移动与点击";
            Text(chapter,1170,107,24,"#C9D5FF",true);
            Text($"{t:0.00} s",1370,107,24,"#FFFFFF");
            for(int i=0;i<3;i++)
            {
                int y=154+197*i;
                brush.Color=SKColor.Parse("#181D2C");
                draw.DrawRoundRect(60,y,1416,Tall,22,22,brush);
                Text(labels[i],113,y+81,32,"#FFFFFF",true);
                Text(names[i],114,y+116,21,"#9AAADE");
                render.Draw(output,plate,pixels,styles[i],t);
                using var box = new SKRoundRect(SKRect.Create(320,y,Strip,Tall),16);
                draw.Save();
                draw.ClipRoundRect(box,SKClipOperation.Intersect,true);
                draw.DrawBitmap(pixels,320,y);
                draw.Restore();
            }
            float At(double time)=>(float)(62+1400*time/Seconds);
            brush.Color=SKColor.Parse("#343C54");
            draw.DrawRoundRect(62,786,1400,5,2,2,brush);
            brush.Color=SKColor.Parse("#98AEFF");
            draw.DrawRoundRect(62,786,At(t)-62,5,2,2,brush);
            foreach(double cut in new[]{3,5.45})
            {
                brush.Color=SKColor.Parse("#CAD6FF");
                draw.DrawRect(At(cut)-1,777,2,24,brush);
                Text($"CUT    {cut:0.00}",At(cut)-46,828,17,"#AABBF1");
            }
            brush.Color=SKColors.White;
            draw.DrawCircle(At(t),788,7,brush);
            if(n==166)
            {
                using var poster=frame.Encode(SKEncodedImageFormat.Png,100);
                using var stream=File.Create(Path.ChangeExtension(file,".png"));
                poster.SaveTo(stream);
            }
            ff.StandardInput.BaseStream.Write(frame.GetPixelSpan());
        }
        ff.StandardInput.Close();
        ff.WaitForExit();
        if(ff.ExitCode!=0) throw new IOException("Motion comparison failed");
        Console.WriteLine(file);
    }
}
