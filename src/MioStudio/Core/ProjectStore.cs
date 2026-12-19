using System.IO.Compression;
using System.Text.Json;

namespace MioStudio.Core;

public static class ProjectStore
{
    internal const int MaxProjectBytes = 32 * 1024 * 1024;
    public const int MaxCursorEdge = 512, MaxLibraryItems = 64, MaxLibraryBytes = 6 * 1024 * 1024;
    internal const int MaxTrackAssets = 512, MaxTrackBytes = 16 * 1024 * 1024, MaxDecodedBytes = 64 * 1024 * 1024;
    public static readonly string Home = AppContext.GetData("MioStudio.Profile") as string ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MioStudio");
    public static readonly string Videos = AppContext.GetData("MioStudio.Videos") as string ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Videos", "MioStudio");
    public static readonly string Recovery = Path.Combine(Home, "recovery.miostudio");
    static readonly string Settings = Path.Combine(Home, "settings.json");
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true, MaxDepth = 16 };
    static readonly JsonSerializerOptions Compact = new(Options) { WriteIndented = false };
    const string TooLarge = "工程数据超过 32 MiB，未覆盖已有文件。Project data exceeds 32 MiB.";
    public static Preferences LoadPreferences()
    {
        try
        {
            using var input = File.OpenRead(Settings);
            var prefs = JsonSerializer.Deserialize<Preferences>(input, Options);
            if (prefs?.Recent is not null)
            {
                prefs.Normalize();
                return prefs;
            }
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return Preferences.ForNewUser();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return new();
    }

    public static void SavePreferences(Preferences prefs) => Atomic(Settings, s => JsonSerializer.Serialize(s, prefs, Options));

    private static IEnumerable<string?> Assets(Project p) =>
        p.Audio.Select(a => a?.Path).Append(p.Source).Append(p.Microphone?.Path).Append(p.Webcam?.Path)
            .Append(p.Webcam?.Replacement?.Path).Append(p.PointerPath).Append(p.Scene?.ImagePath);

    internal static string Destination(Project project, string path)
    {
        var destination = Path.GetFullPath(path);
        foreach (var asset in Assets(project))
            if (!string.IsNullOrEmpty(asset) && string.Equals(Path.GetFullPath(asset), destination,
                    StringComparison.OrdinalIgnoreCase))
                throw new IOException("Cannot overwrite an original asset.");
        return destination;
    }

    public static void Save(string path, Project project)
    {
        var destination = Destination(project, path);
        var folder = Path.GetDirectoryName(destination);
        string Sibling(string file)
        {
            if (string.IsNullOrEmpty(file) || !Path.IsPathFullyQualified(file)) return file!;
            var fullPath = Path.GetFullPath(file);
            return string.Equals(Path.GetDirectoryName(fullPath), folder, StringComparison.OrdinalIgnoreCase)
                ? "./" + Path.GetFileName(fullPath) : fullPath;
        }
        var document = MapFiles(project, Sibling);
        Atomic(destination, stream =>
        {
            JsonSerializer.Serialize(stream, document, Options);
            if (stream.Position <= MaxProjectBytes) return;
            // A near-limit project may still fit without indentation.
            stream.SetLength(0);
            stream.Position = 0;
            JsonSerializer.Serialize(stream, document, Compact);
            if (stream.Position > MaxProjectBytes) throw new InvalidDataException(TooLarge);
        });
    }

    // Only direct siblings use a relative reference. This lets the user move a
    // recording folder intact; ".." and subpaths are never resolved from a project.
    internal static string ResolveAsset(string folder, string file)
    {
        if (!file.StartsWith("./", StringComparison.Ordinal)) return file;
        var name = file[2..];
        if (name is "" or "." or ".." || name != Path.GetFileName(name)) throw new InvalidDataException();
        return Path.Combine(folder, name);
    }

    static Project MapFiles(Project p, Func<string, string> map) => p with
    {
        Source = map(p.Source),
        Microphone = p.Microphone is { } mic ? mic with { Path = map(mic.Path) } : null,
        Webcam = p.Webcam is { } cam ? cam with
        {
            Path = cam.Path is { } original ? map(original) : null,
            Replacement = cam.Replacement is { } media ? media with { Path = map(media.Path) } : null
        } : null,
        PointerPath = p.PointerPath is { } pointer ? map(pointer) : null,
        Scene = p.Scene?.ImagePath is { } image ? p.Scene with { ImagePath = map(image) } : p.Scene!,
        Audio = p.Audio?.Select(a => a == null ? null! : a with { Path = map(a.Path) }).ToArray()!
    };
    public static void SavePointer(string path, PointerTrack track) => Atomic(path, s =>
    {
        using var gzip = new GZipStream(s, CompressionLevel.Fastest, leaveOpen: true);
        JsonSerializer.Serialize(gzip, track);
    });
    public static void Atomic(string path, Action<Stream> write)
    {
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                write(f);
                f.Flush(true);
            }
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    public static bool Local(string? path) => path is { Length: > 3 } && char.IsAsciiLetter(path[0]) &&
        path[1] == ':' && path[2] == '\\' && !path.AsSpan(2).ContainsAny(':', '\0') &&
        new DriveInfo(path[..3]).DriveType is DriveType.Fixed or DriveType.Removable;

    public static Project Load(string path)
    {
        Project p;
        using (var input = File.OpenRead(path))
        {
            if (input.Length > MaxProjectBytes) throw new InvalidDataException(TooLarge);
            p = JsonSerializer.Deserialize<Project>(input, Options) ?? throw new InvalidDataException();
        }
        ProjectValidation.Validate(p);
        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        if (p.Shortcuts.Animation == "elastic") p = p with { Shortcuts = p.Shortcuts with { Animation = "fade" } };
        if (!Enum.IsDefined(p.Camera.Motion)) p = p with { Camera = p.Camera with { Motion = MotionMode.Smooth } };
        p = MapFiles(p, file => ResolveAsset(folder, file));
        foreach (var file in Assets(p).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (file is null) continue;
            if (!Local(file)) throw new InvalidDataException("Local media files only.");
            if (!File.Exists(file)) throw new FileNotFoundException(file);
        }
        if (p.PointerPath is not null)
        {
            using var file = File.OpenRead(p.PointerPath);
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            using var input = new PointerDataStream(gzip, p.SourceDuration);
            var track = JsonSerializer.Deserialize<PointerTrack>(input, Options) ?? throw new InvalidDataException();
            ProjectValidation.Validate(track);
            p = p with { Pointer = track };
        }
        return p;
    }
}
