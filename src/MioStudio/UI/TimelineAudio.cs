using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MioStudio.Core;
using MioStudio.Media;
using SkiaSharp;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

internal sealed partial class Timeline
{
    MusicEnvelope? musicEnvelope;
    public float[] Peaks { get; set; } = [];
    public float[] MicrophonePeaks { get; set; } = [];

    sealed record Waveform(double Start, double End)
    {
        public float[] Peaks = [];
        public CancellationTokenSource? Job;
    }
    readonly Dictionary<string, Waveform> audioPeaks = new(StringComparer.OrdinalIgnoreCase);
    enum WaveChannel { Source, Microphone, Music }
    // Every cut of a recording shares the same baseline and fader.
    readonly Dictionary<(WaveChannel Channel, int Index), ScaleTransform> waveScales = [];
    readonly SemaphoreSlim peakWorker = new(1, 1);
    // Accessed on the dispatcher. Even cancelled readers must leave their
    // finally block before the last reference to the semaphore is released.
    int readers;
    bool retired;

    internal Task LoadAudioPeaks()
    {
        if (retired) return Task.CompletedTask;
        // A split or a trim normally stays inside the existing envelope.
        // Keep the in-flight job when another source is added or removed.
        var ranges = project.Audio.GroupBy(a => a.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (Start: g.Min(a => a.In), End: g.Max(a => a.Out)), StringComparer.OrdinalIgnoreCase);
        foreach (var (path, wave) in audioPeaks)
        {
            if (ranges.TryGetValue(path, out var range) && wave.Start <= range.Start && wave.End >= range.End &&
                (wave.Job != null || wave.Peaks.Length > 0))
            {
                ranges.Remove(path);
                continue;
            }
            audioPeaks.Remove(path);
            _ = wave.Job?.CancelAsync();
        }
        return Task.WhenAll(ranges.Select(entry =>
        {
            var wave = new Waveform(entry.Value.Start, entry.Value.End);
            audioPeaks.Add(entry.Key, wave);
            return ReadPeaks(entry.Key, wave);
        }));
    }

