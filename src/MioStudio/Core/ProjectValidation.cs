using System.Buffers.Binary;
using static MioStudio.Core.ProjectStore;

namespace MioStudio.Core;

// Validate untrusted structure before resolving file references or decoding images.
internal static class ProjectValidation
{
    internal static void Validate(Project p)
    {
        if (p.Version != 1 || string.IsNullOrWhiteSpace(p.Source) ||
            p.PendingWebcamStyle is { Valid: false } || p.Ducking?.Valid(p.SourceDuration) == false ||
            p.Clips is not { Length: > 0 } || p.Webcam?.Valid() == false || p.Scene is null || p.Cursor is null || p.Camera is null ||
            p.Audio is null || p.Zooms is null || p.Annotations is null || p.Captions is null || p.CaptionStyle?.Card is null ||
            p.Width is < 1 or > 16384 || p.Height is < 1 or > 16384 || (long)p.Width * p.Height > 67_108_864 ||
            p.SourceDuration <= 0 || !double.IsFinite(p.SourceDuration) || p.Fps <= 0 || !double.IsFinite(p.Fps) ||
            p.Aspect is < .05 or > 20 || !double.IsFinite(p.Aspect) ||
            p.Clips.Any(c => c is null || c.In < 0 || c.Out > p.SourceDuration + .001 || c.Out <= c.In ||
                c.Speed is < VideoClip.MinSpeed or > VideoClip.MaxSpeed) ||
            !p.Scene.ValidCrop ||
            (p.SystemAudio && !p.HasAudio) ||
            (p.Microphone is { } mic && (string.IsNullOrWhiteSpace(mic.Path) || mic.Volume is not (>= 0 and <= MicrophoneTrack.MaxVolume) ||
                mic.Voice is not { Valid: true })) ||
            p.Audio.Any(a => a is null || string.IsNullOrWhiteSpace(a.Path) || a.Start < 0 || a.In < 0 ||
                a.Out <= a.In || !double.IsFinite(a.SourceDuration) || a.Speed is < .25 or > 4 || !double.IsFinite(a.Volume)) ||
            p.Captions.Any(c => c?.Text is null) || p.Annotations.Any(m => m?.Kind is null || m.Text is null ||
                m.Width is <= 0 or > 1 || m.Height is <= 0 or > 20 || m.X is < 0 or > 1 || m.Y is < 0 or > 1 ||
                m.OriginalFrame is { } f && (f.Aspect is < .05 or > 20 || f.Padding is < 0 or > .48f || f.Width is <= 0 or > 1 ||
                    f.Height is <= 0 or > 20 || f.X is < 0 or > 1 || f.Y is < 0 or > 1) ||
                m.Glow is < 0 or > 1 || m.Shadow is < 0 or > 1 ||
                m.Loupe is { Valid: false } || m.Spot is { Shape: not ("circle" or "ellipse" or "rect") }) ||
            p.Zooms.Any(z => z is null || z.Scale <= 0 || !float.IsFinite(z.Scale) ||
                !float.IsFinite(z.Transition) || z.ExitTransition is <= 0) ||
            p.Shortcuts is not { Valid: true } || p.Sounds is not { Valid: true } ||
            p.Spans().Any(s => !double.IsFinite(s.Start) || !double.IsFinite(s.End) || s.Start < 0 || s.End <= s.Start) ||
            !double.IsFinite(p.Volume) || p.Duration > 86400 * 7)
            throw new InvalidDataException("Invalid MioStudio project.");
        if (p.Cursor.Library is not { Length: <= MaxLibraryItems } ||
            p.Cursor.Library.Any(entry => entry?.Fingerprint is not { Length: 64 } || !entry.Fingerprint.All(char.IsAsciiHexDigit)) ||
            p.Cursor.Library.DistinctBy(entry => entry.Fingerprint, StringComparer.OrdinalIgnoreCase).Count() != p.Cursor.Library.Length ||
            !ValidAssets(p.Cursor.Library.Select(entry => entry.Image), MaxLibraryBytes))
            throw new InvalidDataException("Invalid cursor library.");
    }

    internal static void Validate(PointerTrack track)
    {
        // Motion and click evaluation use binary search, so ordering is required.
        if (track.Samples is null || track.Keys is null || track.Clicks is null || track.Taps is null || !Ordered(track.Taps, t => t) ||
            track.Assets is not { Length: <= MaxTrackAssets } || !ValidAssets(track.Assets, MaxTrackBytes) ||
            track.Samples.Any(s => s.Shape is null || s.Asset < -1 || s.Asset >= track.Assets.Length ||
                s.X is < 0 or > 1 || s.Y is < 0 or > 1) ||
            track.Clicks.Any(c => c.X is < 0 or > 1 || c.Y is < 0 or > 1) ||
            track.Keys.Any(k => k?.Text is null) ||
            track.DisplayKeys is { } labels && (labels.Any(k => k?.Text is not { Length: > 0 and <= 256 }) ||
                !Ordered(labels, k => k.Time)) ||
            !Ordered(track.Samples, s => s.Time) || !Ordered(track.Clicks, c => c.Time) || !Ordered(track.Keys, k => k.Time))
            throw new InvalidDataException("Invalid pointer track.");
    }

    static bool ValidAssets(IEnumerable<CursorAsset> assets, int maxBytes)
    {
        int decoded = 0, encoded = 0;
        foreach (var asset in assets)
        {
            if (asset == null || asset.Width is <= 0 or > MaxCursorEdge || asset.Height is <= 0 or > MaxCursorEdge ||
                (uint)asset.HotX >= asset.Width || (uint)asset.HotY >= asset.Height ||
                asset.Png is not { Length: >= 57 and <= 2 * 1024 * 1024 }) return false;
            encoded += asset.Png.Length;
            decoded += asset.Width * asset.Height * 4;
            if (encoded > maxBytes || decoded > MaxDecodedBytes || !MatchesPng(asset)) return false;
        }
        return true;
    }

    // Check the actual image dimensions and chunk framing before the renderer
    // allocates a pixel buffer. The image decoder still validates the payload.
    static bool MatchesPng(CursorAsset asset)
    {
        ReadOnlySpan<byte> data = asset.Png;
        if (BinaryPrimitives.ReadUInt64BigEndian(data) != 0x89504E470D0A1A0A ||
            BinaryPrimitives.ReadInt32BigEndian(data[8..]) != 13 || !data[12..16].SequenceEqual("IHDR"u8) ||
            BinaryPrimitives.ReadInt32BigEndian(data[16..]) != asset.Width ||
            BinaryPrimitives.ReadInt32BigEndian(data[20..]) != asset.Height) return false;
        data = data[33..];
        bool image = false;
        while (data.Length >= 12)
        {
            int size = BinaryPrimitives.ReadInt32BigEndian(data);
            if (size < 0 || size > data.Length - 12) return false;
            var kind = data[4..8];
            if (kind.SequenceEqual("IHDR"u8)) return false;
            if (kind.SequenceEqual("IDAT"u8) && size > 0) image = true;
            if (kind.SequenceEqual("IEND"u8)) return image && size == 0 && data.Length == 12;
            data = data[(size + 12)..];
        }
        return false;
    }

    static bool Ordered<T>(T[] values, Func<T, double> time)
    {
        double previous = 0;
        foreach (var item in values)
        {
            double current = time(item);
            if (!double.IsFinite(current) || current < previous) return false;
            previous = current;
        }
        return true;
    }
}
