using System.Diagnostics;
using MioStudio.Core;

// Copy this file and the --pointer-benchmark entry point to compare older Core versions.
static class PointerBenchmark
{
    const int Rate = 125, Seconds = 3600, Count = Seconds * Rate;
    static readonly string[] Shapes = ["arrow", "hand", "text", "arrow", "custom", "hidden"];

    static PointerSample Sample(int i) => new(i / (double)Rate, (i % 1920) / 1920f,
        (i % 1080) / 1080f, Shapes[i / 125 % Shapes.Length], i % Rate < 3);

    static void WriteTrack(string path, int count) =>
        ProjectStore.SavePointer(path, new(Enumerable.Range(0, count).Select(Sample).ToArray(), [], []));

    public static int Run()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, $"pointer-{Guid.NewGuid():N}");
        AppContext.SetData("MioStudio.Profile", folder);
        Directory.CreateDirectory(folder);
        var media = Path.Combine(folder, "synthetic.mp4");
        var pointer = Path.Combine(folder, "track.miopointer");
        var project = Path.Combine(folder, "test.miostudio");
        try
        {
            File.WriteAllText(media, "placeholder");
            ProjectStore.Save(project, new Project
            {
                Source = media, SourceDuration = Seconds, Width = 1920, Height = 1080, Fps = 60,
                PointerPath = pointer, Clips = [new(0, Seconds)]
            });
            WriteTrack(pointer, Rate * 60);
            _ = ProjectStore.Load(project);
            WriteTrack(pointer, Count);
            var watch = new Stopwatch();
            long heap = GC.GetTotalMemory(true);
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            watch.Start();
            var loaded = ProjectStore.Load(project);
            watch.Stop();
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            long retained = GC.GetTotalMemory(true) - heap;
            var samples = loaded.Pointer.Samples;
            if (samples.Length != Count) throw new InvalidDataException("Wrong sample count.");
            for (int i = 0; i < Count; i++)
                if (samples[i] != Sample(i)) throw new InvalidDataException($"Mismatch at {i}.");
            using var process = Process.GetCurrentProcess();
            Console.WriteLine(FormattableString.Invariant(
                $"Samples={Count} load_ms={watch.Elapsed.TotalMilliseconds:F2} allocated_B={allocated} retained_B={retained} process_peak_B={process.PeakWorkingSet64}"));
            GC.KeepAlive(loaded);
            return 0;
        }
        finally
        {
            File.Delete(media);
            File.Delete(pointer);
            File.Delete(project);
            Directory.Delete(folder);
        }
    }
}
