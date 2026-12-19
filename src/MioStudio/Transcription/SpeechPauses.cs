using MioStudio.Core;

namespace MioStudio.Transcription;

internal sealed record SpeechCutResult(bool HasSpeech, (double Start, double End)[] Cuts);

// All decisions use sample indices on the edited timeline. Keep brief syllables
// as anchors, even when they would be too short to transcribe on their own.
internal sealed class SpeechPauses
{
    private readonly int minimum, keep;
    private readonly List<(double Start, double End)> cuts = [];
    readonly SpeechActivity activity;
    long lastVoice;

    internal SpeechPauses(double minimumPause, double keepGap)
    {
        if (minimumPause is not (>= Preferences.ShortestPause and <= Preferences.LongestPause))
            throw new ArgumentOutOfRangeException(nameof(minimumPause));
        if (keepGap is not (>= Preferences.ShortestGap and <= Preferences.LongestGap) ||
            keepGap > Preferences.GapLimit(minimumPause))
            throw new ArgumentOutOfRangeException(nameof(keepGap));
        minimum = (int)Math.Round(minimumPause * SileroVad.Rate);
        keep = (int)Math.Round(keepGap * SileroVad.Rate);
        activity = new((start, end) =>
        {
            if (start - lastVoice >= minimum)
            {
                int left = lastVoice == 0 ? 0 : keep / 2;
                Cut(lastVoice + left, start - (keep - left));
            }
            lastVoice = end;
        });
    }

    internal void Add(float probability, int count) => activity.Add(probability, count);

    private void Cut(long start, long end) =>
        cuts.Add(((double)start / SileroVad.Rate, (double)end / SileroVad.Rate));

    internal SpeechCutResult Finish()
    {
        if (!activity.Finish()) return new(false, []);
        // Leave a full breath at each outside edge, half on each internal side.
        if (activity.Offset - lastVoice >= minimum) Cut(lastVoice + keep, activity.Offset);
        return new(true, cuts.ToArray());
    }
}
