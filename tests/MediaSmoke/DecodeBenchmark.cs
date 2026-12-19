using System.Diagnostics;
using System.Security.Cryptography;
using MioStudio.Core;
using MioStudio.Media;

// Use exactly this driver with each decoder revision. Only the Frame call is
// measured. Replay the whole sequence independently for the content hash.
internal static class DecodeBenchmark
{
    internal static void Run(Project project)
    {
        const int count = 90;
        using var process = Process.GetCurrentProcess();
        using var decoder = new VideoDecoder(project, project.Width);
        var samples = new double[count];
        var cpu = process.TotalProcessorTime;
        for (int i = 0; i < count; i++)
        {
            long start = Stopwatch.GetTimestamp();
            using var frame = decoder.Frame(i / project.Fps, default);
            samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (frame.Width != project.Width || frame.Height != project.Height)
                throw new InvalidDataException("Unexpected decoded dimensions");
        }
        double first = samples[0];
        var times = samples[1..];
        Array.Sort(times);
        process.Refresh();
        Console.WriteLine($"UHD60 decode first {first:F2} ms, next {times.Length} mean {times.Average():F2} " +
            $"p50 {times[44]:F2} p95 {times[84]:F2} ms, CPU {(process.TotalProcessorTime - cpu).TotalSeconds:F3} s, " +
            $"peak {process.PeakWorkingSet64 / 1048576d:F1} MiB");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int i = 0; i < count; i++)
        {
            using var frame = decoder.Frame(i / project.Fps, default);
            hash.AppendData(frame.GetPixelSpan());
        }
        Console.WriteLine($"UHD60 {count} BGRA frames {Convert.ToHexString(hash.GetHashAndReset())}");
    }
}
