using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using MioStudio.Core;
using MioStudio.UI;
using static MioStudio.UI.Kit;

namespace MioStudio;

public partial class App : Application
{
    Mutex? mutex;
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        if (args is [Capture.CaptureWorker.Switch])
        {
            // This instance has no window, profile or single-instance mutex.
#if MIO_FIRST_RUN
            // The recorder is a fresh process. Never prompt or download inside it.
            if (!Media.RuntimeLocation.TryActivateWorker()) { Shutdown(2); return; }
#endif
            Shutdown(Task.Run(Capture.CaptureWorker.RunAsync).GetAwaiter().GetResult());
            return;
        }
        string instance = "com.miostudio.app";
        bool portableSwitch = args.Length > 0 && args[0].Equals("--portable", StringComparison.OrdinalIgnoreCase);
        bool portablePackage = File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.flag"));
        if (portableSwitch || portablePackage)
        {
            // One writer per profile. Running a local build alongside an installed
            // version must not replace its recovery file or preferences.
            var profile = Path.Combine(AppContext.BaseDirectory, "UserData");
            try { Directory.CreateDirectory(profile); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(ex.Message, "MioStudio"); Shutdown(1); return;
            }
            AppContext.SetData("MioStudio.Profile", profile);
            // Keep the development launcher's existing recording location.
            if (portablePackage) AppContext.SetData("MioStudio.Videos", Path.Combine(profile, "Videos"));
            instance += "." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(profile.ToUpperInvariant())))[..16];
            if (portableSwitch) args = args[1..];
        }
        int result = SetCurrentProcessExplicitAppUserModelID(instance);
        LogShellFailure(result);
        mutex = new Mutex(true, @"Local\" + instance, out bool first);
        if (!first)
        {
            MessageBox.Show(L("MioStudio 正在运行，请从主窗口打开文件。", "MioStudio is running. Open your file in the main window."), "MioStudio");
            Shutdown();
            return;
        }
        DispatcherUnhandledException += (_, args) =>
        {
            Log(args.Exception);
            if (MainWindow is StudioWindow window && window.IsVisible)
            {
                args.Handled = true;
                window.Error(args.Exception);
            }
        };
        SetTheme();
#if MIO_FIRST_RUN
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        StartWithComponents(args);
#else
        ShowStudio(args);
#endif
    }

#if MIO_FIRST_RUN
    async void StartWithComponents(string[] args)
    {
        try
        {
            if (!await ComponentSetup.PrepareAsync()) { Shutdown(1); return; }
            ShowStudio(args);
        }
        catch (Exception ex)
        {
            Log(ex);
            MessageBox.Show(ex.Message, "MioStudio", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }
#endif

    void ShowStudio(string[] args)
    {
        var studio = new StudioWindow();
        MainWindow = studio;
        ShutdownMode = ShutdownMode.OnLastWindowClose;
        studio.Show();
        if (args.Length == 1 && File.Exists(args[0])) _ = studio.OpenAsync(args[0]);
    }
    protected override void OnExit(ExitEventArgs e)
    {
        mutex?.Dispose();
        base.OnExit(e);
    }
    // Desktop composition and taskbar hints are optional. Record a native
    // failure without making the editor unavailable on a restricted desktop.
    internal static void LogShellFailure(int result)
    {
        if (result < 0 && Marshal.GetExceptionForHR(result, -1) is { } error) Log(error);
    }

    internal static void Log(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(ProjectStore.Home);
            var file = Path.Combine(ProjectStore.Home, "errors.log");
            if (File.Exists(file) && new FileInfo(file).Length > 500_000) File.Delete(file);
            File.AppendAllText(file, $"{DateTime.Now:O} {ex}\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
