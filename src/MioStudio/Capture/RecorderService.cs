using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MioStudio.Core;
using MioStudio.Media;
using ScreenRecorderLib;

namespace MioStudio.Capture;

/// <summary>One recording. Device shutdown cannot block the UI or the next recording.</summary>
public sealed class RecorderService : IDisposable
{
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Lock _gate = new();
    private Process? _worker;
    private readonly WebcamFeed? _feed;
    private readonly nint _controls;
    private readonly bool _displayKeys;
    private WebcamRecording? _webcam;

    public RecorderService() { }
    internal RecorderService(WebcamFeed? feed, nint controls = 0, bool displayKeys = false)
        => (_feed, _controls, _displayKeys) = (feed, controls, displayKeys);
    public WebcamTrack? Webcam { get; private set; }
    public string? WebcamError { get; private set; }
    public string? MicrophonePath { get; private set; }
    public string? MicrophoneError { get; private set; }
    private string? _microphoneStage;
    private bool _microphoneEncoded;
    internal string? WebcamPath => _webcam?.Path;
    private PointerSampler? _pointer;
    private Task<string?>? _finished;
    private Task<PointerTrack>? _stop;
    private TaskCompletionSource<bool>? _transition;
    private string? _file;
    private volatile bool _disposed, _stopping;
    private volatile string _stage = "startup";
    public event Action<string>? Failed;
    public string? RecoveryReason { get; private set; }
    private volatile bool _recovering;
    public bool IsRecovering => _recovering;

    public static IReadOnlyList<CaptureTarget> GetTargets() => CaptureTarget.Enumerate();
    public static IReadOnlyList<AudioDevice> GetMicrophones() => Recorder.GetSystemAudioCaptureDevices()
        .Select(d => new AudioDevice(d.FriendlyName, d.DeviceName)).ToArray();
    public static IReadOnlyList<AudioDevice> GetSpeakers() => Recorder.GetSystemAudioLoopbackDevices()
        .Select(d => new AudioDevice(d.FriendlyName, d.DeviceName)).ToArray();
    public static IReadOnlyList<AudioDevice> GetCameras() => Recorder.GetSystemVideoCaptureDevices()
        .Select(d => new AudioDevice(d.FriendlyName, d.DeviceName)).ToArray();
    public static bool ExcludeFromCapture(nint hwnd) => Recorder.SetExcludeFromCapture(hwnd, true);

    // The screen MP4 can carry loopback only. The microphone has its own file.
    internal static AudioOptions ConfigureAudio(string? speakerId)
    {
        var options = new AudioOptions { Bitrate = AudioBitrate.bitrate_192kbps };
        if (speakerId != null)
            options.AudioSources.Add(speakerId.Length > 0 ? new LoopbackAudioSource(speakerId)
                : LoopbackAudioSource.Default ?? throw new InvalidOperationException("No audio output is available."));
        options.IsAudioEnabled = options.AudioSources.Count > 0;
        return options;
    }

