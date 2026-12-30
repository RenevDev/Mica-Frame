using System.Text.Json;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace RustyStudio;

public sealed partial class AppSettingsWindow : Window
{
    private readonly string _displayName;
    private readonly string _stateDir;
    private readonly string _statePath;
    private readonly string _ipcPath;
    private double _zoom = 1.0;
    private bool _loading;

    public AppSettingsWindow(string appSlug, string appName)
    {
        InitializeComponent();

        var rootDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RustyWeb");
        _stateDir = Path.Combine(rootDir, "State");
        Directory.CreateDirectory(_stateDir);
        _statePath = Path.Combine(_stateDir, $"{appSlug}.json");
        _ipcPath = Path.Combine(_stateDir, $"{appSlug}.ipc.json");

        try
        {
            var studioSettingsPath = Path.Combine(rootDir, "studio-settings.json");
            if (File.Exists(studioSettingsPath))
            {
                var settings = JsonSerializer.Deserialize<StudioSettings>(File.ReadAllText(studioSettingsPath));
                if (!string.IsNullOrWhiteSpace(settings?.Language))
                {
                    L10n.CurrentLanguage = settings.Language;
                }
            }
        }
        catch { }

        _displayName = string.IsNullOrWhiteSpace(appName) ? appSlug : appName;

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.Resize(new SizeInt32(720, 500));

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "mica-frame.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
        }

        ApplyLanguage();
        LoadCurrentState();
        SettingsNav.SelectedItem = NavAppearance;
        ShowPage("appearance");
    }

    private void ApplyLanguage()
    {
        Title = $"{_displayName} {L10n.T("Instellingen", "Settings")}";
        WindowTitleText.Text = Title;
        NavAppearance.Content = L10n.T("Weergave", "Appearance");
        NavStorage.Content = L10n.T("Opslag", "Storage");
        NavAbout.Content = L10n.T("Over", "About");
        AppearanceTitleText.Text = L10n.T("Weergave", "Appearance");
        ThemeRowTitle.Text = L10n.T("App-thema", "App theme");
        ThemeRowDesc.Text = L10n.T(
            "Kies of deze app je systeemthema volgt of altijd licht of donker is.",
            "Choose whether this app follows your system theme or stays light or dark.");
        ThemeOptSystem.Content = L10n.T("Systeem", "System");
        ThemeOptDark.Content = L10n.T("Donker", "Dark");
        ThemeOptLight.Content = L10n.T("Licht", "Light");
        ZoomRowTitle.Text = L10n.T("Zoomniveau", "Zoom level");
        ZoomRowDesc.Text = L10n.T(
            "Wordt automatisch onthouden voor deze app.",
            "Automatically remembered for this app.");
        ZoomResetBtn.Content = "Reset";
        StorageTitleText.Text = L10n.T("Opslag", "Storage");
        ClearRowTitle.Text = L10n.T("Cache & cookies wissen", "Clear cache & cookies");
        StorageStatusText.Text = L10n.T(
            "Ruimt tijdelijke bestanden en sessiegegevens van deze app op.",
            "Clears temporary files and session data for this app.");
        ClearDataBtn.Content = L10n.T("Wissen", "Clear");
        AboutTitleText.Text = L10n.T("Over", "About");
    }

    private void LoadCurrentState()
    {
        _loading = true;
        try
        {
            var theme = "system";
            if (File.Exists(_statePath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(_statePath));
                if (doc.RootElement.TryGetProperty("theme", out var t) && t.ValueKind == JsonValueKind.String)
                {
                    theme = t.GetString() ?? "system";
                }
                if (doc.RootElement.TryGetProperty("zoom", out var z) && z.TryGetDouble(out var zv) && zv >= 0.5 && zv <= 2.0)
                {
                    _zoom = Math.Round(zv * 10.0) / 10.0;
                }
            }

            AppThemeCombo.SelectedIndex = theme switch
            {
                "dark" => 1,
                "light" => 2,
                _ => 0,
            };
            ApplyWindowTheme(theme);
            AppZoomText.Text = $"{Math.Round(_zoom * 100)}%";
        }
        catch { }
        finally
        {
            _loading = false;
        }
    }

    private void ApplyWindowTheme(string theme)
    {
        if (Content is not FrameworkElement root) return;
        root.RequestedTheme = theme switch
        {
            "dark" => ElementTheme.Dark,
            "light" => ElementTheme.Light,
            _ => ElementTheme.Default,
        };
    }

    private void SendIpc(object payload)
    {
        try
        {
            var tmp = _ipcPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(payload));
            File.Move(tmp, _ipcPath, overwrite: true);
        }
        catch { }
    }

    private void SettingsNav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem item && item.Tag is string page)
        {
            ShowPage(page);
        }
    }

    private void ShowPage(string page)
    {
        PageAppearance.Visibility = page == "appearance" ? Visibility.Visible : Visibility.Collapsed;
        PageStorage.Visibility = page == "storage" ? Visibility.Visible : Visibility.Collapsed;
        PageAbout.Visibility = page == "about" ? Visibility.Visible : Visibility.Collapsed;

        var accentFg = Application.Current.Resources.TryGetValue("AccentTextFillColorPrimaryBrush", out var b) && b is Brush br
            ? br
            : new SolidColorBrush(Colors.CornflowerBlue);

        void UpdateIcon(FontIcon icon, string key)
        {
            if (page == key) icon.Foreground = accentFg;
            else icon.ClearValue(FontIcon.ForegroundProperty);
        }

        UpdateIcon(IconAppearance, "appearance");
        UpdateIcon(IconStorage, "storage");
        UpdateIcon(IconAbout, "about");
    }

    private void AppThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || AppThemeCombo.SelectedItem is not ComboBoxItem item) return;
        var theme = item.Tag as string ?? "system";
        ApplyWindowTheme(theme);
        SendIpc(new { cmd = "set_theme", theme });
    }

    private void UpdateZoom(double next)
    {
        _zoom = Math.Clamp(Math.Round(next * 10.0) / 10.0, 0.5, 2.0);
        AppZoomText.Text = $"{Math.Round(_zoom * 100)}%";
        SendIpc(new { cmd = "set_zoom", zoom = _zoom });
    }

    private void ZoomOut_Click(object sender, RoutedEventArgs e) => UpdateZoom(_zoom - 0.1);
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => UpdateZoom(_zoom + 0.1);
    private void ZoomReset_Click(object sender, RoutedEventArgs e) => UpdateZoom(1.0);

    private void ClearData_Click(object sender, RoutedEventArgs e)
    {
        SendIpc(new { cmd = "clear_browsing_data" });
        StorageStatusText.Text = L10n.T(
            "Opslag is opgeschoond. Herlaad de app indien nodig.",
            "Storage cleared. Reload the app if needed.");
    }
}
