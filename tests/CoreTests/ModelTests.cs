using System.Net;
using System.Security.Cryptography;
using MioStudio.Core;
using MioStudio.Transcription;

static class ModelTests
{
    // Exercise the actual streaming, validation and cancellation code without
    // opening a connection, allocating model weights or touching a user profile.
    sealed class FakeHost(byte[] body) : HttpMessageHandler
    {
        internal int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri != SpeechModel.Small.Url) throw new Exception("Wrong model URL");
            Requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
        }
    }

    sealed class Updates(Action<double> update) : IProgress<double>
    {
        public void Report(double value) => update(value);
    }

    public static async Task Run(string folder)
    {
        static void Check(bool condition)
        {
            if (!condition) throw new Exception("Speech model check failed");
        }
        Check(ProjectStore.Home == folder);
        var dir = Path.Combine(folder, "Models");
        var small = SpeechModel.Small;
        Check(SpeechModel.FromPath(null) == SpeechModel.Tiny && SpeechModel.Tiny.Size == "74 MiB");
        Check(small.Size == "465 MiB" && small.FilePath == Path.Combine(dir, "ggml-small.bin"));
        Check(SpeechModel.FromPath(small.FilePath.ToUpperInvariant()) == small);
        Check(SpeechModel.FromPath(Path.Combine(folder, "ggml-small.bin")) == null);
        Check(!await small.IsInstalledAsync(default) && !Directory.Exists(dir));

        byte[] content = new byte[300_001];
        new Random(1).NextBytes(content);
        var model = small with { Bytes = content.Length, Sha256 = Convert.ToHexStringLower(SHA256.HashData(content)) };
        var host = new FakeHost(content);
        using var client = new HttpClient(host);
        var values = new List<double>();
        var progress = new Updates(values.Add);
        try
        {
            // Preserve a previous, incomplete file until a verified replacement exists.
            Directory.CreateDirectory(dir);
            File.WriteAllText(model.FilePath, "previous");
            foreach (var bad in new[] { model with { Bytes = content.Length - 1 }, model with { Bytes = content.Length + 1 },
                model with { Sha256 = new string('0', 64) } })
            {
                try { await bad.DownloadAsync(progress, default, client); throw new Exception("Bad model accepted"); }
                catch (InvalidDataException) { }
                Check(File.ReadAllText(model.FilePath) == "previous" && !Directory.EnumerateFiles(dir, "*.part").Any());
            }
            using var cancel = new CancellationTokenSource();
            try
            {
                await model.DownloadAsync(new Updates(_ => cancel.Cancel()), cancel.Token, client);
                throw new Exception("Cancellation ignored");
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            Check(!await model.IsInstalledAsync(default) && !Directory.EnumerateFiles(dir, "*.part").Any());
            values.Clear();
            await model.DownloadAsync(progress, default, client);
            Check(values.Count > 1 && values[^1] == 1 && values.SequenceEqual(values.Order()));
            Check(await model.IsInstalledAsync(default) && File.ReadAllBytes(model.FilePath).SequenceEqual(content));
            await model.DownloadAsync(progress, default, client);
            Check(host.Requests == 5 && !await SpeechModel.Tiny.IsInstalledAsync(default));

            // Equal length and even an unchanged timestamp must not bypass verification.
            var stamp = File.GetLastWriteTimeUtc(model.FilePath);
            var damaged = content.ToArray();
            damaged[^1] ^= 1;
            File.WriteAllBytes(model.FilePath, damaged);
            File.SetLastWriteTimeUtc(model.FilePath, stamp);
            Check(!await model.IsInstalledAsync(default) && host.Requests == 5);
            await model.DownloadAsync(progress, default, client);
            Check(host.Requests == 6 && await model.IsInstalledAsync(default) &&
                File.ReadAllBytes(model.FilePath).SequenceEqual(content) && !Directory.EnumerateFiles(dir, "*.part").Any());
        }
        finally
        {
            File.Delete(model.FilePath);
            Directory.Delete(dir);
        }
    }
}
