using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;

namespace MioStudio.Media;

// A versioned, per-user cache. Neither installation nor validation loads native code.
internal static class RuntimeComponents
{
    private sealed record Member(string Entry, int Bytes, string Sha256)
    {
        public string Name => Path.GetFileName(Entry);
    }

    private sealed record Package(string Name, string Folder, string Url, int Bytes, string Sha256, Member[] Members);
    private const string FF = "ffmpeg-9.1-essentials_build";
    private const string VC = "Contents/VC/Redist/MSVC/14.53/x64/Microsoft.VC145.";
    private const string VcHash = "c8e576595e76c04bbba7ebe3e37a8312ae16ec1280c368a8c0df650ed110366a";

    // Keep these pins aligned with Get-FFmpeg.ps1, Verify-Distribution.ps1 and Get-VCRuntime.ps1.
    private static readonly Package[] Packages =
    [
        new("FFmpeg", "ffmpeg", $"https://www.gyan.dev/ffmpeg/builds/packages/{FF}.zip", 119_467_219,
            "b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd",
            [
                new($"{FF}/bin/ffmpeg.exe", 110_590_976, "ed8f66cb877087a96f5bbb40a2944f0e764f2ad8870d5cb647360d912e62bc07"),
                new($"{FF}/bin/ffprobe.exe", 110_374_912, "df0199f606faa88e9ad192732a7c3987acfb647663534c297772e17730611a08"),
                new($"{FF}/LICENSE", 35_147, "8ceb4b9ee5adedde47b31e975c1d90c73ad27b6b165a1dcd80c7c545eb65b903"),
                new($"{FF}/README.txt", 43_002, "693a04eb542211fceb84169b073578311c0fed751d716ff90806e0818c71e780")
            ]),
        new("Visual C++", "vc",
            $"https://download.visualstudio.microsoft.com/download/pr/445e601d-e571-4267-8470-4d36c88c1105/{VcHash}/Microsoft.VC.14.53.CRT.Redist.X64.base.vsix",
            3_423_868, VcHash,
            [
                new($"{VC}CRT/concrt140.dll", 396_728, "076ae915018379512b49525f8923edf8e387525e96be3d0e6bc5d0ee72228427"),
                new($"{VC}CRT/msvcp140.dll", 682_424, "4dba8c2b637f2da60c84e48af62404afd2744b25157b1b966e678627d5097f01"),
                new($"{VC}CRT/msvcp140_1.dll", 35_776, "171c2f6c23a3937494cf21b0f774b165bc3071ad2cac2686386852b8f16c150e"),
                new($"{VC}CRT/vcruntime140.dll", 176_056, "1d2d871e4333b7f820c06a90b5a59061c285e8ce37f38f1688c535e824f9d62f"),
                new($"{VC}CRT/vcruntime140_1.dll", 44_984, "635bb03b77bf75686a337f78aad38d6f94c74b7bcfc6fb389816e95f9bd97d47"),
                new($"{VC}OpenMP/vcomp140.dll", 213_944, "3d2a3d720538857006dc426ccc59e1454520cbdf091fcefc9a9d394f0ad32a88")
            ])
    ];

