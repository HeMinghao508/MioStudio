using MioStudio.Core;
using SkiaSharp;
using static MioStudio.Media.MediaProcess;

namespace MioStudio.Media;

// FFmpeg maps PTS onto a constant grid, so variable-rate sources do not drift.
// Playback can prepare one discontinuous edit ahead without disturbing the live pipe.
internal sealed class VideoDecoder : IDisposable
{
    private readonly Project _project;
    private readonly double _rate;
    private readonly SKImageInfo _format;
    private readonly VideoFramePool _pool;
    private Reader _current;
    private Upcoming? _next;
    private Task _retiring = Task.CompletedTask;
    private readonly long _total;
    private readonly bool _replacement;
    private const double LookAhead = .55;
    private readonly int _outputFps;
    private const int LiveFps = 60;

    public VideoDecoder(Project project, int maxWidth, int outputFps = 0)
        : this(project, maxWidth, outputFps, false) { }

    private VideoDecoder(Project project, int maxWidth, int outputFps, bool replacement)
    {
        _project = project;
        _replacement = replacement;
        _outputFps = outputFps;
        _rate = project.Fps is >= 1 and <= 240 ? project.Fps : 30;
        // A mostly static recording can have a very low average frame rate.
        // Keep enough time resolution to place an update near the click.
        if (project.PointerPath != null) _rate = Math.Max(30, _rate);
        int width = Math.Min(project.Width, maxWidth);
        int height = Math.Max(1, (int)Math.Round(project.Height * (double)width / project.Width));
        if (width <= 0 || (long)width * height > 67_108_864)
            throw new InvalidDataException("Unsupported media dimensions");
        _format = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        _pool = new VideoFramePool(_format);
        _total = Math.Max(1, (long)Math.Round(project.SourceDuration * _rate, MidpointRounding.AwayFromZero));
        _current = NewReader();
    }

    internal static VideoDecoder? Webcam(Project project, int maxWidth, int outputFps = 0)
    {
        if (project.Webcam is not { Visible: true } cam || cam.Replacement is { IsImage: true }) return null;
        var video = cam.Replacement;
        // Both streams share the source clock, including edit points and speed.
        return new VideoDecoder(project with
        {
            Source = video?.Path ?? cam.Path!, Width = WebcamTrack.Edge, Height = WebcamTrack.Edge,
            Fps = video?.Fps ?? WebcamTrack.Fps, SourceDuration = video?.Duration ?? cam.Duration,
            Webcam = null, PointerPath = null
        }, maxWidth, outputFps, video != null);
    }

    private Reader NewReader() => new(_project.Source, _rate, _format, _pool, cropSquare: _replacement,
        recording: _project.PointerPath != null, downscale: _format.Width < _project.Width);

    // Keep the entire fast preview (including pointer and webcam) on one clock.
    // Playback ticks can jitter. Anchor to the clip so its first frame is retained.
    internal static double PreviewTime(Project project, double time)
    {
        var (i, source) = project.Locate(time);
        var clip = project.Clips[i];
        if (clip.Speed <= 4) return time;
        double local = (source - clip.In) / clip.Speed;
        double frame = Math.Floor(local * LiveFps + 1e-6);
        return Math.Min(time, time - local + frame / LiveFps + 1e-9);
    }

    // Only decimate when the requested samples have an exact integer spacing.
    // Arbitrary seeks, paused frames and fractional ratios retain full precision.
    private int Stride(VideoClip clip, bool playing)
    {
        int fps = playing ? LiveFps : _outputFps;
        if (fps <= 0 || clip.Speed <= 4) return 1;
        double step = _rate * clip.Speed / fps;
        return step >= 2 && Math.Abs(step - Math.Round(step)) < 1e-9 ? (int)Math.Round(step) : 1;
    }

    // Trim ends are exclusive. Both look-ahead and on-demand seeks must use
    // exactly the same frame, including fractional edits and a shorter webcam.
    private long Index(VideoClip clip, double sourceTime)
    {
        long end = (long)Math.Ceiling(clip.Out * _rate - 1e-6);
        if (!_replacement) end = Math.Min(_total, end);
        return Math.Clamp((long)Math.Floor(sourceTime * _rate + 1e-6), 0, Math.Max(0, end - 1));
    }

