using System.Runtime.InteropServices;
using MioStudio.Core;

namespace MioStudio.Media;

// Short one-shots are embedded 48 kHz mono PCM. The callback only sums
// samples. It never opens files, spawns decoders or depends on the UI clock.
internal sealed class ActionTrack
{
    private readonly record struct Voice(long Start, short[] Pcm, float Gain);
    private readonly List<Voice> _voices = [];
    private int _first;
    internal bool HasAudio => _first < _voices.Count;

    private static short[] Load(string name)
    {
        using var stream = typeof(ActionTrack).Assembly.GetManifestResourceStream($"MioStudio.Sounds.{name}.pcm")
            ?? throw new InvalidDataException($"Missing sound {name}");
        var pcm = new short[stream.Length / 2];
        stream.ReadExactly(MemoryMarshal.AsBytes(pcm.AsSpan()));
        return pcm;
    }

    private static short[] ClassicClick(string name)
    {
        // Both classic samples contain a long, nearly silent lead-in. Keep
        // three milliseconds before the transient without moving event times.
        var samples = Load(name);
        int onset = Array.FindIndex(samples, s => Math.Abs((int)s) >= 256);
        const int lead = 3 * 48;
        return onset > lead ? samples[(onset - lead)..] : samples;
    }

    private static readonly Lazy<short[][]> Classic = new(() => [ClassicClick("classic-down"), ClassicClick("classic-up")]);
    private static readonly Lazy<short[][]> Mechanical = new(() => [Load("mechanical-down"), Load("mechanical-up")]);
    private static readonly Lazy<short[][]> Keys = new(() => Enumerable.Range(1, 4).Select(n => Load($"keyboard-{n}")).ToArray());

    internal static bool Enabled(Project p) =>
        p.Sounds.Mouse && p.Sounds.MouseVolume > 0 && p.Pointer.Clicks.Length > 0 ||
        p.Sounds.Keyboard && p.Sounds.KeyboardVolume > 0 && (p.Pointer.Taps.Length > 0 || p.Pointer.Keys.Length > 0);

    internal ActionTrack(Project project, long first, long end)
    {
        var track = project.Pointer;
        var sounds = project.Sounds;
        void Add(double at, short[] pcm, float gain)
        {
            long start = AudioMix.Frame(at);
            if (start < end && start + pcm.Length > first) _voices.Add(new(start, pcm, gain / 32768));
        }
        if (sounds.Mouse && sounds.MouseVolume > 0 && track.Clicks.Length > 0)
        {
            var pair = (sounds.Preset == "mechanical" ? Mechanical : Classic).Value;
            foreach (var (time, _, _) in project.Events(track.Clicks, static e => e.Time))
                Add(time, pair[0], sounds.MouseVolume);
            // A held button has one release even during a long drag. Map the
            // up edge separately so edits never pull it across a removed range.
            var releases = new List<double>();
            var samples = track.Samples;
            int j = 0;
            foreach (var click in track.Clicks)
            {
                while (j < samples.Length && samples[j].Time < click.Time) j++;
                if (j < samples.Length && samples[j].Down && samples[j].Time - click.Time < .04)
                {
                    while (j < samples.Length && samples[j].Down) j++;
                    if (j < samples.Length) releases.Add(samples[j].Time);
                }
                else releases.Add(click.Time + .09); // Older tracks without button states
            }
            foreach (var (time, _, _) in project.Events(releases.Order().ToArray(), static t => t))
                Add(time, pair[1], sounds.MouseVolume);
        }
        if (sounds.Keyboard && sounds.KeyboardVolume > 0)
        {
            // Older projects have shortcut events only. Never infer typed text.
            var taps = track.Taps.Length > 0 ? track.Taps : track.Keys.Select(k => k.Time).ToArray();
            foreach (var (time, i, _) in project.Events(taps, static t => t))
            {
                var variants = Keys.Value;
                int sample = (int)(((long)Math.Round(taps[i] * 1000) + i * 7L) % variants.Length);
                Add(time, variants[sample], sounds.KeyboardVolume);
            }
        }
        _voices.Sort(static (a, b) => a.Start.CompareTo(b.Start));
    }

    internal void Mix(Span<float> stereo, long position)
    {
        long end = position + stereo.Length / 2;
        for (int i = _first; i < _voices.Count; i++)
        {
            var voice = _voices[i];
            if (voice.Start >= end) break;
            int src = (int)Math.Max(0, position - voice.Start);
            int dst = (int)Math.Max(0, voice.Start - position) * 2;
            while (src < voice.Pcm.Length && dst < stereo.Length)
            {
                float value = voice.Pcm[src++] * voice.Gain;
                stereo[dst++] += value;
                stereo[dst++] += value;
            }
            if (src >= voice.Pcm.Length && i == _first) _first++;
        }
    }
}