    // Both pinned hosts serve their archives directly. Never follow a redirect or forward cookies.
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(60)
    };

    internal static bool IsReady(string root) => Packages.All(p => Valid(root, p, CancellationToken.None));

    private static bool Valid(string root, Package package, CancellationToken token)
    {
        try
        {
            var folder = new DirectoryInfo(Path.Combine(root, package.Folder));
            if (!folder.Exists || IsLink(folder) || IsLink(new DirectoryInfo(root))) return false;
            // Never search for DLLs in a cache containing unverified neighbours.
            foreach (var file in folder.EnumerateFileSystemInfos())
            {
                if (file is not FileInfo || IsLink(file)) return false;
                if (package.Folder == "ffmpeg" && file.Name == "SOURCE.txt") continue;
                if (!package.Members.Any(m => m.Name == file.Name)) return false;
            }
            foreach (var member in package.Members)
            {
                token.ThrowIfCancellationRequested();
                using var input = File.OpenRead(Path.Combine(folder.FullName, member.Name));
                if (input.Length != member.Bytes || Convert.ToHexStringLower(SHA256.HashData(input)) != member.Sha256)
                    return false;
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static bool IsLink(FileSystemInfo info) => (info.Attributes & FileAttributes.ReparsePoint) != 0;

    // Disk reads can complete synchronously. Do not run the verification loop on the dispatcher.
    internal static Task EnsureAsync(string root, IProgress<(string Name, long Bytes, long? Total)>? progress,
        CancellationToken token) => Task.Run(async () =>
    {
        root = Path.GetFullPath(root);
        if (Packages.All(p => Valid(root, p, token))) return;
        token.ThrowIfCancellationRequested();
        if (IsLink(Directory.CreateDirectory(root))) throw new IOException("Invalid runtime cache directory.");
        using var lease = await AcquireAsync(root, token);
        foreach (var package in Packages)
        {
            token.ThrowIfCancellationRequested();
            // Another instance may have completed the installation while we waited.
            if (Valid(root, package, token)) continue;
            await InstallAsync(root, package, progress, token);
        }
    }, token);

    private static async Task<FileStream> AcquireAsync(string root, CancellationToken token)
    {
        string path = Path.Combine(root, ".download.lock");
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try { return File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException e) when ((e.HResult & 0xffff) is 32 or 33)
            {
                await Task.Delay(250, token);
            }
        }
    }

    private static async Task InstallAsync(string root, Package package,
        IProgress<(string Name, long Bytes, long? Total)>? progress, CancellationToken token)
    {
        string id = Guid.NewGuid().ToString("N");
        string staging = Path.Combine(root, "." + id);
        string destination = Path.Combine(root, package.Folder);
        using var archive = new FileStream(staging + ".part", FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.None, 131072, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        await DownloadAsync(package, archive, progress, token);
        token.ThrowIfCancellationRequested();
        if (IsLink(Directory.CreateDirectory(staging))) throw new IOException("Invalid staging directory.");
        try
        {
            archive.Position = 0;
            using var zip = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true);
            foreach (var member in package.Members)
            {
                token.ThrowIfCancellationRequested();
                var entry = zip.GetEntry(member.Entry);
                if (entry?.Length != member.Bytes) throw new InvalidDataException($"Invalid {member.Name}.");
                using var source = entry.Open();
                using var target = new FileStream(Path.Combine(staging, member.Name), FileMode.CreateNew,
                    FileAccess.Write, FileShare.None, 131072, FileOptions.Asynchronous);
                await CopyVerifiedAsync(source, target, member.Name, member.Bytes, member.Sha256, null, token);
            }
            if (package.Folder == "ffmpeg")
                await File.WriteAllTextAsync(Path.Combine(staging, "SOURCE.txt"),
                    $"FFmpeg 9.1 essentials by Gyan Doshi. GPLv3, see LICENSE and README.txt.\n" +
                    $"Upstream source: https://github.com/FFmpeg/FFmpeg/tree/74e4393595\n" +
                    $"Package: {package.Url}\nSHA-256: {package.Sha256}\n", token);
            token.ThrowIfCancellationRequested();
            if (!Directory.Exists(destination)) Directory.Move(staging, destination);
            else
            {
                if (IsLink(new DirectoryInfo(destination))) throw new IOException("Invalid runtime directory.");
                // Swap whole directories, never write through a damaged file or an existing link.
                string old = staging + ".old";
                Directory.Move(destination, old);
                try { Directory.Move(staging, destination); }
                catch
                {
                    Directory.Move(old, destination);
                    throw;
                }
                Clean(old, package);
            }
            progress?.Report((package.Name, package.Bytes, package.Bytes));
        }
        finally { Clean(staging, package); }
    }

    // Do not recursively delete unknown files or directories from an invalid cache.
    private static void Clean(string folder, Package package)
    {
        try
        {
            if (!Directory.Exists(folder) || IsLink(new DirectoryInfo(folder))) return;
            foreach (var member in package.Members) File.Delete(Path.Combine(folder, member.Name));
            if (package.Folder == "ffmpeg") File.Delete(Path.Combine(folder, "SOURCE.txt"));
            Directory.Delete(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static async Task DownloadAsync(Package package, FileStream archive,
        IProgress<(string Name, long Bytes, long? Total)>? progress, CancellationToken token)
    {
        for (int attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            archive.SetLength(0);
            archive.Position = 0;
            progress?.Report((package.Name, 0, package.Bytes));
            try
            {
                using var response = await Client.GetAsync(package.Url, HttpCompletionOption.ResponseHeadersRead, token);
                response.EnsureSuccessStatusCode();
                if (response.StatusCode != HttpStatusCode.OK ||
                    response.Content.Headers.ContentLength is long size && size != package.Bytes)
                    throw new InvalidDataException($"Unexpected {package.Name} package size.");
                using var source = await response.Content.ReadAsStreamAsync(token);
                await CopyVerifiedAsync(source, archive, package.Name, package.Bytes, package.Sha256,
                    bytes => progress?.Report((package.Name, bytes, package.Bytes)), token);
                return;
            }
            catch (Exception e) when (!token.IsCancellationRequested && attempt < 2 && e is
                (OperationCanceledException or HttpIOException or HttpRequestException
                    { StatusCode: null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError }))
            {
                await Task.Delay(TimeSpan.FromSeconds(1 << attempt), token);
            }
            catch (OperationCanceledException e) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException($"{package.Name} download timed out.", e);
            }
        }
    }

    private static async Task CopyVerifiedAsync(Stream input, Stream output, string name, int size, string digest,
        Action<long>? report, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
        byte[] buffer = new byte[131072];
        long total = 0, last = 0;
        while (true)
        {
            idle.CancelAfter(TimeSpan.FromSeconds(90));
            int read = await input.ReadAsync(buffer, idle.Token);
            if (read == 0) break;
            total += read;
            if (total > size) throw new InvalidDataException($"{name} exceeds the size limit.");
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), token);
            if (total < size && total - last >= size / 200)
            {
                last = total;
                report?.Invoke(total);
            }
        }
        if (total != size || Convert.ToHexStringLower(hash.GetHashAndReset()) != digest)
            throw new InvalidDataException($"{name} SHA-256 or size mismatch.");
    }
}