    public async Task StartAsync(CaptureTarget target, string outputPath, int fps, string? microphoneId,
        string? speakerId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (fps is < 1 or > 120) throw new ArgumentOutOfRangeException(nameof(fps));
        var file = Path.GetFullPath(outputPath);
        if (File.Exists(file)) throw new IOException("The recording path already exists.");
        if (microphoneId != null && File.Exists(Path.ChangeExtension(file, ".mic.flac")))
            throw new IOException("Microphone file already exists.");
        var request = new CaptureRequest(Environment.ProcessId, file, target.DisplayName, target.Handle, target.OwnerId,
            fps, microphoneId, speakerId, Guid.NewGuid());
        // Reserve the single session before the first await. The camera may
        // still be negotiating its format when the owner closes the window.
        CancellationToken token;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_file != null) throw new InvalidOperationException("Recording already started.");
            _file = file;
            token = _lifetime.Token;
        }
        var info = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "MioStudio.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            ArgumentList = { CaptureWorker.Switch }
        };
        try
        {
            if (_feed != null) await _feed.WaitForReadyAsync(token).ConfigureAwait(false);
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_feed != null) _webcam = new WebcamRecording(_feed, file);
                if (microphoneId != null) _microphoneStage = MicrophoneRecording.Staging(file, request.Take);
                _pointer = new PointerSampler(target, target.GetBounds(), _controls, _displayKeys);
                _worker = Process.Start(info) ?? throw new IOException("Could not launch capture.");
                _finished = ObserveAsync(_worker, token);
            }
            await _worker.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request).AsMemory(), token).ConfigureAwait(false);
            await _started.Task.WaitAsync(TimeSpan.FromSeconds(20), token).ConfigureAwait(false);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private async Task<string?> ObserveAsync(Process worker, CancellationToken token)
    {
        string? error = "Capture process closed unexpectedly.";
        try
        {
            using var output = worker.StandardOutput;
            while (await output.ReadLineAsync(token).ConfigureAwait(false) is { } status)
            {
                if (status == CaptureWorker.Done) { error = null; break; }
                if (status == CaptureWorker.MicrophoneSaved) { _microphoneEncoded = true; continue; }
                if (status.StartsWith(CaptureWorker.MicrophoneFailure, StringComparison.Ordinal))
                {
                    MicrophoneError = JsonSerializer.Deserialize<string>(status[CaptureWorker.MicrophoneFailure.Length..]);
                    continue;
                }
                if (status.StartsWith("error ", StringComparison.Ordinal))
                {
                    error = JsonSerializer.Deserialize<string>(status[6..]) ?? "Recording failed.";
                    break;
                }
                if (status is not (CaptureWorker.Recording or CaptureWorker.Paused or CaptureWorker.Finalizing)) continue;
                lock (_gate)
                {
                    if (_disposed || _stage == status) continue;
                    _stage = status;
                    if (!_stopping)
                    {
                        _pointer?.SetRunning(status == CaptureWorker.Recording);
                        _webcam?.SetRunning(status == CaptureWorker.Recording);
                    }
                    if (status == CaptureWorker.Recording) _started.TrySetResult();
                    _transition?.TrySetResult(status != CaptureWorker.Finalizing);
                    _transition = null;
                }
            }
            // A native device can stall even after the encoder has completed.
            worker.StandardInput.Close();
            var exit = worker.WaitForExitAsync(token);
            try { await exit.WaitAsync(TimeSpan.FromSeconds(2), token).ConfigureAwait(false); }
            catch (TimeoutException)
            {
                Terminate(worker);
                await exit.WaitAsync(TimeSpan.FromSeconds(2), token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or JsonException or TimeoutException)
        {
            if (!_disposed)
            {
                Terminate(worker);
                error ??= ex.Message;
            }
        }
        lock (_gate) _transition?.TrySetResult(false);
        if (!_disposed)
        {
            _pointer?.SetRunning(false);
            _webcam?.SetRunning(false);
            if (!_started.Task.IsCompleted) _started.TrySetException(new IOException(error ?? "Recording did not start."));
            else if (!_stopping) Failed?.Invoke(error ?? "Recording stopped unexpectedly.");
        }
        return error;
    }

    private void Send(string command)
    {
        if (_worker == null || _disposed) return;
        try { _worker.StandardInput.WriteLine(command); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { /* ObserveAsync reports the exit. */ }
    }

    // The HUD must not claim that capture is paused until the worker confirms
    // it. Stop remains available while a transition is in flight.
    public async Task<bool> SetPausedAsync(bool paused)
    {
        string desired = paused ? CaptureWorker.Paused : CaptureWorker.Recording;
        Task<bool> change;
        lock (_gate)
        {
            if (_disposed || _stopping || _stage is not (CaptureWorker.Recording or CaptureWorker.Paused))
                return false;
            // An in-flight change to the opposite state has not been undone.
            if (_stage == desired) return _transition == null;
            if (_transition == null)
            {
                _transition = new(TaskCreationOptions.RunContinuationsAsynchronously);
                Send(paused ? "pause" : "resume");
            }
            change = _transition.Task;
        }
        try { return await change.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); }
        catch (TimeoutException) { return false; }
    }

    public Task<PointerTrack> StopAsync()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_worker == null || _pointer == null || _finished == null || _file == null)
                throw new InvalidOperationException("Recording has not started.");
            return _stop ??= FinishAsync(_worker, _pointer, _finished, _file, _lifetime.Token);
        }
    }

    private async Task<PointerTrack> FinishAsync(Process worker, PointerSampler pointer, Task<string?> finished, string file,
        CancellationToken token)
    {
        _stopping = true;
        _transition?.TrySetResult(false);
        pointer.SetRunning(false);
        var camera = FinishWebcamAsync();
        Send("stop");
        var track = Task.Run(pointer.Finish);
        string? error;
        try { error = await finished.WaitAsync(TimeSpan.FromSeconds(8), token).ConfigureAwait(false); }
        catch (TimeoutException)
        {
            error = $"Capture stalled during {_stage}.";
            Terminate(worker);
            await worker.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(3), token).ConfigureAwait(false);
        }
        token.ThrowIfCancellationRequested();
        FinishMicrophone(file);
        var result = await track.ConfigureAwait(false);
        await camera.ConfigureAwait(false);
        await WaitForFileAsync(file, token).ConfigureAwait(false);
        if (error != null)
        {
            _recovering = true;
            double stopTime = result.Samples.Length == 0 ? 0 : result.Samples[^1].Time;
            await RecoverAsync(file, error, stopTime, token).ConfigureAwait(false);
            RecoveryReason = error;
        }
        return result;
    }

    private void FinishMicrophone(string screen)
    {
        if (Interlocked.Exchange(ref _microphoneStage, null) is not { } staging) return;
        if (!_microphoneEncoded || !File.Exists(staging))
        {
            MicrophoneError ??= "Microphone recording did not finish.";
            _ = DiscardMicrophoneAsync(staging);
            return;
        }
        string path = Path.ChangeExtension(screen, ".mic.flac");
        try { File.Move(staging, path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Keep the verified recording under its unique name if another
            // program has taken the intended name while we were recording.
            path = staging;
        }
        MicrophonePath = path;
    }

    private async Task FinishWebcamAsync()
    {
        if (_webcam == null) return;
        try { Webcam = await _webcam.FinishAsync().ConfigureAwait(false); }
        catch (Exception ex)
        {
            // Never throw away a valid screen capture because its companion failed.
            WebcamError = ex.GetBaseException().Message;
        }
    }

    // A Media Foundation file lock can outlive the encoder process briefly.
    // Wait for actual access rather than adding a fixed delay to every stop.
    private static async Task WaitForFileAsync(string path, CancellationToken token)
    {
        var timer = Stopwatch.StartNew();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
                return;
            }
            catch (IOException e) when ((e.HResult & 0xffff) is 32 or 33 && timer.Elapsed.TotalSeconds < 4)
            {
                await Task.Delay(80, token).ConfigureAwait(false);
            }
        }
    }

    // Rebuild the index from finished fragments. Never replace a source unless
    // a playable video has been verified, and never re-encode the recording.
    private static async Task RecoverAsync(string file, string reason, double stopTime, CancellationToken token)
    {
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".mp4";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            await Task.Run(() =>
            {
                // Never extend an interrupted project into the watchdog wait.
                List<string> args = ["-n", "-fflags", "+discardcorrupt", "-protocol_whitelist", "file",
                    "-i", file, "-map", "0:v:0", "-map", "0:a:0?", "-c", "copy"];
                if (stopTime > 0) args.AddRange(["-t", MediaProcess.Number(stopTime)]);
                args.Add(temp);
                using var mux = new MediaProcess(args, deadline.Token);
                mux.Finish(deadline.Token);
            }, deadline.Token).ConfigureAwait(false);
            var info = await MediaProbe.ReadAsync(temp, deadline.Token).ConfigureAwait(false);
            if (info.Width == 0) throw new InvalidDataException("No completed video fragment.");
            deadline.Token.ThrowIfCancellationRequested();
            File.Move(temp, file, true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            throw new IOException($"{reason} {ex.Message} ({file})", ex);
        }
        finally { File.Delete(temp); }
    }

    private static void Terminate(Process worker)
    {
        try { if (!worker.HasExited) worker.Kill(); }
        catch (InvalidOperationException) { }
    }

    // A crashed worker closes the pipe first. Its encoder may still be
    // releasing the file, so retry in the background without blocking the HUD.
    internal static async Task DiscardMicrophoneAsync(string staging)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { File.Delete(staging); return; }
            catch (IOException e) when ((e.HResult & 0xffff) is 32 or 33 && attempt < 30)
            {
                await Task.Delay(100).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning(e.Message);
                return;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _transition?.TrySetResult(false);
        }
        _lifetime.Cancel();
        _started.TrySetCanceled();
        if (_worker != null)
        {
            Terminate(_worker);
            _worker.Dispose();
        }
        _webcam?.Dispose();
        if (Interlocked.Exchange(ref _microphoneStage, null) is { } staging) _ = DiscardMicrophoneAsync(staging);
        _pointer?.Dispose();
        _lifetime.Dispose();
    }
}
