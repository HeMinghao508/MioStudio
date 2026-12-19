using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ScreenRecorderLib;

namespace MioStudio.Capture;

// Only native capture runs here. The parent owns the edit session, pointer
// clock and destination file. The two private pipes contain no frame data.
internal sealed record CaptureRequest(int Parent, string Path, string? Display, long Window, uint WindowOwner,
    int Fps, string? Microphone, string? Speakers, Guid Take);

internal static class CaptureWorker
{
    internal const string Switch = "--capture-session";
    internal const string Recording = "recording", Paused = "paused", Finalizing = "finalizing", Done = "done";
    internal const string MicrophoneSaved = "mic-saved", MicrophoneFailure = "mic-error ";

    internal static async Task<int> RunAsync()
    {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;
        using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        var sent = TextWriter.Synchronized(output);
        try
        {
            var request = JsonSerializer.Deserialize<CaptureRequest>(await input.ReadLineAsync() ?? "");
            if (request == null || !Path.IsPathFullyQualified(request.Path) || File.Exists(request.Path) ||
                request.Fps is < 1 or > 120 || !request.Path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid recording request.");
            // A stalled driver must not keep the microphone open
            // after the editor exits, even if Stop/Dispose itself blocks.
            using var parent = Process.GetProcessById(request.Parent);
            parent.Exited += (_, _) => Process.GetCurrentProcess().Kill();
            parent.EnableRaisingEvents = true;
            if (parent.HasExited) return 2;
            var target = request.Display == null ? new CaptureTarget("", (nint)request.Window) :
                CaptureTarget.Enumerate().FirstOrDefault(t => t.DisplayName == request.Display);
            if (target == null || target.OwnerId != request.WindowOwner)
                throw new IOException("The selected recording source is unavailable.");
            using var source = target.CreateSource();
            var options = Options(request, source, target.GetBounds());
            using var recorder = Recorder.CreateRecorder(options);
            using var microphone = request.Microphone == null ? null :
                new MicrophoneRecording(request.Microphone, MicrophoneRecording.Staging(request.Path, request.Take));
            if (microphone != null) await microphone.Ready.WaitAsync(TimeSpan.FromSeconds(8));
            async Task FinishMicrophone()
            {
                if (microphone == null) return;
                microphone.Stop();
                try
                {
                    string? interrupted = await microphone.Encoded.WaitAsync(TimeSpan.FromSeconds(5));
                    sent.WriteLine(MicrophoneSaved);
                    if (interrupted != null) sent.WriteLine(MicrophoneFailure + JsonSerializer.Serialize(interrupted));
                }
                catch (Exception ex)
                {
                    sent.WriteLine(MicrophoneFailure + JsonSerializer.Serialize(ex.GetBaseException().Message));
                }
            }
            Task? audioFlush = null;
            var finished = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            recorder.OnRecordingComplete += (_, _) => finished.TrySetResult(null);
            recorder.OnRecordingFailed += (_, e) => finished.TrySetResult(e.Error ?? "Capture failed.");
            recorder.OnStatusChanged += (_, e) =>
            {
                var status = e.Status switch
                {
                    RecorderStatus.Recording => Recording,
                    RecorderStatus.Paused => Paused,
                    RecorderStatus.Finishing => Finalizing,
                    _ => null
                };
                if (status == null) return;
                microphone?.SetRunning(status == Recording);
                sent.WriteLine(status);
            };
            recorder.Record(request.Path);
            bool stopping = false;
            while (!finished.Task.IsCompleted)
            {
                var next = input.ReadLineAsync();
                if (await Task.WhenAny(finished.Task, next) == finished.Task) break;
                string? command = await next;
                if (command == null) return 2;
                if (stopping) continue;
                switch (command)
                {
                    case "pause" when recorder.Status == RecorderStatus.Recording: recorder.Pause(); break;
                    case "resume" when recorder.Status == RecorderStatus.Paused: recorder.Resume(); break;
                    case "stop":
                        stopping = true;
                        audioFlush = FinishMicrophone();
                        recorder.Stop();
                        break;
                }
            }
            await (audioFlush ?? FinishMicrophone());
            if (await finished.Task is { } reason) throw new IOException(reason);
            sent.WriteLine(Done);
            return 0;
        }
        catch (Exception ex)
        {
            sent.WriteLine("error " + JsonSerializer.Serialize(ex.GetBaseException().Message));
            return 1;
        }
    }

    private static RecorderOptions Options(CaptureRequest request, RecordingSourceBase source, CaptureTarget.Bounds bounds)
    {
        int edge = Math.Min(bounds.Width, bounds.Height);
        if (edge < 2) throw new IOException("The selected capture area is unavailable.");
        var options = RecorderOptions.Default;
        options.SourceOptions.RecordingSources.Add(source);
        options.MouseOptions.IsMousePointerEnabled = false;
        options.MouseOptions.IsMouseClicksDetected = false;
        options.VideoEncoderOptions.Framerate = request.Fps;
        options.VideoEncoderOptions.IsHardwareEncodingEnabled = true;
        options.VideoEncoderOptions.Quality = 82;
        options.VideoEncoderOptions.IsMp4FastStartEnabled = false;
        // Commit independently decodable fragments before device teardown.
        options.VideoEncoderOptions.IsFragmentedMp4Enabled = true;
        options.AudioOptions = RecorderService.ConfigureAudio(request.Speakers);
        return options;
    }
}
