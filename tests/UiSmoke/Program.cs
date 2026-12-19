using System.Windows;
using MioStudio.UI;

sealed class Check : Application
{
    static readonly string Folder = Path.GetFullPath(
        $"artifacts/qa/{typeof(StudioWindow).Assembly.GetName().Version!.ToString(3)}");

    [STAThread]
    static int Main(string[] args)
    {
        Directory.CreateDirectory(Folder);
        var profile = Path.Combine(Folder, "profile-" + Guid.NewGuid().ToString("N"));
        AppContext.SetData("MioStudio.Profile", profile);
        AppContext.SetData("MioStudio.Videos", Path.Combine(profile, "Videos"));
        // This check exercises the shipping sample without opening a desktop
        // window or preparing any of the synthetic editor fixtures.
        if (args is ["--sample-project"])
        {
            UiScenarios.CheckSampleProjectAsync().GetAwaiter().GetResult();
            return 0;
        }
        if (!args.Any(a => a is "--preview" or "--preview-4k" or "--endpoint-ids"))
            TourFixture.Ensure();
        if (args.Contains("--legacy-profile"))
        {
            Directory.CreateDirectory(profile);
            File.WriteAllText(Path.Combine(profile, "settings.json"), """{"Motion":2}""");
        }
        var app = new Check();
        app.Resources = new ResourceDictionary
        {
            Source = new Uri("/MioStudio;component/UI/Theme.xaml", UriKind.Relative)
        };
        return app.Run();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        try
        {
            Kit.SetTheme();
            if (e.Args.Contains("--preview") || e.Args.Contains("--preview-4k"))
                await PreviewChecks.Run(e.Args.Contains("--preview-4k"));
            else if (e.Args.Contains("--endpoint-ids"))
                await Task.Run(RecordingHome.CheckEndpointIds);
            else
            {
                var home = e.Args.Contains("--home") ? new RecordingHome() : null;
                var window = home?.Create() ?? new StudioWindow();
                window.ShowActivated = window.ShowInTaskbar = false;
                window.Opacity = 0;
                window.Show();
                await new UiScenarios(window, Folder).ExecuteAsync(e.Args, home);
                // The annotation scenario closes its own window to verify persisted tool settings.
                if (window.IsVisible) window.Close();
            }
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            Environment.Exit(1);
        }
    }
}

