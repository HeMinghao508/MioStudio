using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// Built with the Windows .NET Framework compiler. No console and no publish step.
internal static class Launcher
{
    static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string Output = Path.Combine(Root, @".tools\run");
    static readonly string App = Path.Combine(Output, "MioStudio.exe");

    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);

    static bool Activate()
    {
        foreach (var process in Process.GetProcessesByName("MioStudio"))
        using (process)
        {
            try
            {
                if (!string.Equals(process.MainModule.FileName, App, StringComparison.OrdinalIgnoreCase)) continue;
                var window = process.MainWindowHandle;
                if (window == IntPtr.Zero) return true;
                if (IsIconic(window)) ShowWindowAsync(window, 9);
                SetForegroundWindow(window);
                return true;
            }
            catch (InvalidOperationException) { } // Window just closed.
            catch (System.ComponentModel.Win32Exception) { } // Another user's process.
        }
        return false;
    }

    // Compare an inventory so deleted and renamed inputs invalidate the build too.
    static string Inventory()
    {
        var roots = new[] { @"src\MioStudio", @"assets\Tour", @"assets\Sounds", "licenses", @".tools\ffmpeg" };
        var files = roots.SelectMany(folder => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            .Where(f => !f.Contains(@"\bin\") && !f.Contains(@"\obj\") && !f.EndsWith("_wpftmp.csproj"))
            .Concat(new[] { "LICENSE", "THIRD_PARTY.md" }).OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
        var list = new StringBuilder();
        foreach (string file in files)
        {
            var info = new FileInfo(file);
            list.Append(file).Append('|').Append(info.Length).Append('|').AppendLine(info.LastWriteTimeUtc.Ticks.ToString());
        }
        return list.ToString();
    }

    [STAThread]
    static int Main()
    {
        bool first;
        using (var guard = new Mutex(true, @"Local\MioStudio.WorkspaceLauncher", out first))
        try
        {
            if (!first || Activate()) return 0;
            Directory.SetCurrentDirectory(Root);
            string sdk = Path.Combine(Root, @".tools\dotnet");
            if (File.Exists(Path.Combine(sdk, "dotnet.exe")))
            {
                Environment.SetEnvironmentVariable("DOTNET_ROOT_X64", sdk);
                Environment.SetEnvironmentVariable("DOTNET_ROOT", sdk);
            }
            Directory.CreateDirectory(Output);
            string stamp = Path.Combine(Output, ".inputs");
            string inputs = Inventory();
            if (!File.Exists(stamp) || File.ReadAllText(stamp) != inputs ||
                new[] { "MioStudio.exe", "MioStudio.dll", "MioStudio.runtimeconfig.json", @"ffmpeg\ffmpeg.exe",
                    @"ffmpeg\ffprobe.exe", "libSkiaSharp.dll", "ScreenRecorderLib.dll", "TerraFX.Interop.Windows.dll" }
                    .Any(f => !File.Exists(Path.Combine(Output, f))))
            {
                string dotnet = File.Exists(Path.Combine(sdk, "dotnet.exe")) ? Path.Combine(sdk, "dotnet.exe") : "dotnet.exe";
                var command = new ProcessStartInfo(dotnet,
                    @"build src\MioStudio -c Release -o .tools\run --no-self-contained --nologo -v:q -p:RestoreLockedMode=true")
                {
                    WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
                };
                using (var build = Process.Start(command))
                {
                    var errors = build.StandardError.ReadToEndAsync();
                    string output = build.StandardOutput.ReadToEnd();
                    build.WaitForExit();
                    string log = Path.Combine(Output, "build.log");
                    File.WriteAllText(log, output + errors.Result);
                    if (build.ExitCode != 0 || !File.Exists(App)) throw new Exception("构建未完成。请查看 " + log);
                }
                File.WriteAllText(stamp, inputs);
            }
            Process.Start(new ProcessStartInfo(App, "--portable") { UseShellExecute = false, WorkingDirectory = Output });
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "MioStudio 启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}
