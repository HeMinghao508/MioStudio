using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using MioStudio.Core;
using MioStudio.Media;
using SkiaSharp;

internal static class VideoPipeTests
{
    internal static async Task Run(Project source, string folder)
    {
        await Task.Run(() => RoundTrip(source, folder)).WaitAsync(TimeSpan.FromSeconds(15));
        await Task.Run(() => Interrupt(source)).WaitAsync(TimeSpan.FromSeconds(10));
        CheckPool();
        CheckViews(source);
        CheckCamera(source);
    }

    private static void RoundTrip(Project source, string folder)
    {
        using var image = new SKBitmap(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var previous = new SKBitmap(image.Info);
        string[] read = ["-y", "-threads", "4", "-i", source.Source, "-map", "0:V:0", "-an",
            "-filter_threads", "2", "-vf", "fps=30:start_time=0:round=near,scale=640:360:flags=bilinear",
            "-frames:v", "16", "-fps_mode", "passthrough", "-pix_fmt", "bgra"];
        string[] output = ["-f", "rawvideo", "pipe:1"];
        using var reference = new MediaProcess([.. read, .. output], default);
        using var decode = MediaProcess.OpenVideo([.. read, "-threads:v", "1", .. output], image.ByteCount, default);
        string checksum = Path.Combine(folder, "roundtrip.txt");
        using var encode = MediaProcess.OpenVideo(["-f", "rawvideo", "-pix_fmt", "bgra", "-video_size", "640x360",
            "-framerate", "30", "-i", "pipe:0", "-c:v", "copy", "-f", "hash", "-hash", "sha256", checksum],
            image.ByteCount, default, write: true);
        bool bufferedRead = decode.Output is NamedPipeServerStream;
        bool bufferedWrite = encode.Input is NamedPipeServerStream;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int i = 0; i < 16; i++)
        {
            reference.Output.ReadExactly(previous.GetPixelSpan());
            if (decode.ReadVideoFrame(image) != image.ByteCount ||
                !image.GetPixelSpan().SequenceEqual(previous.GetPixelSpan()))
                throw new InvalidDataException($"Decoded pixels differ at frame {i}");
            hash.AppendData(previous.GetPixelSpan());
            encode.WriteVideoFrame(image);
        }
        if (decode.ReadVideoFrame(image) != 0) throw new InvalidDataException("Unexpected frame after EOF");
        reference.Finish(default);
        decode.Finish(default);
        encode.Finish(default);
        var expected = "SHA256=" + Convert.ToHexString(hash.GetHashAndReset());
        if (!expected.Equals(File.ReadAllText(checksum).Trim(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unexpected rawvideo encoder input");
        Console.WriteLine($"PASS 16 BGRA frames identical end-to-end, buffered read={bufferedRead}, write={bufferedWrite}");
    }

    private static void Interrupt(Project source)
    {
        using var frame = new SKBitmap(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var pipe = VideoPipe.TryCreate(frame.ByteCount, false))
        using (var pending = new CancellationTokenSource(50))
        using (var process = Process.GetCurrentProcess())
        {
            if (pipe != null)
            {
                try
                {
                    pipe.Connect(process, pending.Token);
                    throw new Exception("Cancelled connection unexpectedly returned");
                }
                catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
            }
        }
        using (var broken = MediaProcess.OpenVideo(["-i", source.Source + ".missing", "-f", "rawvideo", "pipe:1"],
            frame.ByteCount, default))
        {
            try
            {
                broken.Finish(default);
                throw new Exception("Missing input unexpectedly decoded");
            }
            catch (InvalidDataException) { }
        }
        using var stop = new CancellationTokenSource();
        using var stalled = MediaProcess.OpenVideo(["-y", "-re", "-f", "lavfi", "-i", "color=s=640x360:r=1/10",
            "-pix_fmt", "bgra", "-threads:v", "1", "-f", "rawvideo", "pipe:1"], frame.ByteCount, stop.Token);
        using var cancel = stop.Token.Register(stalled.Abort);
        stop.CancelAfter(100);
        try
        {
            while (stalled.ReadVideoFrame(frame) == frame.ByteCount) { }
            stalled.Finish(stop.Token);
            throw new Exception("Cancellation ignored");
        }
        catch (Exception e) when (stop.IsCancellationRequested && e is OperationCanceledException or IOException) { }
        Console.WriteLine("PASS invalid input before connection and cancellation during pipe read");
    }

    private static void CheckPool()
    {
        var info = new SKImageInfo(1024, 1024, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var pool = new VideoFramePool(info);
        using var first = pool.Rent();
        first.Erase(SKColors.Gold);
        first.SetImmutable();
        var address = first.GetPixels();
        using var view = new SKBitmap();
        if (!first.ExtractSubset(view, SKRectI.Create(info.Width, info.Height))) throw new Exception("No view");
        first.Dispose();
        using var next = pool.Rent();
        if (next.GetPixels() == address || view.GetPixel(0, 0) != SKColors.Gold)
            throw new Exception("Buffer returned while still visible");
        view.Dispose();
        using var recycled = pool.Rent();
        if (recycled.GetPixels() != address || recycled.IsImmutable)
            throw new Exception("Released buffer not recycled into a fresh bitmap");
        pool.Dispose();
        recycled.Erase(SKColors.Blue);
        if (recycled.GetPixel(0, 0) != SKColors.Blue) throw new Exception("Rented frame destroyed by pool");
        Console.WriteLine("PASS backing store only recycled after final Skia release");
    }

    private static void CheckViews(Project source)
    {
        using var decoder = new VideoDecoder(source, source.Width);
        using var held = decoder.Frame(0, default);
        using var second = decoder.Frame(0, default);
        byte[] hash = SHA256.HashData(held.GetPixelSpan());
        for (int i = 1; i <= 24; i++)
        {
            using var next = decoder.Frame(i / source.Fps, default);
            if (next.GetPixels() == held.GetPixels()) throw new Exception("Live decoder storage reused");
        }
        decoder.Dispose();
        held.Dispose();
        if (!SHA256.HashData(second.GetPixelSpan()).AsSpan().SequenceEqual(hash))
            throw new Exception("Retained decoder view changed after teardown");
        Console.WriteLine("PASS shared frame views survive decoder teardown");
    }

    private static void CheckCamera(Project source)
    {
        var take = new WebcamTrack(source.Source, source.SourceDuration, [new(0, WebcamPlacement.Default)]);
        var longTake = source with { Webcam = take };
        var shortTake = source with { Webcam = take with { Duration = 1 } };
        using var shared = new WebcamSource(240);
        foreach (var project in new[] { longTake, shortTake, longTake })
        {
            using var fresh = new WebcamSource(240);
            var old = shared.Frame(project, 2, default)!;
            var expected = fresh.Frame(project, 2, default)!;
            if (!old.GetPixelSpan().SequenceEqual(expected.GetPixelSpan()))
                throw new Exception("Changed camera duration reused a stale frame");
        }
        Console.WriteLine("PASS trimmed camera duration and undo invalidate the frame cache");
    }
}
