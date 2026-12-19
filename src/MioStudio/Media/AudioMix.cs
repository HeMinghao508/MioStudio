using System.Runtime.InteropServices;
using MioStudio.Core;
using NAudio.Wave;
using static MioStudio.Media.MediaProcess;

namespace MioStudio.Media;

// All edits are converted to absolute sample positions. Rounding successive
// clip lengths independently would accumulate timing errors on long timelines.
internal sealed class AudioMix : IWaveProvider, IDisposable
{
    internal const int Rate = 48_000;
    internal const int Channels = 2;
    // A raw PCM pipe carries no timestamps. Restore gaps before speed changes
    // and use the same zero point for waveforms, playback and rendered audio.
    internal const string AlignTimestamps = "aresample=async=1:first_pts=0";
    private readonly CancellationToken _token;
    private const int MaxInputs = 16;
    private readonly record struct Segment(AudioClip Clip, VoiceEnhancement? Voice = null, bool Music = false);
    private readonly Queue<Segment> _pending;
    private readonly bool _playback;
    private sealed record Input(AudioClip Clip, MediaProcess Decoder, VoiceProcessor? Voice, bool Music);
    private readonly MusicEnvelope? _ducking;
    private readonly List<Input> _active = [];
    private readonly long _end;
    private readonly ActionTrack? _actions;
    private long _position;
    private float[] _buffer = [];
    private volatile float _peak;
    public float Peak => _peak;
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Rate, Channels);
    public double Position => (double)_position / Rate;
    public bool HasAudio => _pending.Count != 0 || _active.Count != 0 || _actions?.HasAudio == true;

    internal static long Frame(double seconds) => (long)Math.Round(seconds * Rate);

    public AudioMix(Project project, double start, CancellationToken token, bool includeEffects = true, bool playback = false)
    {
        _token = token;
        _playback = playback;
        _ducking = MusicEnvelope.Create(project);
        _position = Frame(Math.Max(0, start));
        _end = Frame(project.Duration);
        if (includeEffects && ActionTrack.Enabled(project)) _actions = new(project, _position, _end);
        _pending = new(Schedule(project).Where(s => s.Clip.Volume > 0 && Frame(s.Clip.End) > _position &&
            Frame(s.Clip.Start) < _end).OrderBy(s => s.Clip.Start));
    }

    internal static IEnumerable<(double Start, double End, VideoClip Clip)> SourceSegments(Project project)
    {
        // All recorded audio follows the screen's edit list. Avoid resetting
        // the decoder and tempo filter at an untouched split.
        for (int i = 0; i < project.Clips.Length; i++)
        {
            var first = project.Clips[i];
            double start = project.StartOf(i);
            while (i + 1 < project.Clips.Length && project.Clips[i].Out == project.Clips[i + 1].In &&
                first.Speed == project.Clips[i + 1].Speed)
                i++;
            var last = project.Clips[i];
            yield return (start, project.StartOf(i + 1), first == last ? first : first with { Out = last.Out });
        }
    }

    private static IEnumerable<Segment> Schedule(Project project)
    {
        foreach (var (start, _, clip) in SourceSegments(project))
        {
            if (project.SourceGain > 0)
                yield return new(new(project.Source, start, clip.In, clip.Out, project.SourceGain, clip.Speed));
            if (project.Microphone is { Gain: > 0 } mic)
                yield return new(new(mic.Path, start, clip.In, clip.Out, mic.Gain, clip.Speed), mic.Voice);
        }
        // Imported music lives on the output clock and never inherits mic DSP.
        foreach (var clip in project.Audio) yield return new(clip, Music: true);
    }

    internal static List<string> TimingFilters(double speed)
    {
        if (speed is < .0625 or > VideoClip.MaxSpeed || !double.IsFinite(speed))
            throw new InvalidDataException("Unsupported audio speed");
        var filters = new List<string> { AlignTimestamps };
        // Chain atempo to keep each pitch-preserving stretch within its quality range.
        while (speed > 2) { filters.Add("atempo=2"); speed /= 2; }
        while (speed < .5) { filters.Add("atempo=0.5"); speed *= 2; }
        if (speed != 1) filters.Add("atempo=" + Number(speed));
        return filters;
    }

    private Input Start(Segment segment)
    {
        var (clip, settings, music) = segment;
        var filters = TimingFilters(clip.Speed);
        VoiceProcessor? voice = settings is { Active: true } ? new(settings.Strength) : null;
        // Seek with a little history to settle dynamics. Do not shift the
        // starting point of atempo, which has its own analysis window.
        long elapsed = Math.Max(0, _position - Frame(clip.Start));
        int warm = voice != null && clip.Speed == 1 ? (int)Math.Min(elapsed, Rate / 3) : 0;
        double source = clip.In + (double)(elapsed - warm) / Rate * clip.Speed;
        if (voice == null) filters.Add("volume=" + Number(clip.Volume));
        var decoder = new MediaProcess([
            "-ss", Number(source), "-t", Number(Math.Max(.0001, clip.Out - source)),
            "-threads", "1", "-protocol_whitelist", "file", "-i", Path.GetFullPath(clip.Path),
            "-vn", "-map", "0:a:0", "-filter_threads", "1", "-af", string.Join(',', filters),
            "-ac", "2", "-ar", "48000", "-f", "f32le", "pipe:1"
        ], _token);
        try
        {
            while (warm > 0)
            {
                var samples = _buffer.AsSpan(0, Math.Min(_buffer.Length, warm * Channels));
                var bytes = MemoryMarshal.AsBytes(samples);
                if (decoder.Output.ReadAtLeast(bytes, bytes.Length, false) < bytes.Length) break;
                voice!.Process(samples);
                warm -= samples.Length / Channels;
            }
            return new(clip, decoder, voice, music);
        }
        catch
        {
            decoder.Dispose();
            _token.ThrowIfCancellationRequested();
            throw;
        }
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        _token.ThrowIfCancellationRequested();
        int frames = (int)Math.Min(_end - _position, count / (Channels * sizeof(float)));
        if (frames <= 0) return 0;
        var output = MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, frames * Channels * sizeof(float)));
        output.Clear();
        if (_buffer.Length < output.Length) _buffer = new float[output.Length];
        var origin = _position;
        var until = origin + frames;
        while (_position < until)
        {
            // Count concurrent inputs, not all clips crossing a large export
            // buffer. A dense run of cuts can otherwise exhaust the decoder cap.
            while (_pending.TryPeek(out var due) && Frame(due.Clip.Start) <= _position)
            {
                if (_active.Count >= MaxInputs) throw new InvalidDataException("More than 16 simultaneous audio sources");
                _active.Add(Start(_pending.Dequeue()));
            }
            long stop = _pending.TryPeek(out var next) ? Math.Min(until, Frame(next.Clip.Start)) : until;
            MixBlock(output[((int)(_position - origin) * Channels)..], stop);
            _position = stop;
        }
        // Prime both sides of the next screen/mic edit in parallel. Their pipes
        // remain bounded and are not read until the corresponding sample.
        if (_playback && (_active.Count == 0 || Frame(_active[^1].Clip.Start) < until) &&
            _pending.TryPeek(out var first) && Frame(first.Clip.Start) - until <= Rate / 4)
        {
            for (int i = 0; i < 2 && _active.Count < MaxInputs &&
                _pending.TryPeek(out var next) && next.Clip.Start == first.Clip.Start; i++)
                _active.Add(Start(_pending.Dequeue()));
        }
        _actions?.Mix(output, origin);
        float peak = 0;
        foreach (ref var value in output)
        {
            value = Math.Clamp(value, -1, 1);
            peak = Math.Max(peak, Math.Abs(value));
        }
        _peak = peak;
        return output.Length * sizeof(float);
    }

    private void MixBlock(Span<float> output, long until)
    {
        for (int index = _active.Count - 1; index >= 0; index--)
        {
            var (item, decoder, voice, music) = _active[index];
            long start = Math.Max(_position, Frame(item.Start));
            if (start >= until) continue;
            long end = Math.Min(until, Frame(item.End));
            int length = (int)(end - start) * Channels;
            var data = MemoryMarshal.AsBytes(_buffer.AsSpan(0, length));
            int n = decoder.Output.ReadAtLeast(data, data.Length, false);
            _token.ThrowIfCancellationRequested();
            if (n % (Channels * sizeof(float)) != 0) throw new InvalidDataException("Incomplete audio frame");
            int begin = (int)(start - _position) * Channels;
            var samples = _buffer.AsSpan(0, n / sizeof(float));
            if (music) _ducking?.Apply(samples, start);
            if (voice != null)
            {
                // Set the track fader after dynamics, before summing other tracks and UI sounds.
                voice.Process(samples);
                for (int i = 0; i < samples.Length; i++) output[begin + i] += samples[i] * (float)item.Volume;
            }
            else
                for (int i = 0; i < samples.Length; i++) output[begin + i] += samples[i];
            if (n < data.Length) decoder.Finish(_token);
            if (end >= Frame(item.End) || n < data.Length)
            {
                decoder.Dispose();
                _active.RemoveAt(index);
            }
        }
    }

    public void Dispose()
    {
        foreach (var input in _active) input.Decoder.Dispose();
        _active.Clear();
    }
}