    // A replacement can span multiple passes through one short video. Keep
    // edits and speed on the recording clock and wrap only the decoder index.
    private readonly record struct Segment(int Clip, long Pass);

    public SKBitmap Frame(double time, CancellationToken token, bool playing = false)
    {
        token.ThrowIfCancellationRequested();
        var (i, sourceTime) = _project.Locate(time);
        var clip = _project.Clips[i];
        long index = Index(clip, sourceTime);
        var segment = new Segment(i, index / _total);
        if (_next is { } next && playing && next.Target == segment)
        {
            _next = null;
            var prepared = next.Take(token);
            if (prepared != null)
            {
                _current.Dispose();
                _current = prepared;
            }
        }

        var ahead = playing ? NextCut(segment, sourceTime) : null;
        if (_next != null && _next.Target != ahead) CancelUpcoming();
        // Rapid scrubbing must not create a queue of cancelled FFmpeg readers.
        if (ahead is { } target && _next == null && _retiring.IsCompleted)
        {
            var upcoming = _project.Clips[target.Clip];
            long first = Math.Max(Index(upcoming, upcoming.In), target.Pass * _total);
            _next = new Upcoming(target, NewReader(), first % _total, Stride(upcoming, true));
        }
        return _current.Frame(index % _total, Stride(clip, playing), token);
    }

    private Segment? NextCut(Segment current, double sourceTime)
    {
        var clips = _project.Clips;
        double elapsed = 0;
        for (int j = current.Clip; j < clips.Length; j++)
        {
            var a = clips[j];
            if (_replacement && _total > 1)
            {
                long pass = j == current.Clip ? current.Pass : Index(a, a.In) / _total;
                long wrap = (pass + 1) * _total;
                if (wrap <= Index(a, a.Out) && elapsed + (wrap / _rate - sourceTime) / a.Speed <= LookAhead)
                    return new(j, pass + 1);
            }
            elapsed += (a.Out - sourceTime) / a.Speed;
            if (elapsed > LookAhead || j + 1 == clips.Length) break;
            var b = clips[j + 1];
            sourceTime = b.In;
            long start = Index(b, b.In);
            long step = start % _total - Index(a, a.Out) % _total;
            int stride = Stride(a, true);
            if (step < 0 || step > 1 || stride != Stride(b, true) ||
                (start - Index(a, a.In)) % stride != 0) return new(j + 1, start / _total);
        }
        return null;
    }

    private void CancelUpcoming()
    {
        if (_next != null) _retiring = _next.DisposeAsync().AsTask();
        _next = null;
    }

    public void Dispose()
    {
        CancelUpcoming();
        _current.Dispose();
        _pool.Dispose();
    }

    // Only this worker may access its reader before ownership is transferred.
    // A failed speculative seek falls back to the foreground decoder at the cut.
    private sealed class Upcoming : IAsyncDisposable
    {
        private bool _consumed;
        internal Segment Target { get; }
        private readonly CancellationTokenSource _stop = new();
        private readonly Task<Reader?> _ready;

        internal Upcoming(Segment target, Reader reader, long index, int stride)
        {
            Target = target;
            _ready = Task.Run<Reader?>(() =>
            {
                try
                {
                    using var first = reader.Frame(index, stride, _stop.Token);
                    return reader;
                }
                catch (Exception e)
                {
                    reader.Dispose();
                    if (e is OperationCanceledException or IOException or InvalidDataException
                        or System.ComponentModel.Win32Exception) return null;
                    throw;
                }
            });
        }

        internal Reader? Take(CancellationToken token)
        {
            ObjectDisposedException.ThrowIf(_consumed, this);
            _consumed = true;
            using (_stop)
            using (token.Register(_stop.Cancel))
                return _ready.GetAwaiter().GetResult();
        }

