using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using WinRT.Interop;

namespace RustyStudio;

public sealed partial class SplashWindow : Window
{
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    public SplashWindow()
    {
        InitializeComponent();

        // Apply saved theme before showing
        try
        {
            var settingsPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RustyWeb",
                "studio-settings.json");
            if (File.Exists(settingsPath))
            {
                var settings = JsonSerializer.Deserialize<StudioSettings>(File.ReadAllText(settingsPath));
                RootGrid.RequestedTheme = settings?.Theme?.ToLowerInvariant() switch
                {
                    "dark" => ElementTheme.Dark,
                    "light" => ElementTheme.Light,
                    _ => ElementTheme.Default
                };
            }
        }
        catch { }

        // Borderless, rounded, centered Phone Link style splash window
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(true, false);
            presenter.IsResizable = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
            presenter.IsAlwaysOnTop = true;
        }
        AppWindow.IsShownInSwitchers = false;

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "mica-frame.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
        }

        var hwnd = WindowNative.GetWindowHandle(this);
        var scale = GetDpiForWindow(hwnd) / 96.0;
        if (scale <= 0) scale = 1.0;

        var width = (int)Math.Round(540 * scale);
        var height = (int)Math.Round(310 * scale);
        AppWindow.Resize(new SizeInt32(width, height));

        var displayArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        if (displayArea != null)
        {
            var work = displayArea.WorkArea;
            var x = work.X + (work.Width - width) / 2;
            var y = work.Y + (work.Height - height) / 2;
            AppWindow.Move(new PointInt32(x, y));
        }
    }

    private void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        IntroStoryboard.Begin();
    }
}
