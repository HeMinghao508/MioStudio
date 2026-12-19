namespace MioStudio.Core;

// The analysis follows the original narration, even after a split, duplicate,
// reorder or speed edit. No model or decoded audio is stored in the project.
public readonly record struct VoiceRegion(double Start, double End);

public sealed record MusicDucking(bool Enabled, bool Microphone, VoiceRegion[] Regions,
    int ReductionDb = MusicDucking.DefaultReduction)
{
    public const int DefaultReduction = 12, MinReduction = 1, MaxReduction = 30;
    internal const int MaxRegions = 200_000;

    internal bool Valid(double sourceDuration)
    {
        if (ReductionDb is < MinReduction or > MaxReduction || Regions is not { Length: > 0 and <= MaxRegions })
            return false;
        double previous = 0;
        foreach (var (start, end) in Regions)
        {
            if (!(start >= previous && end > start && end <= sourceDuration + .001)) return false;
            previous = end;
        }
        return true;
    }

    internal bool Audible(Project p) => Enabled && (Microphone
        ? p.Microphone is { Gain: > 0 }
        : p.Microphone == null && p.SourceGain > 0);
}
