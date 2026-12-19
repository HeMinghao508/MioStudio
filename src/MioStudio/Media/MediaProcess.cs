using System.Diagnostics;
using System.Globalization;
using System.Text;
using SkiaSharp;

namespace MioStudio.Media;

// A separate process owns each codec session. Never use a shell or the user's PATH.
internal sealed class MediaProcess : IDisposable
{
    private readonly Process _process;
    private readonly Task<string> _error;
    private readonly CancellationTokenRegistration _registration;
    private readonly VideoPipe? _video;
    private readonly bool _write;
    private int _disposed;

    public Stream Output => _video?.Channel ?? _process.StandardOutput.BaseStream;
    public Stream Input => _video?.Channel ?? _process.StandardInput.BaseStream;
    public static string Number(double value) => value.ToString("0.########", CultureInfo.InvariantCulture);

    public MediaProcess(IEnumerable<string> args, CancellationToken token, bool probe = false, bool write = false)
        : this(args, probe, write, null, token) { }

    private MediaProcess(IEnumerable<string> args, bool probe, bool write, VideoPipe? video, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        _write = write;
        _video = video;
        var executable = Path.Combine(AppContext.BaseDirectory, "ffmpeg", probe ? "ffprobe.exe" : "ffmpeg.exe");
        var info = new ProcessStartInfo(executable)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
            RedirectStandardOutput = !write && video == null,
            RedirectStandardInput = write && video == null
        };
        info.ArgumentList.Add("-v");
        info.ArgumentList.Add("error");
        if (!probe) info.ArgumentList.Add("-nostdin");
        foreach (var arg in args) info.ArgumentList.Add(arg);
        _process = Process.Start(info) ?? throw new IOException("Could not start " + executable);
        _error = DrainAsync(_process.StandardError);
        _registration = token.Register(Abort);
    }

    // Decoder cancellation belongs to the current request only. Encoder
    // cancellation, in contrast, covers the entire lifetime of the export.
    internal static MediaProcess OpenVideo(IEnumerable<string> args, int frameBytes,
        CancellationToken token, bool write = false)
    {
        token.ThrowIfCancellationRequested();
        string[] options = args.ToArray();
        int index = Array.IndexOf(options, write ? "pipe:0" : "pipe:1");
        if (index < 0) throw new ArgumentException("Missing raw video pipe", nameof(args));
        var lifetime = write ? token : CancellationToken.None;
        if (VideoPipe.TryCreate(frameBytes, write) is { } pipe)
        {
            MediaProcess? process = null;
            bool connected = false;
            try
            {
                string[] named = (string[])options.Clone();
                named[index] = pipe.Path;
                process = new MediaProcess(named, false, write, pipe, lifetime);
                connected = pipe.Connect(process._process, token);
                if (connected) return process;
            }
            finally
            {
                if (!connected)
                {
                    process?.Dispose();
                    pipe.Dispose();
                }
            }
        }
        token.ThrowIfCancellationRequested();
        return new MediaProcess(options, lifetime, write: write);
    }

    internal int ReadVideoFrame(SKBitmap frame)
    {
        var span = frame.GetPixelSpan();
        return _video != null ? _video.Read(frame) : Output.ReadAtLeast(span, span.Length, false);
    }

    internal void WriteVideoFrame(SKBitmap frame)
    {
        if (_video != null) _video.Write(frame);
        else Input.Write(frame.GetPixelSpan());
    }

    // Drain even malformed media's repeated diagnostics, retaining a bounded tail.
    private static async Task<string> DrainAsync(StreamReader reader)
    {
        var tail = new StringBuilder();
        var buffer = new char[2048];
        try
        {
            while (await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false) is var n && n > 0)
            {
                tail.Append(buffer, 0, n);
                if (tail.Length > 4096) tail.Remove(0, tail.Length - 4096);
            }
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        return tail.ToString().Trim();
    }

    internal void Abort()
    {
        try { if (!_process.HasExited) _process.Kill(); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    public void Finish(CancellationToken token)
    {
        if (_write) Input.Close();
        _process.WaitForExit();
        token.ThrowIfCancellationRequested();
        var error = _error.GetAwaiter().GetResult();
        if (_process.ExitCode != 0)
            throw new InvalidDataException(error.Length == 0 ? $"FFmpeg exited with code {_process.ExitCode}" : error);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _registration.Dispose();
        Abort();
        try
        {
            // Process.Close does not own a redirected stream once a caller has
            // obtained it. Release pipe handles here, including failed seeks.
            if (_video != null) _video.Dispose();
            else if (_write) Input.Dispose();
            else _process.StandardOutput.Dispose();
            if (_write) _process.WaitForExit(1500);
            _process.StandardError.Dispose();
        }
        finally { _process.Dispose(); }
    }
}