        public ValueTask DisposeAsync()
        {
            if (_consumed) return ValueTask.CompletedTask;
            _consumed = true;
            _stop.Cancel();
            return new(_ready.ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully) t.Result?.Dispose();
                else _ = t.Exception;
                _stop.Dispose();
            }, TaskScheduler.Default));
        }
    }

    private sealed class Reader(string source, double rate, SKImageInfo format, VideoFramePool pool,
        bool cropSquare, bool recording, bool downscale) : IDisposable
    {
        private MediaProcess? _pipe;
        private SKBitmap? _last;
        private long _current = -1;
        private int _stride = 1;
        private bool _ended;

        public SKBitmap Frame(long index, int stride, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                long delta = index - _current;
                if (_pipe is null || _stride != stride || delta < 0 || delta % stride != 0 ||
                    delta > Math.Max(8 * stride, rate * .5))
                    Seek(index, stride, token);
                if (index > _current && !_ended)
                {
                    // Unregister before the final cancellation check. A late
                    // cancellation must not kill an otherwise reusable pipe.
                    using var cancel = token.Register(_pipe!.Abort);
                    var frame = Decode(index, token);
                    if (frame != null)
                    {
                        _last?.Dispose();
                        _last = frame;
                    }
                }
                token.ThrowIfCancellationRequested();
                if (_last == null) throw new InvalidDataException("No video frame at the requested time");
                // The caller owns a new Skia reference, without copying the immutable pixel buffer.
                var view = new SKBitmap();
                if (_last.ExtractSubset(view, new SKRectI(0, 0, format.Width, format.Height))) return view;
                view.Dispose();
                throw new InvalidDataException("Cannot create frame view");
            }
            catch
            {
                Dispose();
                token.ThrowIfCancellationRequested();
                throw;
            }
        }

        private void Seek(long index, int stride, CancellationToken token)
        {
            Dispose();
            token.ThrowIfCancellationRequested();
            // Decode from the previous keyframe. The fps filter consumes negative PTS
            // before frame zero, preserving the last image across sparse VFR gaps.
            var select = stride > 1 ? $"select='not(mod(n,{stride}))'," : "";
            const string square = "crop=w='min(iw,ih)':h='min(iw,ih)':exact=1,";
            var scale = $"scale={format.Width}:{format.Height}:flags=bilinear";
            var grid = $"fps={Number(rate)}:start_time=0:round=near";
            // Our recorder assigns the first update after an idle gap the
            // duration of that gap. Keep the old picture until the last frame
            // interval. tblend at zero opacity copies the previous picture
            // with the next PTS, and a terminal clone flushes the last picture.
            const string captureTiming = "tpad=stop=1:stop_mode=clone,tblend=all_opacity=0," +
                "setpts='max(PREV_INPTS,PTS-round(1/(max(FRAME_RATE,30)*TB)))',";
            // When reducing resolution, retain only the smaller YUV frame.
            // At high strides discard unused frames before scaling instead.
            var filter = recording && downscale && stride == 1
                ? scale + "," + captureTiming + grid
                : (recording ? captureTiming : "") + grid + "," + select + (cropSquare ? square : "") + scale;
            // A long sample can itself be a keyframe. Seek back through one
            // recorder idle interval so the preceding picture is still available.
            double at = index / rate;
            double preroll = recording ? Math.Min(1, at) : 0;
            // rawvideo only packs existing pixels. Frame threading here queues
            // several additional full-size pictures without accelerating decode.
            _pipe = MediaProcess.OpenVideo([
                "-y", "-ss", Number(at - preroll), "-itsoffset", Number(-preroll),
                "-noaccurate_seek", "-threads", "4", "-protocol_whitelist", "file",
                "-i", Path.GetFullPath(source), "-map", "0:V:0", "-an", "-filter_threads", "2",
                "-vf", filter, "-fps_mode", "passthrough", "-pix_fmt", "bgra", "-threads:v", "1",
                "-f", "rawvideo", "pipe:1"
            ], format.BytesSize, token);
            _stride = stride;
            _current = index - stride;
            _ended = false;
        }

        private SKBitmap? Decode(long index, CancellationToken token)
        {
            var frame = pool.Rent();
            try
            {
                var valid = false;
                while (_current < index)
                {
                    token.ThrowIfCancellationRequested();
                    int read = _pipe!.ReadVideoFrame(frame);
                    if (read == 0)
                    {
                        _pipe.Finish(token);
                        _ended = true;
                        break;
                    }
                    if (read != frame.ByteCount) throw new EndOfStreamException("Incomplete video frame");
                    valid = true;
                    _current += _stride;
                }
                if (!valid)
                {
                    frame.Dispose();
                    return null;
                }
                frame.SetImmutable();
                return frame;
            }
            catch
            {
                frame.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            _pipe?.Dispose();
            _pipe = null;
            _last?.Dispose();
            _last = null;
        }
    }
}