    async Task ReadPeaks(string path, Waveform wave)
    {
        using var job = wave.Job = new CancellationTokenSource();
        var token = job.Token;
        readers++;
        try
        {
            await peakWorker.WaitAsync(token);
            try
            {
                var peaks = await MediaProbe.WaveformAsync(path, 2600, wave.Start, wave.End, token);
                if (token.IsCancellationRequested) return;
                wave.Peaks = peaks;
                Refresh();
            }
            finally { peakWorker.Release(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!token.IsCancellationRequested) App.Log(ex); }
        finally
        {
            wave.Job = null;
            if (--readers == 0 && retired) peakWorker.Dispose();
        }
    }

    void StopAudioPeaks()
    {
        foreach (var wave in audioPeaks.Values) _ = wave.Job?.CancelAsync();
        audioPeaks.Clear();
    }

    static double VideoWaveHeight(double height) => Math.Min(18, height * .34);
    static string Level(double gain) => gain == 0 ? L("静音", "Muted") : gain < .005 ? "<1%" : $"{gain * 100:0}%";

    void DrawRecordingLevels(DrawingContext g)
    {
        g.PushClip(new RectangleGeometry(new(0, Ruler, Right, Math.Max(0, PrimaryEnd - Ruler))));
        double top = Ruler + videoHeight - 2;
        if (AudioExpanded)
        {
            if (project.HasAudio) Channel(SystemSound, project.SourceGain);
            if (project.Microphone is { } mic) Channel(Microphone, mic.Gain);
        }
        else if (project.SourceGain == 0 && project.Microphone is not { Gain: > 0 })
        {
            double height = VideoWaveHeight(videoHeight - 4);
            Shade(top - height, height);
        }
        g.Pop();

        void Channel(LayerStyle style, double gain)
        {
            string color = gain == 0 ? "Muted" : style.IconColor;
            string icon = gain == 0 ? "\uE74F" : style.Symbol;
            Label(g, icon, 10, top + ChannelHeight / 2, color, 19, 13, true);
            if (Gutter > 40)
                Label(g, Level(gain), 32, top + ChannelHeight / 2, color, Gutter - 42, 11);
            if (gain == 0) Shade(top, ChannelHeight);
            top += ChannelHeight;
        }

        void Shade(double y, double height)
        {
            foreach (var (span, bounds) in paintedClips)
            {
                if (span.Id.Lane != Lane.Video) continue;
                double x = Math.Max(Gutter, bounds.Left + 1), end = Math.Min(Right, bounds.Right - 1);
                if (end > x) g.DrawRoundedRectangle(B("#AA0B0D12"), null, new(x, y, end - x, height - 1), 3, 3);
            }
        }
    }

    // Source time is local to this retained clip, including speed and trims.
    // Expanding never creates a second hit target or a second timeline.
    void DrawClipAudio(DrawingContext g, VideoClip clip, Rect bounds, Rect visible)
    {
        double height = AudioExpanded ? ChannelHeight : VideoWaveHeight(bounds.Height);
        double y = bounds.Bottom - (AudioExpanded ? SoundHeight : height);
        double inset = visible.Width > 10 ? 2 : 0;
        if (project.HasAudio) Paint(Peaks, WaveChannel.Source);
        if (project.Microphone != null) Paint(MicrophonePeaks, WaveChannel.Microphone);

        void Paint(float[] peaks, WaveChannel channel)
        {
            // In the overview the two envelopes share a centerline and ink.
            // Their union shows the louder peak at each time after both gains.
            bool overlay = !AudioExpanded && project.HasAudio && channel == WaveChannel.Microphone;
            var style = channel == WaveChannel.Microphone && !overlay ? Microphone : SystemSound;
            var band = new Rect(visible.Left + inset, y + 1, visible.Width - 2 * inset, height - 2);
            if (!overlay) g.DrawGeometry(style.Body, style.Rim, Surface.Contour(band, 3.5));
            DrawWave(g, new(bounds.Left, band.Top, bounds.Width, band.Height),
                Math.Max(Gutter, band.Left + 2), Math.Min(Right, band.Right - 2), clip.In, clip.Speed,
                project.SourceDuration, peaks, style.Accent, channel);
            if (AudioExpanded) y += height;
        }
    }

    void ApplyWaveGains()
    {
        foreach (var (key, scale) in waveScales)
        {
            double gain = key.Channel switch
            {
                WaveChannel.Source => project.SourceGain,
                WaveChannel.Microphone => project.Microphone?.Gain ?? 0,
                _ => project.Audio[key.Index].Volume
            };
            // The bitmap stores sqrt(peak), so the resulting height is sqrt(peak * gain).
            double amplitude = Math.Sqrt(Math.Max(0, gain));
            if (scale.ScaleY != amplitude) scale.ScaleY = amplitude;
        }
    }

    void DrawWave(DrawingContext g, Rect rect, double left, double right, double start, double speed,
        double sourceLength, float[] peaks, string color, WaveChannel channel, int index = 0)
    {
        if (peaks.Length == 0 || sourceLength <= 0 || right - left <= 1) return;
        // Only the mic can reach twice the displayed height at 400%.
        // Keep other layers at native resolution during playback.
        double height = rect.Height;
        double verticalDpi = channel == WaveChannel.Microphone ? dpi * Math.Sqrt(MicrophoneTrack.MaxVolume) : dpi;
        int w = (int)Math.Ceiling((right - left) * dpi), h = (int)Math.Ceiling(height * verticalDpi);
        using var pixels = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(pixels);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale((float)(w / (right - left)), (float)(h / height));
        var tint = B(color).Color;
        using var ink = new SKPaint { Color = new(tint.R, tint.G, tint.B, tint.A), StrokeWidth = 1.2f, IsAntialias = true };
        double perPixel = speed * peaks.Length / (sourceLength * Scale);
        double first = start / sourceLength * peaks.Length;
        for (double x = left + 1; x < right; x += 2)
        {
            double a = first + (x - rect.Left) * perPixel;
            int ix = Math.Clamp((int)a, 0, peaks.Length - 1);
            int limit = Math.Min(peaks.Length, (int)Math.Ceiling(a + Math.Min(2, right - x) * perPixel));
            float peak = peaks[ix];
            for (int j = ix + 1; j < limit; j++) peak = Math.Max(peak, peaks[j]);
            if (peak <= 0) continue;
            if (channel == WaveChannel.Music && musicEnvelope != null)
                peak *= musicEnvelope.GainAt(AudioMix.Frame(T(x)));
            var size = Math.Sqrt(peak) * (height - 2) * .5;
            var column = (float)(x - left);
            canvas.DrawLine(column, (float)(height * .5 - size), column, (float)(height * .5 + size), ink);
        }
        var wave = BitmapSource.Create(w, h, 96 * dpi, 96 * verticalDpi, PixelFormats.Pbgra32, null,
            pixels.GetPixels(), pixels.ByteCount, pixels.RowBytes);
        wave.Freeze();
        if (!waveScales.TryGetValue((channel, index), out var scale))
            waveScales[(channel, index)] = scale = new ScaleTransform(1, 1, 0, rect.Top + height * .5);
        g.PushClip(new RectangleGeometry(new(left, rect.Top + 1, right - left, height - 2)));
        g.PushTransform(scale);
        g.DrawImage(wave, new(left, rect.Top, right - left, height));
        g.Pop();
        g.Pop();
    }
}
