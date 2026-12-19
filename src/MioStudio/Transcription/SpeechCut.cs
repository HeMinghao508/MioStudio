using System.Security.Cryptography;
using MioStudio.Core;
using MioStudio.Media;

namespace MioStudio.Transcription;

internal static class SpeechCut
{
    private sealed class Stage(IProgress<double> progress, double start, double length) : IProgress<double>
    {
        public void Report(double value) => progress.Report(start + value * length);
    }

    internal static Task<SpeechCutResult> AnalyzeAsync(Project project, double minimumPause, double keepGap,
        IProgress<double> progress, CancellationToken token) => Task.Run(async () =>
    {
        var pauses = new SpeechPauses(minimumPause, keepGap);
        await AnalyzeAsync(project, pauses.Add, progress, token).ConfigureAwait(false);
        return pauses.Finish();
    }, token);

    internal static Task<VoiceRegion[]> NarrationAsync(Project project, IProgress<double> progress,
        CancellationToken token) => Task.Run(async () =>
    {
        var regions = new List<VoiceRegion>();
        var activity = new SpeechActivity((first, last) =>
        {
            double start = (double)first / SileroVad.Rate, end = (double)last / SileroVad.Rate;
            if (regions.Count >= MusicDucking.MaxRegions)
                throw new InvalidDataException("Too many speech regions.");
            regions.Add(new(start, end));
        });
        // Use the source clock once, so undo, edits and reopening the project
        // never require another inference pass or a model on the playback PC.
        var source = project with { Clips = [new(0, project.SourceDuration)] };
        await AnalyzeAsync(source, activity.Add, progress, token).ConfigureAwait(false);
        return activity.Finish() ? regions.ToArray() : Array.Empty<VoiceRegion>();
    }, token);

    static async Task AnalyzeAsync(Project project, Action<float, int> consume,
        IProgress<double> progress, CancellationToken token)
    {
        if (!SpeechAudio.Available(project)) throw new InvalidOperationException("No narration source.");
        var model = SpeechModel.Silero;
        await model.DownloadAsync(new Stage(progress, 0, .1), token).ConfigureAwait(false);
        // Verify the exact bytes passed to the native runtime, even if the file
        // was replaced between checking the cache and loading the session.
        byte[] bytes = new byte[checked((int)model.Bytes)];
        using (var stream = File.OpenRead(model.FilePath))
        {
            if (stream.Length != model.Bytes) throw new InvalidDataException("Unexpected Silero VAD model size.");
            await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        }
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != model.Sha256)
            throw new InvalidDataException("Silero VAD model verification failed.");
        SileroVad.Analyze(bytes, project, consume, new Stage(progress, .1, .9), token);
        token.ThrowIfCancellationRequested();
    }
}
