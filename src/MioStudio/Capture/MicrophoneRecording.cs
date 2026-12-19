using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using MioStudio.Media;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace MioStudio.Capture;

// Both device access and encoding live in the screen worker, behind its stop watchdog.
// The endpoint is opened before video starts, but only active windows reach the pipe.
internal sealed class MicrophoneRecording : IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<string?> encoded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task device;
    private readonly MicrophoneTimeline timeline = new();
    private readonly Lock gate = new();
    private long stopAt = long.MaxValue;
    private bool running;
    internal Task Ready => ready.Task;
    internal Task<string?> Encoded => encoded.Task;

    internal static string Staging(string video, Guid take) =>
        Path.Combine(Path.GetDirectoryName(video)!, $".mio-{take:N}.flac");

    internal MicrophoneRecording(string deviceId, string path)
    {
        device = Task.Factory.StartNew(() =>
        {
            try { Encode(deviceId, path, lifetime.Token); }
            catch (Exception e)
            {
                if (!ready.TrySetException(e)) encoded.TrySetException(e);
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    // WASAPI timestamps use performance-counter time converted to 100 ns ticks.
    private static long Frame(long ticks) => (long)Math.Round(ticks * (double)AudioMix.Rate / TimeSpan.TicksPerSecond);
    private static long Now => Frame(Stopwatch.GetElapsedTime(0).Ticks);

    internal void SetRunning(bool active)
    {
        lock (gate)
        {
            if (stopAt != long.MaxValue || running == active) return;
            timeline.Transition(Now, active);
            running = active;
        }
    }

    internal void Stop()
    {
        lock (gate)
        {
            if (stopAt != long.MaxValue) return;
            long end = Now;
            if (running) timeline.Transition(end, false);
            Volatile.Write(ref stopAt, end);
            lifetime.CancelAfter(TimeSpan.FromSeconds(4));
        }
    }

    internal static MediaProcess Encoder(string path, CancellationToken token) =>
        new(["-n", "-f", "s16le", "-ar", MediaProcess.Number(AudioMix.Rate), "-ac", "1", "-i", "pipe:0",
            "-c:a", "flac", "-compression_level", "3", "-threads", "1", path], token, write: true);

    private void Encode(string deviceId, string path, CancellationToken token)
    {
        using var devices = new MMDeviceEnumerator();
        using var endpoint = deviceId.Length == 0
            ? devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia)
            : devices.GetDevice(deviceId);
        if (endpoint.State != DeviceState.Active || endpoint.DataFlow != DataFlow.Capture)
            throw new IOException("The selected microphone is unavailable.");
        using var client = endpoint.AudioClient;
        client.Initialize(AudioClientShareMode.Shared,
            AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality,
            200 * TimeSpan.TicksPerMillisecond, 0, new WaveFormat(AudioMix.Rate, 16, 1), Guid.Empty);
        using var pipe = Encoder(path, token);
        var packets = client.AudioCaptureClient;
        var buffer = new short[client.BufferSize];
        client.Start();
        try
        {
            ready.TrySetResult();
            string? interrupted = null;
            try { Read(packets, buffer, pipe.Input, token); }
            // An unplugged endpoint should not cost the entire take.
            catch (COMException e) when (timeline.HasSamples) { interrupted = e.Message; }
            if (!timeline.HasSamples) throw new IOException("Empty microphone recording.");
            pipe.Finish(token);
            // Report a flushed FLAC before a potentially stalled driver teardown.
            encoded.TrySetResult(interrupted);
        }
        finally { client.Stop(); }
    }

    private void Read(AudioCaptureClient packets, short[] buffer, Stream output, CancellationToken token)
    {
        long next = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            long end = Volatile.Read(ref stopAt);
            // Drain the final hardware packet, bounded even when a muted device
            // supplies no callbacks. Never write samples beyond the stop edge.
            if (end != long.MaxValue && (next >= end || Now - end > AudioMix.Rate / 8))
            {
                timeline.Write(output, end, []);
                return;
            }
            if (packets.GetNextPacketSize() == 0) { Thread.Sleep(5); continue; }
            var address = packets.GetBuffer(out int count, out var flags, out _, out long qpc);
            try
            {
                if ((flags & AudioClientBufferFlags.Silent) != 0) Array.Clear(buffer, 0, count);
                else Marshal.Copy(address, buffer, 0, count);
            }
            finally { packets.ReleaseBuffer(count); }
            long now = Now;
            long first = Frame(qpc);
            if ((flags & AudioClientBufferFlags.TimestampError) != 0 ||
                first < now - AudioMix.Rate || first + count > now)
                first = next > 0 && Math.Abs(next + count - now) < AudioMix.Rate / 20
                    ? Math.Min(next, now - count) : now - count;
            timeline.Write(output, first, buffer.AsSpan(0, count));
            next = first + count;
        }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        _ = device.ContinueWith(t => { _ = encoded.Task.Exception; lifetime.Dispose(); }, TaskScheduler.Default);
    }
}

// The device may return a packet straddling either edge of a pause. Transport
// callbacks only enqueue timestamps. One consumer clips and concatenates ranges.
internal sealed class MicrophoneTimeline
{
    private readonly ConcurrentQueue<(long At, bool Running)> changes = new();
    private readonly byte[] silence = new byte[8192];
    private long opened, completed, written;
    private bool active;
    internal bool HasSamples => written > 0;

    internal void Transition(long at, bool running) => changes.Enqueue((at, running));

    internal void Write(Stream output, long first, ReadOnlySpan<short> samples)
    {
        long end = first + samples.Length;
        while (changes.TryPeek(out var change) && change.At <= end)
        {
            changes.TryDequeue(out _);
            if (active)
            {
                WriteWindow(output, first, samples, change.At);
                completed += change.At - opened;
                Pad(output, completed);
            }
            active = change.Running;
            opened = change.At;
        }
        if (active) WriteWindow(output, first, samples, end);
    }

    private void WriteWindow(Stream output, long first, ReadOnlySpan<short> samples, long end)
    {
        long start = Math.Max(first, opened);
        if (start >= end) return;
        long target = completed + start - opened;
        samples = samples.Slice((int)(start - first), (int)(end - start));
        long gap = target - written;
        // Real discontinuities need silence or overlap removal. Correct small
        // clock drift gradually at the quietest sample instead of inserting clicks.
        if (Math.Abs(gap) > AudioMix.Rate / 200 || written == completed)
        {
            Pad(output, target);
            samples = samples[(int)Math.Min(samples.Length, written - target)..];
        }
        else if (Math.Abs(gap) > AudioMix.Rate / 1000 && samples.Length > 1)
        {
            int splice = 0;
            for (int i = 1; i < samples.Length; i++)
                if (Math.Abs((int)samples[i]) < Math.Abs((int)samples[splice])) splice = i;
            output.Write(MemoryMarshal.AsBytes(samples[..(splice + (gap > 0 ? 1 : 0))]));
            written += splice + (gap > 0 ? 1 : 0);
            samples = samples[(splice + (gap < 0 ? 1 : 0))..];
        }
        output.Write(MemoryMarshal.AsBytes(samples));
        written += samples.Length;
    }

    private void Pad(Stream output, long until)
    {
        while (written < until)
        {
            int frames = (int)Math.Min(until - written, silence.Length / 2);
            output.Write(silence, 0, frames * 2);
            written += frames;
        }
    }
}
