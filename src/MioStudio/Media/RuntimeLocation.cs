using System.Runtime.InteropServices;

namespace MioStudio.Media;

internal static class RuntimeLocation
{
    // The main app and its capture subprocess derive this from the same marker.
    // Do not accept media executables or native search paths from project data.
    internal static string Root { get; } = Path.Combine(
        File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.flag"))
            ? Path.Combine(AppContext.BaseDirectory, "UserData")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MioStudio"),
        "Components", "ffmpeg-9.1-vc-14.53.37101");

#if MIO_FIRST_RUN
    internal static string Codecs => Path.Combine(Root, "ffmpeg");
#else
    internal static string Codecs => Path.Combine(AppContext.BaseDirectory, "ffmpeg");
#endif

    internal static bool TryActivateWorker()
    {
        try
        {
            if (!RuntimeComponents.IsReady(Root)) return false;
            Activate();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DllNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    // Keep one process-lifetime reference to each verified dependency. The
    // managed/native capture library and its background threads can outlive a window.
    internal static void Activate()
    {
        foreach (var file in new[] { "vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll",
                     "msvcp140_1.dll", "concrt140.dll", "vcomp140.dll" })
            NativeLibrary.Load(Path.Combine(Root, "vc", file));
    }
}
