using MioStudio.Core;

namespace MioStudio.Rendering;

// Filter resolved icons, never the recorded positions, button states or hotspots.
// A continuous clip is compiled once so a seek sees the same icon as playback.
internal sealed class CursorShapes
{
    readonly record struct Change(double Time, CursorIcon? Icon);
    readonly record struct Key(PointerTrack Track, VideoClip Clip, string Family,
        bool UseReal, bool OriginalPrimary, CursorReplacement[] Library);
    Key current;
    Change[] changes = [];

    static CursorIcon? Resolve(PointerTrack track, CursorStyle style, PointerSample sample) =>
        sample.Shape == "hidden" ? null : CursorCatalog.Resolve(style, track, sample);

    internal CursorIcon? At(PointerTrack track, CursorStyle style, VideoClip clip, double t)
    {
        if (track.Samples.Length == 0) return null;
        if (!style.FilterChanges) return Resolve(track, style, PointerMotion.SampleAt(track, t));

        var key = new Key(track, clip, style.Style, style.UseReal, style.OriginalPrimary, style.Library);
        if (current != key)
        {
            changes = Compile(track, style, clip);
            current = key;
        }
        int i = PointerMotion.LastAt(changes, t, static change => change.Time);
        return changes[Math.Max(i, 0)].Icon;
    }

    static Change[] Compile(PointerTrack track, CursorStyle style, VideoClip clip)
    {
        var samples = track.Samples;
        int first = Math.Max(0, PointerMotion.LastAt(samples, clip.In, static s => s.Time));
        int click = PointerMotion.ClickIndex(track, Math.BitDecrement(clip.In)) + 1;
        var candidate = Resolve(track, style, samples[first]);
        double start = clip.In;
        int origin = first;
        bool moving = false, pressed = false;
        List<Change> accepted = [];

        void Finish(double end)
        {
            while (click < track.Clicks.Length && track.Clicks[click].Time < start) click++;
            bool clicked = pressed || (click < track.Clicks.Length && track.Clicks[click].Time < end);
            if (accepted.Count > 0 && accepted[^1].Icon == candidate) return;
            // Keep the last accepted icon through any number of short intermediate
            // tools. Preserve visibility edges and the actual target of a press.
            double dwell = moving ? .16 : .08;
            if (accepted.Count == 0 || candidate == null || accepted[^1].Icon == null ||
                clicked || end - start >= dwell * clip.Speed)
                accepted.Add(new(start, candidate));
        }

        for (int i = first + 1; i < samples.Length && samples[i].Time < clip.Out; i++)
        {
            var s = samples[i];
            var previous = samples[i - 1];
            if (s.Shape != previous.Shape || s.Asset != previous.Asset)
            {
                var next = Resolve(track, style, s);
                if (next != candidate)
                {
                    Finish(s.Time);
                    start = s.Time;
                    candidate = next;
                    origin = i;
                    moving = pressed = false;
                }
            }
            // A drag only commits its initial press, not every tool under it.
            pressed |= s.Down && !previous.Down;
            float dx = (s.X - samples[origin].X) * 1920, dy = (s.Y - samples[origin].Y) * 1080;
            moving |= dx * dx + dy * dy > 36;
        }
        Finish(clip.Out);
        return [.. accepted];
    }
}
