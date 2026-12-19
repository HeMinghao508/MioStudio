namespace MioStudio.Transcription;

// One set of Silero thresholds for both pause trimming and music ducking.
// Emit sample-exact speech spans, including short words, but reject a track
// consisting entirely of isolated low-duration false positives.
internal sealed class SpeechActivity(Action<long, long> emit)
{
    long start, tentativeOnset, voicedRun;
    bool active, speech;
    internal long Offset { get; private set; }

    internal void Add(float probability, int count)
    {
        if (!float.IsFinite(probability) || probability is < 0 or > 1 || count is <= 0 or > SileroVad.Frame)
            throw new InvalidDataException("Invalid Silero VAD result.");
        bool voice = probability >= (active ? .35f : .50f);
        if (voice)
        {
            // Include up to two uncertain lead-in frames before a clear onset.
            if (!active) start = Math.Max(tentativeOnset, Offset - 2 * SileroVad.Frame);
            voicedRun += count;
            speech |= voicedRun >= 3 * SileroVad.Frame;
        }
        else
        {
            if (active) emit(start, Offset);
            voicedRun = 0;
            if (active || probability < .20f) tentativeOnset = Offset + count;
        }
        active = voice;
        Offset += count;
    }

    internal bool Finish()
    {
        if (active) emit(start, Offset);
        active = false;
        return speech;
    }
}
