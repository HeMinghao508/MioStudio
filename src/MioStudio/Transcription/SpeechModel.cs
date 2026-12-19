using System.Net.Http;
using System.Security.Cryptography;
using MioStudio.Core;

namespace MioStudio.Transcription;

// Model weights live only in the user's profile. Opening the picker never contacts the host.
internal sealed record SpeechModel(string Name, Uri Url, long Bytes, string Sha256)
{
    private static readonly HttpClient Client = new();
    internal static readonly SpeechModel Silero = new("Silero VAD",
        new("https://raw.githubusercontent.com/snakers4/silero-vad/63d4a2a7bfce8cd9bb39ed8fa0afcb5236d73e01/src/silero_vad/data/silero_vad_16k_op15.onnx"),
        1_250_932, "59892301a48e373121ff29ef512598b4e5ff7ebba1a461e05d490fb3c21b354b");
    internal static readonly SpeechModel Tiny = new("Tiny",
        new("https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/ggml-tiny.bin"),
        77_691_713, "be07e048e1e599ad46341c8d2a135645097a538221678b7acdd1b1919c6e1b21");
    internal static readonly SpeechModel Small = new("Small",
        new("https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/ggml-small.bin"),
        487_601_967, "1be3a9b2063867b937e64e2ec7483364a79917e157fa98c5d94b5c1fffea987b");

    internal string FilePath => Path.Combine(ProjectStore.Home, "Models", Path.GetFileName(Url.AbsolutePath));
    internal string Size => Bytes < 10 * 1048576 ? $"{Bytes / 1048576d:0.0} MiB" : $"{Bytes / 1048576d:0} MiB";

    // Size alone cannot distinguish a valid model from a damaged copy.
    // Even a fully cached file can complete reads synchronously, so keep
    // the entire verification off the UI thread.
    internal Task<bool> IsInstalledAsync(CancellationToken token) => Task.Run(async () =>
    {
        try
        {
            await using var file = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (file.Length != Bytes) return false;
            var hash = await SHA256.HashDataAsync(file, token).ConfigureAwait(false);
            return Convert.ToHexStringLower(hash) == Sha256;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }, token);

    internal static SpeechModel? FromPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || Tiny.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase)) return Tiny;
        return Small.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase) ? Small : null;
    }

    // Stream into a sibling file and publish only after verification. Bound idle time
    // instead of total time so a slow but working connection can finish Small.
    internal async Task DownloadAsync(IProgress<double> progress, CancellationToken token, HttpClient? client = null)
    {
        token.ThrowIfCancellationRequested();
        if (await IsInstalledAsync(token).ConfigureAwait(false)) return;
        string path = FilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string partial = $"{path}.{Guid.NewGuid():N}.part";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        var idle = TimeSpan.FromMinutes(2);
        timeout.CancelAfter(idle);
        try
        {
            using var input = await (client ?? Client).GetStreamAsync(Url, timeout.Token).ConfigureAwait(false);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[128 * 1024];
            long total = 0, percent = 0;
            await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                buffer.Length, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                int count;
                while ((count = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false)) > 0)
                {
                    timeout.CancelAfter(idle);
                    total += count;
                    if (total > Bytes) throw new InvalidDataException($"Unexpected {Name} model size.");
                    hash.AppendData(buffer, 0, count);
                    await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token).ConfigureAwait(false);
                    long next = 99 * total / Bytes;
                    if (next > percent)
                    {
                        percent = next;
                        progress.Report(percent / 100d);
                    }
                }
            }
            if (total != Bytes || Convert.ToHexStringLower(hash.GetHashAndReset()) != Sha256)
                throw new InvalidDataException($"{Name} model verification failed.");
            token.ThrowIfCancellationRequested();
            File.Move(partial, path, overwrite: true);
            progress.Report(1);
        }
        catch (OperationCanceledException e) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException($"{Name} model download timed out.", e);
        }
        finally { File.Delete(partial); }
    }
}
