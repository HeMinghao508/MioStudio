using System.Diagnostics;
using MioStudio.Core;
using SkiaSharp;

// Animated stand-in for the camera. No devices or personal footage are used.
static class WebcamDemo
{
    public static WebcamTrack Create(string path)
    {
        var info = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"ffmpeg","ffmpeg.exe"))
            { UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true };
        const int fps=WebcamTrack.Fps, edge=WebcamTrack.Edge;
        foreach(var arg in new[]{"-loglevel","error","-f","rawvideo","-pix_fmt","bgra","-s",$"{edge}x{edge}",
            "-r",fps.ToString(),"-i","pipe:0","-an","-vcodec","libx264","-preset","veryfast","-pix_fmt","yuv420p",path})
            info.ArgumentList.Add(arg);
        using var encoder = Process.Start(info)!;
        using var bitmap = new SKBitmap(edge,edge,SKColorType.Bgra8888,SKAlphaType.Opaque);
        using var c = new SKCanvas(bitmap);
        using var gradient=SKShader.CreateLinearGradient(new(100,10),new(660,740),
            [new(125,244,248),new(103,145,252),new(154,96,235)],null,SKShaderTileMode.Clamp);
        using var background=new SKPaint { Shader=gradient };
        using var ink = new SKPaint { IsAntialias=true };
        using var arc = new SKPath();
        arc.MoveTo(318,402); arc.QuadTo(360,444,402,402);
        for(int i=0;i<6*fps;i++)
        {
            float a=i*2*MathF.PI/(3*fps);
            c.DrawPaint(background);
            ink.Color = new(255,255,255,38);
            c.DrawCircle(75+65*MathF.Cos(a),50,230,ink);
            c.DrawCircle(595,735+72*MathF.Sin(a),270,ink);
            c.Save();
            c.Translate(0,24*MathF.Cos(a));
            c.RotateDegrees(5*MathF.Sin(a),360,360);
            ink.Color=new(24,42,110,58);
            c.DrawOval(360,391,252,202,ink);
            ink.Color=SKColors.White;
            c.DrawOval(360,365,252,202,ink);
            ink.Color=new(17,29,66);
            c.DrawRoundRect(SKRect.Create(150,232,420,268),134,134,ink);
            c.Translate(MathF.Sin(a)*31,6*MathF.Cos(2*a));
            ink.Color=new(129,249,250);
            float h=44-39*MathF.Pow(Math.Max(0,-MathF.Cos(a)),70);
            foreach(int x in new[]{272,448}) c.DrawRoundRect(SKRect.Create(x-23,343-h,46,2*h),23,23,ink);
            ink.Style=SKPaintStyle.Stroke;
            ink.StrokeCap=SKStrokeCap.Round;
            ink.StrokeWidth=14;
            c.DrawPath(arc,ink);
            ink.Style=SKPaintStyle.Fill;
            c.Restore();
            encoder.StandardInput.BaseStream.Write(bitmap.GetPixelSpan());
        }
        encoder.StandardInput.Close();
        encoder.WaitForExit();
        if(encoder.ExitCode!=0) throw new Exception("Test camera encoding failed");
        var keys = new List<WebcamKey>{new(0,new(0,1,.4f))};
        for (int i=0;i<=48;i++)
        {
            float t=i/48f;
            float u=t*t*(3-2*t);
            keys.Add(new(2+i/(double)fps,new(u,1-u,.4f)));
        }
        return new(path,6,[..keys]);
    }
}
