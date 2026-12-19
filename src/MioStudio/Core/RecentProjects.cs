using System.Globalization;

namespace MioStudio.Core;

internal static class RecentProjects
{
    private const int Limit = 12;
    private const string Stamp = "yyyyMMdd-HHmmss";
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    public static string NewRecording(string folder, DateTime now)
    {
        var stem = Path.Combine(folder, now.ToString(Stamp, CultureInfo.InvariantCulture));
        for (int i = 1; ; i++)
        {
            var candidate = i == 1 ? stem : $"{stem}-{i}";
            if (!File.Exists(candidate + ".mp4") && !File.Exists(candidate + ".miostudio") &&
                !File.Exists(candidate + ".miopointer") && !File.Exists(candidate + ".camera.mp4") &&
                !File.Exists(candidate + ".mic.flac"))
                return candidate + ".mp4";
        }
    }

    public static string Title(string path)
    {
        var stem = Path.GetFileNameWithoutExtension(path);
        var suffix = "";
        var date = stem;
        if (stem.Length > 16 && stem[15] == '-' && int.TryParse(stem.AsSpan(16), out int index) && index > 1)
        {
            suffix = $" ({index})";
            date = stem[..15];
        }
        if (!DateTime.TryParseExact(date, [Stamp, "'Mio 'yyyy-MM-dd HH-mm-ss-fff"],
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return stem;
        return time.ToString(time.Year == DateTime.Now.Year ? "MM-dd HH:mm:ss" : "yy-MM-dd HH:mm:ss",
            CultureInfo.InvariantCulture) + suffix;
    }

    public static void Normalize(Preferences prefs)
    {
        static string[] Clean(string[]? paths, int limit) => (paths ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p) && !p.Contains('\0'))
            .Distinct(Paths).Take(limit).ToArray();
        prefs.Pinned = Clean(prefs.Pinned, int.MaxValue);
        prefs.Recent = Clean(prefs.Recent, Limit);
    }

    public static IEnumerable<string> Entries(Preferences prefs) => prefs.Pinned.Concat(prefs.Recent).Distinct(Paths);

    public static void Remember(Preferences prefs, string path) =>
        prefs.Recent = prefs.Recent.Prepend(path).Distinct(Paths).Take(Limit).ToArray();

    public static void Pin(Preferences prefs, string path, bool pin)
    {
        if (!pin) Remember(prefs, path);
        prefs.Pinned = pin ? prefs.Pinned.Prepend(path).Distinct(Paths).ToArray()
            : prefs.Pinned.Where(item => !Paths.Equals(item, path)).ToArray();
    }

    public static void Replace(Preferences prefs, string path, string? replacement)
    {
        string[] Update(string[] items) => items.Select(p => Paths.Equals(path, p) ? replacement : p)
            .OfType<string>().Distinct(Paths).ToArray();
        prefs.Pinned = Update(prefs.Pinned);
        prefs.Recent = Update(prefs.Recent);
    }

    public static string Rename(Preferences prefs, string path, string name)
    {
        if (!path.EndsWith(".miostudio", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.TrimEnd().EndsWith('.')) throw new ArgumentException("Invalid project name.", nameof(name));
        var next = Path.Combine(Path.GetDirectoryName(path)!, name.Trim() + ".miostudio");
        if (next != path) File.Move(path, next);
        Replace(prefs, path, next);
        return next;
    }
}
