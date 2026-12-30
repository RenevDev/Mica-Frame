using Microsoft.UI.Xaml;

namespace RustyStudio;

public partial class App : Application
{
    private Window? _window;
    private SplashWindow? _splashWindow;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            try
            {
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "RustyWeb");
                Directory.CreateDirectory(dir);
                File.WriteAllText(
                    Path.Combine(dir, "studio-crash.log"),
                    e.Exception?.ToString() ?? e.Message);
            }
            catch { }
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RustyWeb");
            Directory.CreateDirectory(dir);
            if (!string.IsNullOrEmpty(Environment.ProcessPath))
            {
                File.WriteAllText(Path.Combine(dir, "studio-path.txt"), Environment.ProcessPath);
            }
        }
        catch { }

        var cmdArgs = Environment.GetCommandLineArgs();
        var flagIdx = Array.IndexOf(cmdArgs, "--app-settings");
        if (flagIdx >= 0 && flagIdx + 1 < cmdArgs.Length)
        {
            var slug = cmdArgs[flagIdx + 1];
            var appName = flagIdx + 2 < cmdArgs.Length ? cmdArgs[flagIdx + 2] : slug;
            _window = new AppSettingsWindow(slug, appName);
            _window.Activate();
        }
        else
        {
            _splashWindow = new SplashWindow();
            _splashWindow.Activate();
            LaunchMainAfterSplashAsync();
        }
    }

    private async void LaunchMainAfterSplashAsync()
    {
        await Task.Delay(1500);
        _window = new MainWindow();
        await Task.Delay(500);
        _window.Activate();
        _splashWindow?.Close();
        _splashWindow = null;
    }
}
