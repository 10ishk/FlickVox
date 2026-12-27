namespace FlickVox;

public partial class App : System.Windows.Application
{
    private Mutex? _instance;

    protected override void OnStartup(StartupEventArgs e)
    {
        _instance = new Mutex(true, "FlickVox.SingleInstance", out var created);
        if (!created)
        {
            Current.Shutdown();
            return;
        }
        if (e.Args.Contains("--local-preview", StringComparer.OrdinalIgnoreCase) ||
            File.Exists(Path.Combine(AppContext.BaseDirectory, "FlickVox.LocalPreview")))
        {
            Environment.SetEnvironmentVariable("FLICKVOX_DATA_ROOT",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlickVox-LocalPreview"));
        }
        var settings = new Services.SettingsService().Current;
        Infrastructure.ThemeManager.Initialize(settings.Theme, settings.ThemeMode);
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _instance?.Dispose();
        base.OnExit(e);
    }
}
