using System.Diagnostics;
using System.Net.Http;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.UI;
using WinRT.Interop;

namespace RustyStudio;

public sealed partial class MainWindow : Window
{
    private static readonly HttpClient Http = new();

    private static readonly (string Label, string Value)[] UserAgentPresets =
    {
        ("Standaard", ""),
        ("Chrome (Windows)", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36"),
        ("Chrome (macOS)", "Mozilla/5.0 (Macintosh; Intel Mac OS X 14_7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36"),
        ("Firefox (Windows)", "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:133.0) Gecko/20100101 Firefox/133.0"),
        ("Safari (macOS)", "Mozilla/5.0 (Macintosh; Intel Mac OS X 14_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Safari/605.1.15"),
        ("Mobiel (Android)", "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36"),
    };

    private static readonly string SettingsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RustyWeb");
    private static readonly string SettingsPath = Path.Combine(SettingsDir, "studio-settings.json");
    private static readonly string CustomStoreDir = Path.Combine(SettingsDir, "custom-store");
    private static readonly string CustomStoreIconsDir = Path.Combine(CustomStoreDir, "_icons");

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint lpPoint);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern uint GetPixel(IntPtr hdc, int x, int y);

    private const int VkLbutton = 0x01;
    private const int VkRbutton = 0x02;
    private const int VkEscape = 0x1B;

    private StudioSettings _settings = new();
    private List<PatchConfig> _patches = new();
    private List<InstalledAppItem> _installedApps = new();
    private List<StoreItem> _customStoreItems = new();
    private List<StoreItem> _remoteStoreItems = new();
    private readonly List<string> _githubRepos = new();
    private string _activeCategory = "All";
    private string _workspaceMode = "store";
    private string _currentPage = "apps";
    private string _selectedUserAgent = "";
    private string? _selectedIconUrl;
    private string? _storeIconUrl;
    private string? _customIconPath;
    private string? _cachedRenderedIconDataUrl;
    private Color? _iconBgColor;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _eyedropperTimer;
    private DateTime _eyedropperStartedAt;
    private Action<Color>? _eyedropperPreview;
    private Action<Color>? _eyedropperCommit;
    private Action? _eyedropperCancel;
    private bool _eyedropperActive;
    private bool _loadingSettings;
    private bool _uiReady;
    private StoreItem? _activeDetailItem;
    private StoreItem? _noticeStoreMatch;
    private string _darkCaptionColor = "#111114";
    private string _lightCaptionColor = "#FFFFFF";
    private Color _storeAccentColor = Color.FromArgb(255, 58, 74, 110);
    private bool _updatingStoreColorPickers;
    private Border? _storePreviewTopArea;
    private AppUpdateInfo? _pendingUpdate;

    private readonly Microsoft.UI.Xaml.Shapes.Path _storeHandleBackPath;
    private readonly Microsoft.UI.Xaml.Shapes.Path _storeBagPath;
    private readonly Microsoft.UI.Xaml.Shapes.Path _storeHandleFrontPath;
    private readonly FontIcon _builderModeIcon;
    private readonly PathIcon _homeOutlineIcon;
    private readonly PathIcon _appsOutlineIcon;
    private readonly PathIcon _libraryOutlineIcon;
    private readonly PathIcon _buildGeneralOutlineIcon;
    private readonly PathIcon _buildIconOutlineIcon;
    private readonly PathIcon _buildPatchesOutlineIcon;
    private readonly PathIcon _buildStoreOutlineIcon;

    private const string HomeOutlineData =
        "F0 M8,1.5 L1.5,6.8 V14 A0.8,0.8 0 0 0 2.3,14.8 H6.2 V10.2 H9.8 V14.8 H13.7 A0.8,0.8 0 0 0 14.5,14 V6.8 L8,1.5 Z M8,3.1 L13.3,7.4 V13.6 H11 V9 H5 V13.6 H2.7 V7.4 L8,3.1 Z";

    private const string AppsOutlineData =
        "F0 M2.5,1 H5.5 A1.5,1.5 0 0 1 7,2.5 V5.5 A1.5,1.5 0 0 1 5.5,7 H2.5 A1.5,1.5 0 0 1 1,5.5 V2.5 A1.5,1.5 0 0 1 2.5,1 Z M2.7,2.2 A0.5,0.5 0 0 0 2.2,2.7 V5.3 A0.5,0.5 0 0 0 2.7,5.8 H5.3 A0.5,0.5 0 0 0 5.8,5.3 V2.7 A0.5,0.5 0 0 0 5.3,2.2 Z M10.5,1 H13.5 A1.5,1.5 0 0 1 15,2.5 V5.5 A1.5,1.5 0 0 1 13.5,7 H10.5 A1.5,1.5 0 0 1 9,5.5 V2.5 A1.5,1.5 0 0 1 10.5,1 Z M10.7,2.2 A0.5,0.5 0 0 0 10.2,2.7 V5.3 A0.5,0.5 0 0 0 10.7,5.8 H13.3 A0.5,0.5 0 0 0 13.8,5.3 V2.7 A0.5,0.5 0 0 0 13.3,2.2 Z M2.5,9 H5.5 A1.5,1.5 0 0 1 7,10.5 V13.5 A1.5,1.5 0 0 1 5.5,15 H2.5 A1.5,1.5 0 0 1 1,13.5 V10.5 A1.5,1.5 0 0 1 2.5,9 Z M2.7,10.2 A0.5,0.5 0 0 0 2.2,10.7 V13.3 A0.5,0.5 0 0 0 2.7,13.8 H5.3 A0.5,0.5 0 0 0 5.8,13.3 V10.7 A0.5,0.5 0 0 0 5.3,10.2 Z M10.5,9 H13.5 A1.5,1.5 0 0 1 15,10.5 V13.5 A1.5,1.5 0 0 1 13.5,15 H10.5 A1.5,1.5 0 0 1 9,13.5 V10.5 A1.5,1.5 0 0 1 10.5,9 Z M10.7,10.2 A0.5,0.5 0 0 0 10.2,10.7 V13.3 A0.5,0.5 0 0 0 10.7,13.8 H13.3 A0.5,0.5 0 0 0 13.8,13.3 V10.7 A0.5,0.5 0 0 0 13.3,10.2 Z";

    private const string LibraryOutlineData =
        "F0 M1.5,1.5 H3.9 A0.5,0.5 0 0 1 4.4,2 V14 A0.5,0.5 0 0 1 3.9,14.5 H1.5 A0.5,0.5 0 0 1 1,14 V2 A0.5,0.5 0 0 1 1.5,1.5 Z M2.1,2.6 V13.4 H3.3 V2.6 Z M5.9,1.5 H8.3 A0.5,0.5 0 0 1 8.8,2 V14 A0.5,0.5 0 0 1 8.3,14.5 H5.9 A0.5,0.5 0 0 1 5.4,14 V2 A0.5,0.5 0 0 1 5.9,1.5 Z M6.5,2.6 V13.4 H7.7 V2.6 Z M9.6,2.3 L12.9,1.5 L15.2,13.7 L11.9,14.5 Z M10.9,3.2 L12.8,13.1 L13.9,12.8 L12.0,2.9 Z";

    private const string BuildGeneralOutlineData =
        "F0 M2.5,2 H13.5 A1.5,1.5 0 0 1 15,3.5 V12.5 A1.5,1.5 0 0 1 13.5,14 H2.5 A1.5,1.5 0 0 1 1,12.5 V3.5 A1.5,1.5 0 0 1 2.5,2 Z M2.7,3.2 A0.5,0.5 0 0 0 2.2,3.7 V12.3 A0.5,0.5 0 0 0 2.7,12.8 H13.3 A0.5,0.5 0 0 0 13.8,12.3 V3.7 A0.5,0.5 0 0 0 13.3,3.2 Z M4,6 H12 V7.2 H4 Z M4,9 H9.5 V10.2 H4 Z";

    private const string BuildIconOutlineData =
        "F0 M2.5,2 H13.5 A1.5,1.5 0 0 1 15,3.5 V12.5 A1.5,1.5 0 0 1 13.5,14 H2.5 A1.5,1.5 0 0 1 1,12.5 V3.5 A1.5,1.5 0 0 1 2.5,2 Z M2.7,3.2 A0.5,0.5 0 0 0 2.2,3.7 V12.3 A0.5,0.5 0 0 0 2.7,12.8 H13.3 A0.5,0.5 0 0 0 13.8,12.3 V3.7 A0.5,0.5 0 0 0 13.3,3.2 Z M8,5.2 A2.8,2.8 0 1 1 8,10.8 A2.8,2.8 0 1 1 8,5.2 Z M8,6.4 A1.6,1.6 0 1 0 8,9.6 A1.6,1.6 0 1 0 8,6.4 Z";

    private const string BuildPatchesOutlineData =
        "F0 M8,1.2 L14,3.6 V8.2 C14,11.6 11.4,13.9 8,15 C4.6,13.9 2,11.6 2,8.2 V3.6 Z M8,2.5 L3.2,4.4 V8.2 C3.2,10.9 5.3,12.7 8,13.7 C10.7,12.7 12.8,10.9 12.8,8.2 V4.4 Z";

    private const string BuildStoreOutlineData =
        "F1 M3,4.4 H13 A1.8,1.8 0 0 1 14.8,6.2 V11.2 A3.6,3.6 0 0 1 11.2,14.8 H4.8 A3.6,3.6 0 0 1 1.2,11.2 V6.2 A1.8,1.8 0 0 1 3,4.4 Z M3,5.6 A0.6,0.6 0 0 0 2.4,6.2 V11.2 A2.4,2.4 0 0 0 4.8,13.6 H11.2 A2.4,2.4 0 0 0 13.6,11.2 V6.2 A0.6,0.6 0 0 0 13,5.6 Z M4.9,6.8 V4 A3.1,3.1 0 0 1 11.1,4 V4.4 H9.9 V4 A1.9,1.9 0 0 0 6.1,4 V6.8 A0.6,0.6 0 0 1 4.9,6.8 Z";

    private static PathIcon LoadPathIcon(string data) =>
        (PathIcon)XamlReader.Load(
            $"<PathIcon xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Data='{data}' />");

    private IReadOnlyList<StoreItem> ActiveStoreItems =>
        _settings.DeveloperMode && _settings.UseCustomStore
            ? _customStoreItems
            : (_remoteStoreItems.Count > 0 ? _remoteStoreItems : StoreCatalog.Items);

    public MainWindow()
    {
        InitializeComponent();
        _uiReady = true;

        _storeHandleBackPath = CreateBrandIconPath(
            "M8 1.5 C9.38 1.5 10.5 2.62 10.5 4 V5");
        _storeBagPath = CreateBrandIconPath(
            "M3 5 H13 A1.2 1.2 0 0 1 14.2 6.2 V11.2 A3 3 0 0 1 11.2 14.2 H4.8 A3 3 0 0 1 1.8 11.2 V6.2 A1.2 1.2 0 0 1 3 5 Z");
        _storeHandleFrontPath = CreateBrandIconPath(
            "M5.5 6.8 V4 C5.5 2.62 6.62 1.5 8 1.5");
        var storeCanvas = new Canvas { Width = 16, Height = 16 };
        storeCanvas.Children.Add(_storeHandleBackPath);
        storeCanvas.Children.Add(_storeBagPath);
        storeCanvas.Children.Add(_storeHandleFrontPath);
        StoreModeBtn.Content = new Viewbox { Width = 16, Height = 16, Child = storeCanvas };
        _builderModeIcon = new FontIcon { Glyph = "\uE90F", FontSize = 15 };
        BuilderModeBtn.Content = _builderModeIcon;
        _homeOutlineIcon = LoadPathIcon(HomeOutlineData);
        _appsOutlineIcon = LoadPathIcon(AppsOutlineData);
        _libraryOutlineIcon = LoadPathIcon(LibraryOutlineData);
        _buildGeneralOutlineIcon = LoadPathIcon(BuildGeneralOutlineData);
        _buildIconOutlineIcon = LoadPathIcon(BuildIconOutlineData);
        _buildPatchesOutlineIcon = LoadPathIcon(BuildPatchesOutlineData);
        _buildStoreOutlineIcon = LoadPathIcon(BuildStoreOutlineData);

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        AppWindow.Resize(new SizeInt32(1260, 820));

        var appIconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "mica-frame.ico");
        if (File.Exists(appIconPath))
        {
            AppWindow.SetIcon(appIconPath);
        }

        LoadStudioSettings();
        LoadCustomStoreItems();
        ApplyDeveloperUiState();
        ApplyLanguage();
        SyncStoreMetaColorUi();

        PopulateStoreUi();
        BuildCategoryPills();
        RenderCatalog();
        RenderHomePage();
        UpdateExportAvailability();
        var devVis = UpdateService.IsDevBuild ? Visibility.Visible : Visibility.Collapsed;
        DevBuildBadge.Visibility = devVis;
        AboutDevBadge.Visibility = devVis;
        HomeChangelogDevBadge.Visibility = devVis;
        ToolTipService.SetToolTip(DevBuildBadge, $"Developer build (v{UpdateService.CurrentVersion})");
        AboutVersionText.Text = $"v{UpdateService.CurrentVersion}";
        HomeChangelogVersionText.Text = $"Mica Frame v{UpdateService.CurrentVersion}";
        SwitchMode("store", "home", animate: false);

        _ = LoadPatchesAsync();
        _ = RefreshLibraryAsync();
        _ = RefreshStoreSourcesAsync();
        PopulateProfileCombos();
        RenderProfilesList();
        RenderScreenTimePage();
        if (_settings.AutoCheckUpdates)
        {
            _ = CheckForAppUpdateAsync(manual: false);
        }
    }

    private void PopulateStoreUi()
    {
        BuildCategoryPills();
        RenderCatalog();
    }

    private void LoadStudioSettings()
    {
        _loadingSettings = true;
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                _settings = JsonSerializer.Deserialize<StudioSettings>(json) ?? new StudioSettings();
            }
            L10n.CurrentLanguage = string.IsNullOrWhiteSpace(_settings.Language) ? "nl" : _settings.Language;
            SettingsLanguageCombo.SelectedIndex = L10n.IsEn ? 1 : 0;
            EnsureOfficialStoreSource();
            DeveloperModeToggle.IsOn = _settings.DeveloperMode;
            CustomStoreToggle.IsOn = _settings.UseCustomStore;
            SettingsAutoUpdateToggle.IsOn = _settings.AutoCheckUpdates;
            SettingsUpdateChannelCombo.SelectedIndex =
                string.Equals(_settings.UpdateChannel, "dev", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            SettingsThemeCombo.SelectedIndex = _settings.Theme switch
            {
                "dark" => 1,
                "light" => 2,
                _ => 0,
            };
            SettingsBackdropCombo.SelectedIndex = _settings.Backdrop switch
            {
                "mica-alt" => 1,
                "acrylic" => 2,
                _ => 0,
            };
            ApplyTheme(_settings.Theme);
            ApplyBackdrop(_settings.Backdrop);
        }
        catch { }
        finally
        {
            _loadingSettings = false;
        }
    }

    private void SaveStudioSettings()
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    private void ApplyDeveloperUiState()
    {
        var dev = _settings.DeveloperMode;
        DeveloperModeStateText.Text = dev ? L10n.T("Aan", "On") : L10n.T("Uit", "Off");
        CustomStoreStateText.Text = _settings.UseCustomStore ? L10n.T("Aan", "On") : L10n.T("Uit", "Off");
        SettingsBackdropCard.Visibility = dev ? Visibility.Visible : Visibility.Collapsed;
        SettingsDevStoreSection.Visibility = dev ? Visibility.Visible : Visibility.Collapsed;
        SettingsDevSplashCard.Visibility = dev ? Visibility.Visible : Visibility.Collapsed;
        NavBuildStoreItem.Visibility = _workspaceMode == "builder" && dev ? Visibility.Visible : Visibility.Collapsed;
        ImportMicaBtn.Visibility = dev ? Visibility.Visible : Visibility.Collapsed;
        ExportMicaCard.Visibility = dev ? Visibility.Visible : Visibility.Collapsed;
        if (!dev && _currentPage == "build-store")
        {
            ShowPage("build-general");
        }
    }

    private static Brush GetThemeBrush(string key, Color fallback)
    {
        if (Application.Current.Resources.TryGetValue(key, out var val) && val is Brush brush)
        {
            return brush;
        }
        return new SolidColorBrush(fallback);
    }

    private void AppTitleBar_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateTitleBarPassthrough();
    private void TitleBarInteractive_Changed(object sender, RoutedEventArgs e) => UpdateTitleBarPassthrough();

    private void UpdateTitleBarPassthrough()
    {
        try
        {
            if (AppTitleBar.XamlRoot == null) return;
            var scale = AppTitleBar.XamlRoot.RasterizationScale;
            var rects = new List<RectInt32>();

            void AddElementRect(FrameworkElement el)
            {
                if (el.Visibility == Visibility.Visible && el.ActualWidth > 0 && el.ActualHeight > 0)
                {
                    var transform = el.TransformToVisual(null);
                    var bounds = transform.TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight));
                    rects.Add(new RectInt32(
                        (int)Math.Floor(bounds.X * scale),
                        (int)Math.Floor(bounds.Y * scale),
                        (int)Math.Ceiling(bounds.Width * scale),
                        (int)Math.Ceiling(bounds.Height * scale)));
                }
            }

            AddElementRect(TitleBarLeftPanel);

            var nonClient = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            nonClient.SetRegionRects(NonClientRegionKind.Passthrough, rects.ToArray());
        }
        catch { }
    }

    private void TitleBarPaneToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        NavView.IsPaneOpen = !NavView.IsPaneOpen;
    }

    private void TitleBarBackBtn_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(_currentPage.StartsWith("settings-", StringComparison.Ordinal) ? "settings" : "apps");
    }

    private void OpenSettingsAppearance_Click(object sender, RoutedEventArgs e) => ShowPage("settings-appearance");
    private void OpenSettingsLanguage_Click(object sender, RoutedEventArgs e) => ShowPage("settings-language");
    private void OpenSettingsStore_Click(object sender, RoutedEventArgs e) => ShowPage("settings-store");
    private void OpenSettingsAbout_Click(object sender, RoutedEventArgs e) => ShowPage("settings-about");
    private void OpenSettingsProfiles_Click(object sender, RoutedEventArgs e)
    {
        RenderProfilesList();
        ShowPage("settings-profiles");
    }
    private void BackToSettingsRoot_Click(object sender, RoutedEventArgs e) => ShowPage("settings");

    private void SettingsLanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady || _loadingSettings || SettingsLanguageCombo.SelectedItem is not ComboBoxItem item) return;
        _settings.Language = item.Tag as string ?? "nl";
        L10n.CurrentLanguage = _settings.Language;
        SaveStudioSettings();
        ApplyLanguage();
    }

    private void ApplyLanguage()
    {
        if (!_uiReady) return;
        // Sidebar
        NavBuildGeneralItem.Content = L10n.T("Algemeen", "General");
        NavBuildIconItem.Content = "Icon";
        NavBuildPatchesItem.Content = "Patches";
        NavBuildStoreItem.Content = "Store";
        NavBuildExportItem.Content = L10n.T("Exporteren", "Export");
        NavLibraryItem.Content = L10n.T("Bibliotheek", "Library");
        NavSettingsItem.Content = L10n.T("Instellingen", "Settings");

        // Shared Builder Notice
        NoticeTitleText.Text = L10n.T("Deze app staat in de Store", "This app is in the Store");
        NoticeDescText.Text = L10n.T(
            "Apps uit de Store zijn optimaal geconfigureerd en getest. Zelfgebouwde apps werken mogelijk minder goed of kunnen breken.",
            "Apps from the Store are optimally configured and tested. Custom-built apps may work less reliably or break.");
        NoticeActionBtn.Content = L10n.T("Bekijken in Store", "View in Store");

        // Store detail
        ToolTipService.SetToolTip(StoreDetailBuilderBtn, L10n.T("Openen in Builder", "Open in Builder"));

        // Builder General
        BuildGeneralTitleText.Text = L10n.T("Algemeen", "General");
        ImportMicaBtn.Content = L10n.T(".mica importeren", "Import .mica");
        GeneralNextBtn.Content = L10n.T("Volgende", "Next");
        BuildNameBox.Header = L10n.T("Naam", "Name");
        BuildUrlBox.Header = L10n.T("Website-URL", "Website URL");

        // Builder Icon
        IconNextBtn.Content = L10n.T("Volgende", "Next");
        IconImgRowTitle.Text = L10n.T("Afbeelding", "Image");
        PickIconFileBtn.Content = L10n.T("Kiezen...", "Choose...");
        IconSrcAutoOpt.Content = L10n.T("Automatisch", "Automatic");
        IconSrcCustomOpt.Content = L10n.T("Eigen afbeelding", "Custom image");
        IconZoomRowDesc.Text = L10n.T("Pas de grootte van het logo binnen het kader aan.", "Adjust the logo size inside the frame.");
        IconRadiusRowTitle.Text = L10n.T("Afronding", "Corner radius");
        IconRadiusRowDesc.Text = L10n.T("Stel de hoekradius van de icoonachtergrond in.", "Adjust the corner radius of the icon background.");
        IconBgRowTitle.Text = L10n.T("Achtergrond", "Background");
        IconBgTransparentBtn.Content = L10n.T("Transparant", "Transparent");
        ToolTipService.SetToolTip(EyedropperBtn, L10n.T("Kleur kiezen van scherm", "Pick color from screen"));
        ToolTipService.SetToolTip(IconBgSwatchBtn, L10n.T("Kleur kiezen", "Choose color"));
        UpdateIconBgUi();

        // Builder Patches
        AddPatchBtnText.Text = L10n.T("Patch toevoegen", "Add patch");
        PatchesNextBtn.Content = L10n.T("Volgende", "Next");
        UniversalPatchesHeader.Text = L10n.T("Universeel", "Universal");
        SitePatchesHeader.Text = L10n.T("Site-specifiek", "Site-specific");

        // Builder Store tab
        StoreTabNextBtn.Content = L10n.T("Volgende", "Next");
        BuildStoreMetaHeader.Text = L10n.T("Store-gegevens", "Store metadata");
        BuildStoreDescBox.Header = L10n.T("Beschrijving", "Description");
        BuildStoreCategoryCombo.Header = L10n.T("Categorie", "Category");
        BuildStoreCatVideo.Content = L10n.T("Video & Muziek", "Video & Music");
        BuildStoreCatSocial.Content = L10n.T("Sociaal", "Social");
        BuildStoreCatProd.Content = L10n.T("Productiviteit", "Productivity");
        BuildStoreAuthorBox.Header = L10n.T("Auteur", "Author");
        BuildStoreColorsHeader.Text = L10n.T("Kleuren", "Colors");
        BuildStoreAccentTitle.Text = L10n.T("Store-accentkleur", "Store accent color");

        // Builder Export
        BuildExportTitleText.Text = L10n.T("Exporteren", "Export");
        ExportActionsHeader.Text = L10n.T("Exporteren & installeren", "Export & install");
        ExportInstallRowTitle.Text = L10n.T("Bouwen & installeren", "Build & install");
        ExportInstallRowDesc.Text = L10n.T("Installeert de app direct in Windows en voegt hem toe aan het Startmenu.", "Installs the app directly into Windows and adds it to the Start menu.");
        ExportInstallBtn.Content = L10n.T("Installeren", "Install");
        ExportExeRowTitle.Text = L10n.T("Installer opslaan (.exe)", "Save installer (.exe)");
        ExportExeRowDesc.Text = L10n.T("Exporteert een zelfstandige Windows-installer om te bewaren of te delen.", "Exports a standalone Windows installer to keep or share.");
        ExportExeBtn.Content = L10n.T("Opslaan (.exe)", "Save (.exe)");
        ExportMicaRowTitle.Text = L10n.T(".mica pakket exporteren", "Export .mica package");
        ExportMicaRowDesc.Text = L10n.T("Slaat de volledige configuratie inclusief icoon/SVG op als .mica bestand.", "Saves the full configuration including icon/SVG as a .mica file.");
        ExportMicaBtn.Content = L10n.T("Opslaan (.mica)", "Save (.mica)");

        // Library
        LibraryTitleText.Text = L10n.T("Bibliotheek", "Library");
        LibrarySearchBox.PlaceholderText = L10n.T("Zoeken", "Search");
        UpdateAllBtn.Content = L10n.T("Alle apps bijwerken", "Update all apps");

        // Settings root & subpages
        var settingsLabel = L10n.T("Instellingen", "Settings");
        SettingsRootTitleText.Text = settingsLabel;
        SettingsCardAppearanceTitle.Text = L10n.T("Weergave", "Appearance");
        SettingsCardAppearanceDesc.Text = L10n.T("App-thema en achtergrondmateriaal", "App theme and backdrop material");
        SettingsCardLangTitle.Text = L10n.T("Taal", "Language");
        SettingsCardLangDesc.Text = "Nederlands / English";
        SettingsCardStoreTitle.Text = "Store";
        SettingsCardStoreDesc.Text = L10n.T("Sources, installatiemap en eigen Store-content", "Sources, install folder and custom Store content");
        SettingsCardAboutTitle.Text = L10n.T("Over", "About");
        SettingsCardAboutDesc.Text = L10n.T("Versie-informatie en Developer-modus", "Version info and Developer mode");

        BreadcrumbAppearanceRoot.Text = settingsLabel;
        BreadcrumbAppearanceTitle.Text = L10n.T("Weergave", "Appearance");
        SettingsThemeRowTitle.Text = L10n.T("App-thema", "App theme");
        SettingsThemeRowDesc.Text = L10n.T("Kies of Mica Frame je systeemthema volgt of altijd licht of donker is.", "Choose whether Mica Frame follows your system theme or stays light or dark.");
        SettingsThemeOptSys.Content = L10n.T("Systeem", "System");
        SettingsThemeOptDark.Content = L10n.T("Donker", "Dark");
        SettingsThemeOptLight.Content = L10n.T("Licht", "Light");
        SettingsBackdropRowTitle.Text = L10n.T("Achtergrondmateriaal", "Backdrop material");
        SettingsBackdropRowDesc.Text = L10n.T("Past het transparante Windows 11-materiaal van dit venster aan.", "Changes the translucent Windows 11 material of this window.");
        SettingsBackdropOptAcrylic.Content = L10n.T("Acryl", "Acrylic");

        BreadcrumbLangRoot.Text = settingsLabel;
        BreadcrumbLangTitle.Text = L10n.T("Taal", "Language");
        SettingsLangRowTitle.Text = L10n.T("App-taal", "App language");
        SettingsLangRowDesc.Text = L10n.T("Kies de taal voor Mica Frame en de app-instellingen.", "Choose the language for Mica Frame and app settings.");

        BreadcrumbStoreRoot.Text = settingsLabel;
        InstallFolderRowTitle.Text = L10n.T("Installatiemap", "Install folder");
        OpenInstallFolderBtn.Content = L10n.T("Map openen", "Open folder");
        RefreshSourcesBtnText.Text = L10n.T("Vernieuwen", "Refresh");
        AddSourceBtnText.Text = L10n.T("Source toevoegen", "Add source");
        DevStoreSectionHeader.Text = L10n.T("Eigen Store-content (Developer)", "Custom Store content (Developer)");
        CustomStoreRowTitle.Text = L10n.T("Eigen Store-content gebruiken", "Use custom Store content");
        CustomStoreRowDesc.Text = L10n.T("Vervangt de standaard Store door zelf geïmporteerde .mica bestanden.", "Replaces the default Store with locally imported .mica files.");
        CustomStoreStateText.Text = _settings.UseCustomStore ? L10n.T("Aan", "On") : L10n.T("Uit", "Off");
        ImportCustomMicaTitle.Text = L10n.T(".mica bestanden importeren", "Import .mica files");
        ImportCustomMicaBtn.Content = L10n.T("Importeren...", "Import...");
        ClearCustomStoreBtn.Content = L10n.T("Wissen", "Clear");

        BreadcrumbAboutRoot.Text = settingsLabel;
        BreadcrumbAboutTitle.Text = L10n.T("Over", "About");
        DevModeRowTitle.Text = L10n.T("Developer-modus", "Developer mode");
        DevModeRowDesc.Text = L10n.T("Schakelt de Store-tab, .mica import/export, eigen Store-content en achtergrondmateriaal in.", "Enables the Store tab, .mica import/export, custom Store content and backdrop material.");
        DeveloperModeStateText.Text = _settings.DeveloperMode ? L10n.T("Aan", "On") : L10n.T("Uit", "Off");
        DevSplashRowTitle.Text = L10n.T("Opstartscherm testen", "Test splash screen");
        DevSplashRowDesc.Text = L10n.T("Toont de opstart-introanimatie opnieuw gedurende 2 seconden.", "Replays the startup intro animation for 2 seconds.");
        DevSplashTestBtn.Content = L10n.T("Afspelen", "Play");
        UpdateChannelRowTitle.Text = L10n.T("Updatekanaal", "Update channel");
        UpdateChannelRowDesc.Text = L10n.T("Kies tussen stabiele Releases of vroege Dev-builds.", "Choose between stable Releases or early Dev builds.");
        AutoUpdateRowTitle.Text = L10n.T("Automatisch controleren op updates", "Automatically check for updates");
        AutoUpdateRowDesc.Text = L10n.T("Controleert bij het opstarten op nieuwe versies via GitHub.", "Checks for new versions on GitHub at startup.");
        AutoUpdateStateText.Text = _settings.AutoCheckUpdates ? L10n.T("Aan", "On") : L10n.T("Uit", "Off");
        CheckUpdatesRowTitle.Text = L10n.T("Updates", "Updates");
        CheckUpdatesBtn.Content = L10n.T("Controleren", "Check now");
        InstallAppUpdateBtn.Content = L10n.T("Bijwerken", "Update");
        AppUpdateBannerBtn.Content = L10n.T("Nu bijwerken", "Update now");
        if (_pendingUpdate == null)
        {
            UpdateStatusText.Text = L10n.T(
                $"Huidige versie: v{UpdateService.CurrentVersion}",
                $"Current version: v{UpdateService.CurrentVersion}");
        }

        EyedropperHudHint.Text = L10n.T("Klik ergens om te kiezen  •  Esc om te annuleren", "Click anywhere to pick  •  Esc to cancel");

        // Home
        HomeTitleText.Text = "Home";
        HomeCategoriesHeader.Text = L10n.T("Categorieën", "Categories");
        HomeChangelogHeader.Text = L10n.T("Wat is er nieuw", "What's new");
        HomeChangelogVersionText.Text = $"Mica Frame v{UpdateService.CurrentVersion}";
        AboutVersionText.Text = $"v{UpdateService.CurrentVersion}";
        AboutSubtitleText.Text = L10n.T("Native Windows 11 web-app studio", "Native Windows 11 web-app studio");
        NavScreenTimeItem.Content = L10n.T("Schermtijd", "Screen Time");
        ScreenTimeTitleText.Text = L10n.T("Schermtijd", "Screen Time");
        ScreenTimeRefreshBtn.Content = L10n.T("Vernieuwen", "Refresh");
        ScreenTimeResetBtn.Content = L10n.T("Wissen", "Reset");
        StStatTodayLabel.Text = L10n.T("Vandaag totaal", "Today total");
        StStatOpensLabel.Text = L10n.T("Totaal geopend", "Total opens");
        StStatTopLabel.Text = L10n.T("Meest gebruikt", "Most used");
        StAppsHeader.Text = L10n.T("Apps & limieten", "Apps & limits");
        SettingsCardProfilesTitle.Text = L10n.T("Profielen", "Profiles");
        SettingsCardProfilesDesc.Text = L10n.T("Meerdere gescheiden dataprofielen beheren", "Manage isolated data profiles");
        BreadcrumbProfilesRoot.Text = settingsLabel;
        BreadcrumbProfilesTitle.Text = L10n.T("Profielen", "Profiles");
        NewProfileNameBox.PlaceholderText = L10n.T("Naam voor nieuw profiel (bijv. Werk)", "New profile name (e.g. Work)");
        AddProfileBtn.Content = L10n.T("Profiel aanmaken", "Create profile");
        ExportProfileRowTitle.Text = L10n.T("Dataprofiel", "Data profile");
        ExportProfileRowDesc.Text = L10n.T("Kies welk profiel deze app gebruikt of vraag bij opstarten.", "Choose which profile this app uses or prompt at startup.");
        PopulateProfileCombos();
        RenderProfilesList();
        RenderScreenTimePage();
        RenderHomePage();

        // Re-render dynamic views
        BuildCategoryPills();
        RenderCatalog();
        RenderPatches();
        RenderLibrary();
        RenderStoreSourcesList();
        RenderCustomStoreList();
        if (_currentPage == "build-export") UpdateExportSummary();
        if (_currentPage == "build-store") RefreshStoreMetaPreview();
        if (_currentPage == "store-detail" && _activeDetailItem != null) OpenStoreDetail(_activeDetailItem);
    }

    private void StoreModeBtn_Click(object sender, RoutedEventArgs e) => SwitchMode("store");
    private void BuilderModeBtn_Click(object sender, RoutedEventArgs e) => SwitchMode("builder");

    private void SwitchMode(string mode, string? targetPage = null, bool animate = true)
    {
        var modeChanged = _workspaceMode != mode;
        _workspaceMode = mode;
        var isStore = mode == "store";

        var accentFg = GetThemeBrush("AccentTextFillColorPrimaryBrush", Colors.CornflowerBlue);
        var secondaryFg = GetThemeBrush("TextFillColorSecondaryBrush", Colors.Gray);

        var storeStroke = isStore ? accentFg : secondaryFg;
        _storeHandleBackPath.Stroke = storeStroke;
        _storeBagPath.Stroke = storeStroke;
        _storeHandleFrontPath.Stroke = storeStroke;
        _builderModeIcon.Foreground = !isStore ? accentFg : secondaryFg;

        NavHomeItem.Visibility = isStore ? Visibility.Visible : Visibility.Collapsed;
        NavAppsItem.Visibility = isStore ? Visibility.Visible : Visibility.Collapsed;
        NavBuildGeneralItem.Visibility = !isStore ? Visibility.Visible : Visibility.Collapsed;
        NavBuildIconItem.Visibility = !isStore ? Visibility.Visible : Visibility.Collapsed;
        NavBuildPatchesItem.Visibility = !isStore ? Visibility.Visible : Visibility.Collapsed;
        NavBuildStoreItem.Visibility = !isStore && _settings.DeveloperMode ? Visibility.Visible : Visibility.Collapsed;
        NavBuildExportItem.Visibility = !isStore ? Visibility.Visible : Visibility.Collapsed;

        UpdateTitleBarPassthrough();

        var slideX = modeChanged && animate ? (isStore ? -16f : 16f) : 0f;
        ShowPage(targetPage ?? (isStore ? "home" : "build-general"), syncNav: true, slideX: slideX, animate: animate);
    }

    private async Task LoadPatchesAsync()
    {
        _patches = await RustyBridge.ListPatchesAsync();
        RenderPatches();
        if (_activeDetailItem != null)
        {
            RenderStoreDetailPatches(_activeDetailItem);
        }
    }

    private async void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem item && item.Tag is string page)
        {
            if (_currentPage == "build-icon" && page != "build-icon")
            {
                await CaptureIconPreviewIfVisibleAsync();
            }
            ShowPage(page, syncNav: false);
        }
    }

    private void UpdateNavIcons(string activePage)
    {
        var accentFg = GetThemeBrush("AccentTextFillColorPrimaryBrush", Colors.CornflowerBlue);

        void SetPathIcon(NavigationViewItem navItem, string key, PathIcon outline)
        {
            navItem.Icon = outline;
            if (activePage == key)
            {
                outline.Foreground = accentFg;
            }
            else
            {
                outline.ClearValue(PathIcon.ForegroundProperty);
            }
        }

        SetPathIcon(NavHomeItem, "home", _homeOutlineIcon);
        SetPathIcon(NavAppsItem, "apps", _appsOutlineIcon);
        SetPathIcon(NavLibraryItem, "library", _libraryOutlineIcon);
        SetPathIcon(NavBuildGeneralItem, "build-general", _buildGeneralOutlineIcon);
        SetPathIcon(NavBuildIconItem, "build-icon", _buildIconOutlineIcon);
        SetPathIcon(NavBuildPatchesItem, "build-patches", _buildPatchesOutlineIcon);
        SetPathIcon(NavBuildStoreItem, "build-store", _buildStoreOutlineIcon);

        var fontIcons = new (string key, FontIcon icon, string glyph)[]
        {
            ("build-export", IconBuildExport, "\uE896"),
            ("screentime", IconScreenTime, "\uE916"),
            ("settings", IconSettings, "\uE713"),
        };

        foreach (var (key, icon, glyph) in fontIcons)
        {
            icon.Glyph = glyph;
            if (key == activePage)
            {
                icon.Foreground = accentFg;
            }
            else
            {
                icon.ClearValue(FontIcon.ForegroundProperty);
            }
        }
    }

    private bool IsGeneralValid()
    {
        var name = BuildNameBox.Text.Trim();
        var url = BuildUrlBox.Text.Trim();
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url) || url.Contains(' ') || !url.Contains('.'))
        {
            return false;
        }
        var normalized = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? url
            : "https://" + url;
        return Uri.TryCreate(normalized, UriKind.Absolute, out _);
    }

    private void UpdateExportAvailability()
    {
        var valid = IsGeneralValid();
        NavBuildIconItem.IsEnabled = valid;
        NavBuildPatchesItem.IsEnabled = valid;
        NavBuildStoreItem.IsEnabled = valid;
        NavBuildExportItem.IsEnabled = valid;
        GeneralNextBtn.IsEnabled = valid;
        PatchesNextBtn.IsEnabled = valid;
        StoreTabNextBtn.IsEnabled = valid;
    }

    private static string? ExtractHost(string rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl)) return null;
        var norm = rawUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || rawUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? rawUrl.Trim()
            : "https://" + rawUrl.Trim();
        if (!Uri.TryCreate(norm, UriKind.Absolute, out var uri)) return null;
        var h = uri.Host.ToLowerInvariant();
        return h.StartsWith("www.") ? h[4..] : h;
    }

    private StoreItem? FindStoreMatchForUrl(string rawUrl)
    {
        var host = ExtractHost(rawUrl);
        if (string.IsNullOrEmpty(host)) return null;
        return ActiveStoreItems.FirstOrDefault(i =>
        {
            var sh = ExtractHost(i.Url);
            return !string.IsNullOrEmpty(sh) && (host == sh || host.EndsWith("." + sh));
        });
    }

    private void UpdateBuilderStoreNotice()
    {
        if (_workspaceMode == "builder" && _currentPage.StartsWith("build-", StringComparison.Ordinal))
        {
            _noticeStoreMatch = FindStoreMatchForUrl(BuildUrlBox.Text);
            BuilderStoreNoticeBar.Visibility = _noticeStoreMatch != null ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            BuilderStoreNoticeBar.Visibility = Visibility.Collapsed;
        }
    }

    private void BuilderStoreNoticeAction_Click(object sender, RoutedEventArgs e)
    {
        if (_noticeStoreMatch != null)
        {
            var match = _noticeStoreMatch;
            SwitchMode("store", "apps", animate: false);
            OpenStoreDetail(match);
        }
    }

    private void BuildGeneralInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateExportAvailability();
        UpdateBuilderStoreNotice();
        RefreshIconPreview();
        RenderPatches();
    }

    private void ShowPage(string page, bool syncNav = true, float slideX = 0f, bool animate = true)
    {
        if ((page == "build-icon" || page == "build-patches" || page == "build-store" || page == "build-export") && !IsGeneralValid())
        {
            page = "build-general";
        }

        _currentPage = page;

        PageHome.Visibility = page == "home" ? Visibility.Visible : Visibility.Collapsed;
        PageApps.Visibility = page == "apps" ? Visibility.Visible : Visibility.Collapsed;
        PageStoreDetail.Visibility = page == "store-detail" ? Visibility.Visible : Visibility.Collapsed;
        PageBuildGeneral.Visibility = page == "build-general" ? Visibility.Visible : Visibility.Collapsed;
        PageBuildIcon.Visibility = page == "build-icon" ? Visibility.Visible : Visibility.Collapsed;
        PageBuildPatches.Visibility = page == "build-patches" ? Visibility.Visible : Visibility.Collapsed;
        PageBuildStore.Visibility = page == "build-store" ? Visibility.Visible : Visibility.Collapsed;
        PageBuildExport.Visibility = page == "build-export" ? Visibility.Visible : Visibility.Collapsed;
        PageLibrary.Visibility = page == "library" ? Visibility.Visible : Visibility.Collapsed;
        PageScreenTime.Visibility = page == "screentime" ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility = page == "settings" ? Visibility.Visible : Visibility.Collapsed;
        PageSettingsAppearance.Visibility = page == "settings-appearance" ? Visibility.Visible : Visibility.Collapsed;
        PageSettingsLanguage.Visibility = page == "settings-language" ? Visibility.Visible : Visibility.Collapsed;
        PageSettingsStore.Visibility = page == "settings-store" ? Visibility.Visible : Visibility.Collapsed;
        PageSettingsProfiles.Visibility = page == "settings-profiles" ? Visibility.Visible : Visibility.Collapsed;
        PageSettingsAbout.Visibility = page == "settings-about" ? Visibility.Visible : Visibility.Collapsed;

        var isSettingsSub = page.StartsWith("settings-", StringComparison.Ordinal);
        TitleBarBackBtn.Visibility = page == "store-detail" || isSettingsSub ? Visibility.Visible : Visibility.Collapsed;
        UpdateTitleBarPassthrough();
        UpdateBuilderStoreNotice();

        // Store detail page should NOT keep Apps selected in the sidebar!
        if (page == "store-detail")
        {
            NavView.SelectedItem = null;
            UpdateNavIcons("");
        }
        else
        {
            var navKey = isSettingsSub ? "settings" : page;
            UpdateNavIcons(navKey);
            if (syncNav)
            {
                object? target = navKey switch
                {
                    "home" => NavHomeItem,
                    "apps" => NavAppsItem,
                    "build-general" => NavBuildGeneralItem,
                    "build-icon" => NavBuildIconItem,
                    "build-patches" => NavBuildPatchesItem,
                    "build-store" => NavBuildStoreItem,
                    "build-export" => NavBuildExportItem,
                    "library" => NavLibraryItem,
                    "screentime" => NavScreenTimeItem,
                    "settings" => NavSettingsItem,
                    _ => _workspaceMode == "store" ? NavHomeItem : NavBuildGeneralItem,
                };
                if (target != null && !ReferenceEquals(NavView.SelectedItem, target))
                {
                    NavView.SelectedItem = target;
                }
            }
        }

        if (animate)
        {
            UIElement activeEl = page switch
            {
                "home" => PageHome,
                "apps" => PageApps,
                "store-detail" => PageStoreDetail,
                "build-general" => PageBuildGeneral,
                "build-icon" => PageBuildIcon,
                "build-patches" => PageBuildPatches,
                "build-store" => PageBuildStore,
                "build-export" => PageBuildExport,
                "library" => PageLibrary,
                "screentime" => PageScreenTime,
                "settings" => PageSettings,
                "settings-appearance" => PageSettingsAppearance,
                "settings-language" => PageSettingsLanguage,
                "settings-store" => PageSettingsStore,
                "settings-profiles" => PageSettingsProfiles,
                "settings-about" => PageSettingsAbout,
                _ => PageHome,
            };
            AnimatePageTransition(activeEl, slideX);
        }

        if (page == "build-icon")
        {
            RefreshIconPreview();
        }
        else if (page == "build-store")
        {
            RefreshStoreMetaPreview();
        }
        else if (page == "screentime")
        {
            RenderScreenTimePage();
        }
        else if (page == "settings-profiles")
        {
            RenderProfilesList();
        }
        else if (page == "build-export")
        {
            UpdateExportSummary();
        }
        else if (page == "library")
        {
            _ = RefreshLibraryAsync();
        }
        else if (page == "settings-store")
        {
            RenderStoreSourcesList();
            RenderCustomStoreList();
        }
    }

    private static void AnimatePageTransition(UIElement element, float slideX)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        var visual = ElementCompositionPreview.GetElementVisual(element);
        var compositor = visual.Compositor;
        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f));

        var startOffset = slideX != 0f ? new Vector3(slideX, 0f, 0f) : new Vector3(0f, 10f, 0f);
        var duration = TimeSpan.FromMilliseconds(slideX != 0f ? 220 : 180);

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, ease);
        fade.Duration = duration;

        var slide = compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0f, startOffset);
        slide.InsertKeyFrame(1f, Vector3.Zero, ease);
        slide.Duration = duration;

        visual.StartAnimation("Opacity", fade);
        visual.StartAnimation("Translation", slide);
    }

    private async Task CaptureIconPreviewIfVisibleAsync()
    {
        if (PageBuildIcon.Visibility == Visibility.Visible && IconPreviewImage.Source != null)
        {
            var captured = await RenderPreviewToDataUrlAsync();
            if (!string.IsNullOrEmpty(captured)) _cachedRenderedIconDataUrl = captured;
        }
    }

    private void GoToIcon_Click(object sender, RoutedEventArgs e) => ShowPage("build-icon");
    private async void GoToPatches_Click(object sender, RoutedEventArgs e)
    {
        await CaptureIconPreviewIfVisibleAsync();
        ShowPage("build-patches");
    }
    private void GoToAfterPatches_Click(object sender, RoutedEventArgs e) =>
        ShowPage(_settings.DeveloperMode ? "build-store" : "build-export");
    private void GoToExport_Click(object sender, RoutedEventArgs e) => ShowPage("build-export");

    private void SyncStoreMetaColorUi()
    {
        _updatingStoreColorPickers = true;
        try
        {
            var accentHex = $"#{_storeAccentColor.R:X2}{_storeAccentColor.G:X2}{_storeAccentColor.B:X2}";
            BuildStoreAccentHexText.Text = accentHex;
            BuildStoreAccentSwatch.Background = new SolidColorBrush(_storeAccentColor);
            BuildStoreAccentPicker.Color = _storeAccentColor;
        }
        finally
        {
            _updatingStoreColorPickers = false;
        }
    }

    private void SelectStoreCategory(string? category)
    {
        if (string.IsNullOrWhiteSpace(category)) return;
        var norm = L10n.NormalizeCategory(category);
        for (int i = 0; i < BuildStoreCategoryCombo.Items.Count; i++)
        {
            if (BuildStoreCategoryCombo.Items[i] is ComboBoxItem ci &&
                string.Equals(L10n.NormalizeCategory(ci.Tag as string ?? ci.Content?.ToString()), norm, StringComparison.OrdinalIgnoreCase))
            {
                BuildStoreCategoryCombo.SelectedIndex = i;
                return;
            }
        }
    }

    private void BuildStoreMeta_Changed(object sender, TextChangedEventArgs e)
    {
        if (_currentPage == "build-store") RefreshStoreMetaPreview();
    }

    private void BuildStoreMeta_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_currentPage == "build-store") RefreshStoreMetaPreview();
    }

    private void UpdateStorePreviewAccentBrush(Color accent)
    {
        if (_storePreviewTopArea == null)
        {
            RefreshStoreMetaPreview();
            return;
        }
        _storePreviewTopArea.Background = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop { Color = Color.FromArgb(150, accent.R, accent.G, accent.B), Offset = 0.0 },
                new GradientStop { Color = Color.FromArgb(45, accent.R, accent.G, accent.B), Offset = 1.0 },
            },
        };
    }

    private void BuildStoreAccentPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
    {
        if (_updatingStoreColorPickers) return;
        _storeAccentColor = args.NewColor;
        BuildStoreAccentHexText.Text = $"#{_storeAccentColor.R:X2}{_storeAccentColor.G:X2}{_storeAccentColor.B:X2}";
        BuildStoreAccentSwatch.Background = new SolidColorBrush(_storeAccentColor);
        UpdateStorePreviewAccentBrush(_storeAccentColor);
    }

    private void RefreshStoreMetaPreview()
    {
        if (StoreMetaPreviewHost == null) return;
        var rawUrl = BuildUrlBox?.Text.Trim() ?? "";
        var isCustom = (IconSourceCombo?.SelectedItem as ComboBoxItem)?.Tag as string == "custom";
        var iconUrl = isCustom && !string.IsNullOrEmpty(_customIconPath) && File.Exists(_customIconPath)
            ? new Uri(_customIconPath).AbsoluteUri
            : (!string.IsNullOrEmpty(_storeIconUrl) ? _storeIconUrl : FaviconUrlForSite(rawUrl) ?? "");

        var previewItem = new StoreItem
        {
            Name = string.IsNullOrWhiteSpace(BuildNameBox?.Text) ? L10n.T("Appnaam", "App name") : BuildNameBox.Text.Trim(),
            Author = string.IsNullOrWhiteSpace(BuildStoreAuthorBox?.Text) ? "Mica Frame" : BuildStoreAuthorBox.Text.Trim(),
            Category = (BuildStoreCategoryCombo?.SelectedItem as ComboBoxItem)?.Tag as string ?? "Productivity",
            Url = rawUrl,
            Description = BuildStoreDescBox?.Text.Trim() ?? "",
            IconUrl = iconUrl,
            AccentHex = $"#{_storeAccentColor.R:X2}{_storeAccentColor.G:X2}{_storeAccentColor.B:X2}",
            DarkCaption = _darkCaptionColor,
            LightCaption = _lightCaptionColor,
            IsOfficialSource = true,
        };
        var tile = CreateStoreGridTile(previewItem);
        tile.Margin = new Thickness(0);
        tile.IsHitTestVisible = false;

        // Replace raw top-area icon with the exact styled icon (Background, Radius, Zoom) from Builder > Icon
        RefreshIconPreview();
        _storePreviewTopArea = null;
        if (tile.Content is Grid stack && stack.Children.Count > 0 && stack.Children[0] is Border topArea)
        {
            _storePreviewTopArea = topArea;
            var zoom = IconZoomSlider.Value / 100.0;
            var previewImg = new Image
            {
                Width = 64,
                Height = 64,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = new ScaleTransform { CenterX = 32, CenterY = 32, ScaleX = zoom, ScaleY = zoom },
            };
            previewImg.Source = IconPreviewImage.Source ?? (!string.IsNullOrEmpty(iconUrl) ? CreateIconSource(iconUrl, previewImg, rawUrl) : null);

            var styledFrame = new Border
            {
                Width = 64,
                Height = 64,
                CornerRadius = new CornerRadius(IconRadiusSlider.Value / 100.0 * 64.0),
                Background = ResolveIconBgBrush(),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = previewImg,
            };
            topArea.Child = styledFrame;
        }
        StoreMetaPreviewHost.Child = tile;
    }

    private void IconSourceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PickIconFileBtn == null || IconSourceInfoText == null) return;
        var isCustom = (IconSourceCombo.SelectedItem as ComboBoxItem)?.Tag as string == "custom";
        PickIconFileBtn.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
        IconSourceInfoText.Text = isCustom
            ? (string.IsNullOrEmpty(_customIconPath) ? "Kies een PNG, JPG, WebP, ICO of SVG bestand." : Path.GetFileName(_customIconPath))
            : "Haalt automatisch het icoon van de website of Store op.";
        RefreshIconPreview();
    }

    private async void PickIconFile_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".webp", ".ico", ".svg" })
        {
            picker.FileTypeFilter.Add(ext);
        }
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var file = await picker.PickSingleFileAsync();
        if (file == null) return;
        _customIconPath = file.Path;
        IconSourceInfoText.Text = file.Name;
        RefreshIconPreview();
    }

    private void IconTransform_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (IconZoomLabel == null || IconRadiusLabel == null) return;
        IconZoomLabel.Text = $"{Math.Round(IconZoomSlider.Value)}%";
        IconRadiusLabel.Text = $"{Math.Round(IconRadiusSlider.Value)}%";
        ApplyIconVisualTransforms();
    }

    private void IconBgColorPicker_ColorChanged(ColorPicker sender, ColorChangedEventArgs args)
    {
        _iconBgColor = args.NewColor;
        UpdateIconBgUi();
        ApplyIconVisualTransforms();
    }

    private void IconBgTransparent_Click(object sender, RoutedEventArgs e)
    {
        StopGlobalEyedropper(cancel: false);
        _iconBgColor = null;
        UpdateIconBgUi();
        ApplyIconVisualTransforms();
    }

    private void EyedropperBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_eyedropperActive)
        {
            StopGlobalEyedropper(cancel: true);
            return;
        }
        var previous = _iconBgColor;
        StartGlobalEyedropper(
            onPreview: c =>
            {
                _iconBgColor = c;
                UpdateIconBgUi();
                ApplyIconVisualTransforms();
            },
            onCommit: c =>
            {
                _iconBgColor = c;
                IconBgColorPicker.Color = c;
                UpdateIconBgUi();
                ApplyIconVisualTransforms();
            },
            onCancel: () =>
            {
                _iconBgColor = previous;
                UpdateIconBgUi();
                ApplyIconVisualTransforms();
            });
    }

    private void StoreAccentEyedropperBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_eyedropperActive)
        {
            StopGlobalEyedropper(cancel: true);
            return;
        }
        var previous = _storeAccentColor;
        StartGlobalEyedropper(
            onPreview: c =>
            {
                _storeAccentColor = c;
                BuildStoreAccentHexText.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
                BuildStoreAccentSwatch.Background = new SolidColorBrush(c);
                UpdateStorePreviewAccentBrush(c);
            },
            onCommit: c =>
            {
                _storeAccentColor = c;
                SyncStoreMetaColorUi();
                UpdateStorePreviewAccentBrush(c);
            },
            onCancel: () =>
            {
                _storeAccentColor = previous;
                SyncStoreMetaColorUi();
                UpdateStorePreviewAccentBrush(previous);
            });
    }

    private void StartGlobalEyedropper(Action<Color> onPreview, Action<Color> onCommit, Action onCancel)
    {
        StopGlobalEyedropper(cancel: false);
        _eyedropperActive = true;
        _eyedropperStartedAt = DateTime.UtcNow;
        _eyedropperPreview = onPreview;
        _eyedropperCommit = onCommit;
        _eyedropperCancel = onCancel;
        EyedropperClickOverlay.Visibility = Visibility.Visible;
        EyedropperHud.Visibility = Visibility.Visible;

        _eyedropperTimer = DispatcherQueue.CreateTimer();
        _eyedropperTimer.Interval = TimeSpan.FromMilliseconds(16);
        _eyedropperTimer.Tick += (_, _) =>
        {
            if (!_eyedropperActive) return;

            if ((GetAsyncKeyState(VkEscape) & 0x8000) != 0 || (GetAsyncKeyState(VkRbutton) & 0x8000) != 0)
            {
                StopGlobalEyedropper(cancel: true);
                return;
            }

            if (GetCursorPos(out var pt))
            {
                var hdc = GetDC(IntPtr.Zero);
                if (hdc != IntPtr.Zero)
                {
                    try
                    {
                        var pixel = GetPixel(hdc, pt.X, pt.Y);
                        if (pixel != 0xFFFFFFFF)
                        {
                            var color = Color.FromArgb(
                                255,
                                (byte)(pixel & 0xFF),
                                (byte)((pixel >> 8) & 0xFF),
                                (byte)((pixel >> 16) & 0xFF));
                            EyedropperHudSwatch.Background = new SolidColorBrush(color);
                            EyedropperHudHex.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
                            _eyedropperPreview?.Invoke(color);

                            if ((DateTime.UtcNow - _eyedropperStartedAt).TotalMilliseconds > 200 &&
                                (GetAsyncKeyState(VkLbutton) & 0x8000) != 0)
                            {
                                var commit = _eyedropperCommit;
                                StopGlobalEyedropper(cancel: false);
                                commit?.Invoke(color);
                            }
                        }
                    }
                    finally
                    {
                        ReleaseDC(IntPtr.Zero, hdc);
                    }
                }
            }
        };
        _eyedropperTimer.Start();
    }

    private void StopGlobalEyedropper(bool cancel)
    {
        var wasActive = _eyedropperActive;
        var onCancel = _eyedropperCancel;
        _eyedropperActive = false;
        _eyedropperPreview = null;
        _eyedropperCommit = null;
        _eyedropperCancel = null;
        if (_eyedropperTimer != null)
        {
            _eyedropperTimer.Stop();
            _eyedropperTimer = null;
        }
        if (EyedropperClickOverlay != null)
        {
            EyedropperClickOverlay.Visibility = Visibility.Collapsed;
        }
        if (EyedropperHud != null)
        {
            EyedropperHud.Visibility = Visibility.Collapsed;
        }
        if (cancel && wasActive)
        {
            onCancel?.Invoke();
        }
    }

    private void UpdateIconBgUi()
    {
        if (IconBgSwatchPreview == null || IconBgInfoText == null) return;
        if (_iconBgColor is Color c)
        {
            IconBgSwatchPreview.Background = new SolidColorBrush(c);
            IconBgInfoText.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        }
        else
        {
            IconBgSwatchPreview.Background = new SolidColorBrush(Colors.Transparent);
            IconBgInfoText.Text = L10n.T("Transparant", "Transparent");
        }
    }

    private Brush ResolveIconBgBrush() =>
        _iconBgColor is Color c ? new SolidColorBrush(c) : new SolidColorBrush(Colors.Transparent);

    private static bool TryParseHexColor(string? hex, out Color color)
    {
        color = Colors.Black;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        var h = hex.Trim().TrimStart('#');
        if (h.Length != 6) return false;
        if (byte.TryParse(h.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out var r) &&
            byte.TryParse(h.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out var g) &&
            byte.TryParse(h.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
        {
            color = Color.FromArgb(255, r, g, b);
            return true;
        }
        return false;
    }

    private static string? FaviconUrlForSite(string? siteUrl)
    {
        if (string.IsNullOrWhiteSpace(siteUrl)) return null;
        var host = ExtractHost(siteUrl);
        return !string.IsNullOrEmpty(host)
            ? $"https://www.google.com/s2/favicons?domain={host}&sz=256"
            : null;
    }

    private void ApplyIconVisualTransforms()
    {
        if (IconPreviewScale == null || IconPreviewFrame == null || IconZoomSlider == null || IconRadiusSlider == null) return;
        var zoom = IconZoomSlider.Value / 100.0;
        IconPreviewScale.ScaleX = zoom;
        IconPreviewScale.ScaleY = zoom;
        IconPreviewFrame.CornerRadius = new CornerRadius(IconRadiusSlider.Value / 100.0 * 140.0);
        IconPreviewFrame.Background = ResolveIconBgBrush();
    }

    private ImageSource? CreateIconSource(string urlOrPath, Image? fallbackTarget = null, string? fallbackSiteUrl = null)
    {
        if (string.IsNullOrWhiteSpace(urlOrPath)) return null;
        if (!Uri.TryCreate(urlOrPath, UriKind.Absolute, out var uri)) return null;
        var isSvg = uri.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);
        if (isSvg)
        {
            var svg = new SvgImageSource(uri) { RasterizePixelWidth = 128, RasterizePixelHeight = 128 };
            if (fallbackTarget != null && FaviconUrlForSite(fallbackSiteUrl) is string fb)
            {
                svg.OpenFailed += (_, _) =>
                {
                    if (Uri.TryCreate(fb, UriKind.Absolute, out var fbUri))
                    {
                        fallbackTarget.Source = new BitmapImage(fbUri);
                    }
                };
            }
            return svg;
        }
        // Decode raster images cleanly at native resolution; bypass cache for local files so updated .mica icons always refresh
        var bmp = new BitmapImage(uri);
        if (uri.IsFile)
        {
            bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        }
        return bmp;
    }

    private void RefreshIconPreview()
    {
        if (IconPreviewImage == null) return;
        var isCustom = (IconSourceCombo?.SelectedItem as ComboBoxItem)?.Tag as string == "custom";
        string? source = null;

        if (isCustom && !string.IsNullOrEmpty(_customIconPath) && File.Exists(_customIconPath))
        {
            source = _customIconPath;
        }
        else if (!string.IsNullOrEmpty(_storeIconUrl))
        {
            source = _storeIconUrl;
        }
        else
        {
            source = FaviconUrlForSite(BuildUrlBox?.Text.Trim());
        }

        IconPreviewImage.Source = source != null ? CreateIconSource(source, IconPreviewImage, BuildUrlBox?.Text.Trim()) : null;
        ApplyIconVisualTransforms();
    }

    private async Task<string?> RenderPreviewToDataUrlAsync()
    {
        try
        {
            UIElement? target = null;
            if (PageBuildIcon.Visibility == Visibility.Visible && IconPreviewImage.Source != null)
            {
                target = IconPreviewCanvas;
            }
            else if (PageBuildExport.Visibility == Visibility.Visible && ExportIconImage.Source != null)
            {
                target = ExportIconFrame;
            }
            else
            {
                return _cachedRenderedIconDataUrl;
            }

            var rtb = new RenderTargetBitmap();
            await rtb.RenderAsync(target, 256, 256);
            if (rtb.PixelWidth <= 0 || rtb.PixelHeight <= 0)
            {
                return _cachedRenderedIconDataUrl;
            }
            var pixelBuffer = await rtb.GetPixelsAsync();
            var pixels = pixelBuffer.ToArray();

            using var stream = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
            encoder.SetPixelData(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                (uint)rtb.PixelWidth,
                (uint)rtb.PixelHeight,
                96,
                96,
                pixels);
            await encoder.FlushAsync();

            var bytes = new byte[stream.Size];
            using var reader = new DataReader(stream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)stream.Size);
            reader.ReadBytes(bytes);
            var url = $"data:image/png;base64,{Convert.ToBase64String(bytes)}";
            _cachedRenderedIconDataUrl = url;
            return url;
        }
        catch { return _cachedRenderedIconDataUrl; }
    }

    private void UpdateExportSummary()
    {
        var name = string.IsNullOrWhiteSpace(BuildNameBox.Text) ? "—" : BuildNameBox.Text.Trim();
        var url = string.IsNullOrWhiteSpace(BuildUrlBox.Text) ? "—" : BuildUrlBox.Text.Trim();
        ExportNameVal.Text = name;
        ExportUrlVal.Text = url;

        var uaMatch = UserAgentPresets.FirstOrDefault(x => x.Value == _selectedUserAgent);
        if (!string.IsNullOrEmpty(_selectedUserAgent))
        {
            ExportUserAgentVal.Text = $"User-Agent: {(string.IsNullOrEmpty(uaMatch.Label) ? "Eigen" : uaMatch.Label)}";
            ExportUserAgentVal.Visibility = Visibility.Visible;
        }
        else
        {
            ExportUserAgentVal.Visibility = Visibility.Collapsed;
        }

        RefreshIconPreview();
        ExportIconImage.Source = IconPreviewImage.Source;
        var exportZoom = IconZoomSlider.Value / 100.0;
        ExportIconScale.ScaleX = exportZoom;
        ExportIconScale.ScaleY = exportZoom;
        ExportIconFrame.Background = ResolveIconBgBrush();
        ExportIconFrame.CornerRadius = new CornerRadius(IconRadiusSlider.Value / 100.0 * 56.0);

        ExportActivePatchesList.Children.Clear();
        var enabled = _patches.Where(p => p.Enabled).ToList();
        ExportPatchesHeader.Text = enabled.Count > 0 ? $"Actieve patches ({enabled.Count})" : "Actieve patches";

        var cardBg = GetThemeBrush("CardBackgroundFillColorDefaultBrush", Colors.Transparent);
        var cardBorder = GetThemeBrush("CardStrokeColorDefaultBrush", Colors.Transparent);
        var secondaryFg = GetThemeBrush("TextFillColorSecondaryBrush", Colors.Gray);

        if (enabled.Count == 0)
        {
            ExportActivePatchesList.Children.Add(new Border
            {
                Background = cardBg,
                BorderBrush = cardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(18, 14, 18, 14),
                Child = new TextBlock { Text = "Geen patches ingeschakeld.", FontSize = 13, Foreground = secondaryFg },
            });
            return;
        }

        foreach (var p in enabled)
        {
            ExportActivePatchesList.Children.Add(CreatePatchCard(p, refreshExportOnToggle: true));
        }
    }

    private void BuildCategoryPills()
    {
        CategoryBar.Children.Clear();
        foreach (var cat in StoreCatalog.Categories)
        {
            var btn = new Button
            {
                Content = L10n.CategoryDisplay(cat),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(14, 6, 14, 6),
                Style = cat == _activeCategory
                    ? (Style)Application.Current.Resources["AccentButtonStyle"]
                    : (Style)Application.Current.Resources["DefaultButtonStyle"],
            };
            btn.Click += (_, _) =>
            {
                _activeCategory = cat;
                BuildCategoryPills();
                RenderCatalog();
            };
            CategoryBar.Children.Add(btn);
        }
    }

    private InstalledAppItem? FindInstalledMatch(StoreItem item) =>
        _installedApps.FirstOrDefault(a =>
            string.Equals(a.Name, item.Name, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrEmpty(a.Url) && string.Equals(a.Url.TrimEnd('/'), item.Url.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)));

    private void RenderCatalog()
    {
        AppsCatalogGrid.Items.Clear();
        var items = ActiveStoreItems.Where(i => _activeCategory == "All" || L10n.NormalizeCategory(i.Category) == _activeCategory);

        foreach (var item in items)
        {
            AppsCatalogGrid.Items.Add(CreateStoreGridTile(item));
        }
    }

    private static Color ParseAccentOrFallback(StoreItem item) =>
        TryParseHexColor(item.AccentHex, out var c) ? c : Color.FromArgb(255, 58, 74, 110);

    private Button CreateStoreGridTile(StoreItem item)
    {
        var cardBg = GetThemeBrush("CardBackgroundFillColorDefaultBrush", Colors.Transparent);
        var cardBorder = GetThemeBrush("CardStrokeColorDefaultBrush", Colors.Transparent);
        var primaryFg = GetThemeBrush("TextFillColorPrimaryBrush", Colors.White);
        var pillBg = GetThemeBrush("ControlFillColorDefaultBrush", Colors.Transparent);

        var installedMatch = FindInstalledMatch(item);
        var isStoreInstalled = IsStoreInstalled(installedMatch);
        var isBuilderInstalled = installedMatch != null && !isStoreInstalled;
        var accent = ParseAccentOrFallback(item);

        var topArea = new Border
        {
            Height = 122,
            CornerRadius = new CornerRadius(7, 7, 0, 0),
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(150, accent.R, accent.G, accent.B), Offset = 0.0 },
                    new GradientStop { Color = Color.FromArgb(45, accent.R, accent.G, accent.B), Offset = 1.0 },
                },
            },
        };
        if (!string.IsNullOrEmpty(item.IconUrl))
        {
            var img = new Image
            {
                Width = 60,
                Height = 60,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            img.Source = CreateIconSource(item.IconUrl, img, item.Url);
            topArea.Child = img;
        }

        // Compact bottom row (no "Gratis" pill!)
        var bottomGrid = new Grid { Padding = new Thickness(12, 10, 12, 10) };
        bottomGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bottomGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
        };
        titleStack.Children.Add(new TextBlock
        {
            Text = item.Name,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = primaryFg,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (item.IsOfficialSource)
        {
            titleStack.Children.Add(CreateOfficialBadge());
        }
        Grid.SetColumn(titleStack, 0);
        bottomGrid.Children.Add(titleStack);

        if (isStoreInstalled)
        {
            var pill = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Background = GetThemeBrush("AccentFillColorDefaultBrush", Colors.CornflowerBlue),
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                Child = new FontIcon
                {
                    Glyph = "\uE73E",
                    FontSize = 11,
                    Foreground = GetThemeBrush("TextOnAccentFillColorPrimaryBrush", Colors.White),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            ToolTipService.SetToolTip(pill, L10n.T("Geïnstalleerd", "Installed"));
            Grid.SetColumn(pill, 1);
            bottomGrid.Children.Add(pill);
        }
        else if (isBuilderInstalled)
        {
            var pill = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Background = pillBg,
                BorderBrush = cardBorder,
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                Child = new FontIcon
                {
                    Glyph = "\uE8AB",
                    FontSize = 11,
                    Foreground = primaryFg,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            ToolTipService.SetToolTip(pill, L10n.T("Vervangen door Store-versie", "Replace with Store version"));
            Grid.SetColumn(pill, 1);
            bottomGrid.Children.Add(pill);
        }

        var stack = new Grid();
        stack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        stack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(topArea, 0);
        Grid.SetRow(bottomGrid, 1);
        stack.Children.Add(topArea);
        stack.Children.Add(bottomGrid);

        var tileBtn = new Button
        {
            Width = 188,
            Height = 178,
            Margin = new Thickness(0, 0, 12, 12),
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Background = cardBg,
            BorderBrush = cardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Content = stack,
        };
        tileBtn.Click += (_, _) => OpenStoreDetail(item);
        return tileBtn;
    }

    private void OpenStoreDetail(StoreItem item)
    {
        _activeDetailItem = item;
        StoreDetailTitle.Text = item.Name;
        StoreDetailOfficialHost.Child = item.IsOfficialSource
            ? CreateOfficialBadge()
            : null;
        var installed = FindInstalledMatch(item);
        var runtimeVer = !string.IsNullOrWhiteSpace(installed?.RuntimeVersion) ? installed!.RuntimeVersion : "2.0.1";
        var metaParts = new List<string>
        {
            item.Author,
            L10n.CategoryDisplay(item.Category),
            $"Runtime v{runtimeVer}",
        };
        if (!string.IsNullOrWhiteSpace(item.PackageHash))
        {
            metaParts.Add($"#{item.PackageHash[..Math.Min(6, item.PackageHash.Length)]}");
        }
        StoreDetailMeta.Text = string.Join("  •  ", metaParts);
        StoreDetailDesc.Text = item.Description;
        StoreDetailIcon.Source = CreateIconSource(item.IconUrl, StoreDetailIcon, item.Url);
        StoreDetailStatusBar.IsOpen = false;

        var accent = ParseAccentOrFallback(item);
        StoreDetailHero.Background = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop { Color = Color.FromArgb(155, accent.R, accent.G, accent.B), Offset = 0.0 },
                new GradientStop { Color = Color.FromArgb(65, accent.R, accent.G, accent.B), Offset = 0.55 },
                new GradientStop { Color = Color.FromArgb(0, accent.R, accent.G, accent.B), Offset = 1.0 },
            },
        };

        StoreDetailInstallBtn.Content = GetStoreDetailActionLabel(installed);
        StoreDetailInstallBtn.IsEnabled = true;

        RenderStoreDetailPatches(item);
        ShowPage("store-detail");
    }

    private void RenderStoreDetailPatches(StoreItem item)
    {
        StoreDetailPatchesList.Children.Clear();
        var ids = new HashSet<string>(item.Patches);
        if (item.ExternalLinks) ids.Add("external-links-browser");

        var cardBg = GetThemeBrush("CardBackgroundFillColorDefaultBrush", Colors.Transparent);
        var cardBorder = GetThemeBrush("CardStrokeColorDefaultBrush", Colors.Transparent);
        var primaryFg = GetThemeBrush("TextFillColorPrimaryBrush", Colors.White);
        var secondaryFg = GetThemeBrush("TextFillColorSecondaryBrush", Colors.Gray);

        var matching = _patches.Where(p => ids.Contains(p.Id)).ToList();
        StoreDetailPatchesHeader.Text = matching.Count > 0 ? $"Geactiveerde patches ({matching.Count})" : "Geactiveerde patches";

        if (matching.Count == 0)
        {
            StoreDetailPatchesList.Children.Add(new Border
            {
                Background = cardBg,
                BorderBrush = cardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(18, 14, 18, 14),
                Child = new TextBlock { Text = "Geen standaard patches.", FontSize = 13, Foreground = secondaryFg },
            });
            return;
        }

        foreach (var p in matching)
        {
            var grid = new Grid { ColumnSpacing = 16 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(new FontIcon { Glyph = GlyphForPatch(p), FontSize = 20, Foreground = primaryFg, VerticalAlignment = VerticalAlignment.Center });

            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(new TextBlock { Text = p.Name, FontSize = 14, Foreground = primaryFg, VerticalAlignment = VerticalAlignment.Center });
            titleRow.Children.Add(CreatePatchSourceTag(p));
            if (p.Id == "rusty-scrollbars")
            {
                titleRow.Children.Add(CreateDeprecatedTag());
            }

            var info = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(titleRow);
            if (!string.IsNullOrWhiteSpace(p.Description))
            {
                info.Children.Add(new TextBlock { Text = p.Description, FontSize = 12, Foreground = secondaryFg, TextWrapping = TextWrapping.Wrap });
            }
            Grid.SetColumn(info, 1);
            grid.Children.Add(info);

            StoreDetailPatchesList.Children.Add(new Border
            {
                Background = cardBg,
                BorderBrush = cardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(18, 14, 18, 14),
                Child = grid,
            });
        }
    }

    private void StoreDetailOpenInBuilder_Click(object sender, RoutedEventArgs e)
    {
        if (_activeDetailItem != null) LoadStoreItemIntoBuild(_activeDetailItem);
    }

    private StoreItem? FindStoreMatchForInstalled(InstalledAppItem app)
    {
        if (!string.Equals(app.Source, "store", StringComparison.OrdinalIgnoreCase)) return null;
        return ActiveStoreItems.FirstOrDefault(item =>
            string.Equals(item.Name, app.Name, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrEmpty(app.Url) && string.Equals(item.Url.TrimEnd('/'), app.Url.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)));
    }

    private async Task<AppConfig> BuildStoreAppConfigAsync(StoreItem item)
    {
        var enabledIds = new HashSet<string>(item.Patches);
        if (item.ExternalLinks) enabledIds.Add("external-links-browser");
        var patches = _patches.Select(p => new PatchConfig
        {
            Id = p.Id,
            Name = p.Name,
            Description = p.Description,
            Author = p.Author,
            Version = p.Version,
            Category = p.Category,
            Source = p.Source,
            Enabled = enabledIds.Contains(p.Id),
            Matches = p.Matches,
            Css = p.Css,
            Js = p.Js,
            NetworkRules = p.NetworkRules,
        }).ToList();

        if (item.CustomPatches is { Count: > 0 })
        {
            foreach (var cp in item.CustomPatches)
            {
                if (patches.All(x => x.Id != cp.Id))
                {
                    patches.Add(new PatchConfig
                    {
                        Id = cp.Id,
                        Name = cp.Name,
                        Description = cp.Description,
                        Author = cp.Author,
                        Version = cp.Version,
                        Category = cp.Category,
                        Source = cp.Source,
                        Enabled = enabledIds.Contains(cp.Id),
                        Matches = cp.Matches,
                        Css = cp.Css,
                        Js = cp.Js,
                        NetworkRules = cp.NetworkRules,
                    });
                }
            }
        }

        var logoDataUrl = item.IconDataUrl ?? await RustyBridge.FetchFaviconDataUrlAsync(item.Url);
        return new AppConfig
        {
            Name = item.Name,
            Author = "Mica Frame",
            Url = item.Url,
            UserAgent = item.UserAgent,
            LogoDataUrl = logoDataUrl,
            SingleInstance = true,
            RememberWindowState = true,
            OpenExternalLinksInBrowser = item.ExternalLinks,
            Source = "store",
            RuntimeVersion = "2.0.1",
            PackageHash = item.PackageHash,
            Topbar = new TopbarConfig
            {
                BgColor = item.DarkCaption,
                BgColorDark = item.DarkCaption,
                BgColorLight = item.LightCaption,
            },
            Patches = patches,
            GithubRepos = item.PatchSources?.ToList() ?? new List<string>(),
        };
    }

    private void RenderHomePage()
    {
        if (HomeCategoryCardsGrid == null || HomeChangelogList == null) return;

        HomeCategoryCardsGrid.Items.Clear();
        var cats = new (string key, string glyph, Color color)[]
        {
            ("Video & Music", "\uE714", Color.FromArgb(255, 229, 57, 53)),
            ("Social", "\uE716", Color.FromArgb(255, 30, 136, 229)),
            ("Productivity", "\uE821", Color.FromArgb(255, 67, 160, 71)),
            ("AI", "\uE945", Color.FromArgb(255, 142, 36, 170)),
        };

        var primaryFg = GetThemeBrush("TextFillColorPrimaryBrush", Colors.White);
        var cardBorder = GetThemeBrush("CardStrokeColorDefaultBrush", Colors.Transparent);

        foreach (var (key, glyph, color) in cats)
        {
            var bg = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1),
                GradientStops =
                {
                    new GradientStop { Color = Color.FromArgb(135, color.R, color.G, color.B), Offset = 0.0 },
                    new GradientStop { Color = Color.FromArgb(40, color.R, color.G, color.B), Offset = 1.0 },
                },
            };

            var btn = new Button
            {
                Width = 205,
                Height = 96,
                Margin = new Thickness(0, 0, 12, 12),
                Padding = new Thickness(18, 14, 18, 14),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = bg,
                BorderBrush = cardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Content = new StackPanel
                {
                    Spacing = 8,
                    Children =
                    {
                        new FontIcon { Glyph = glyph, FontSize = 22, Foreground = primaryFg, HorizontalAlignment = HorizontalAlignment.Left },
                        new TextBlock { Text = L10n.CategoryDisplay(key), FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = primaryFg },
                    },
                },
            };
            var catKey = key;
            btn.Click += (_, _) =>
            {
                _activeCategory = catKey;
                BuildCategoryPills();
                RenderCatalog();
                ShowPage("apps", syncNav: true);
            };
            HomeCategoryCardsGrid.Items.Add(btn);
        }

        HomeChangelogList.Children.Clear();
        var secondaryFg = GetThemeBrush("TextFillColorSecondaryBrush", Colors.Gray);
        var accentFg = GetThemeBrush("AccentTextFillColorPrimaryBrush", Colors.CornflowerBlue);
        var notes = L10n.IsEn ? UpdateService.CurrentChangelogEn : UpdateService.CurrentChangelogNl;
        foreach (var note in notes)
        {
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new FontIcon { Glyph = "\uE73E", FontSize = 12, Foreground = accentFg, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0) });
            var tb = new TextBlock { Text = note, FontSize = 13, Foreground = secondaryFg, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(tb, 1);
            row.Children.Add(tb);
            HomeChangelogList.Children.Add(row);
        }
    }

    private async void StoreDetailInstall_Click(object sender, RoutedEventArgs e)
    {
        if (_activeDetailItem == null) return;
        var item = _activeDetailItem;

        var existing = FindInstalledMatch(item);
        if (IsStoreInstalled(existing))
        {
            RustyBridge.LaunchApp(existing!.ExePath);
            return;
        }

        var isReplacing = existing != null;
        StoreDetailInstallBtn.IsEnabled = false;
        StoreDetailBuilderBtn.IsEnabled = false;
        StoreInstallProgressPanel.Visibility = Visibility.Visible;
        StoreInstallProgressBar.Value = 0;

        StoreDetailInstallBtn.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new ProgressRing { Width = 14, Height = 14, IsActive = true },
                new TextBlock { Text = isReplacing ? L10n.T("Vervangen...", "Replacing...") : L10n.T("Installeren...", "Installing...") },
            },
        };

        StoreInstallProgressText.Text = L10n.T("Pakket voorbereiden...", "Preparing package...");
        StoreInstallProgressBar.Value = 15;
        await Task.Delay(550);

        StoreInstallProgressText.Text = L10n.T("Icoon & patches configureren...", "Configuring icon & patches...");
        StoreInstallProgressBar.Value = 42;
        var cfg = await BuildStoreAppConfigAsync(item);
        var (selProfileId, selMultiPrompt) = GetSelectedProfileOption(StoreDetailProfileCombo);
        cfg.ProfileId = selProfileId;
        cfg.MultiProfilePrompt = selMultiPrompt;
        await Task.Delay(550);

        StoreInstallProgressText.Text = isReplacing
            ? L10n.T("Store-versie installeren...", "Installing Store version...")
            : L10n.T("App bundelen & installeren...", "Bundling & installing app...");
        StoreInstallProgressBar.Value = 72;
        var res = await RustyBridge.InstallAsync(cfg);

        if (!res.Ok)
        {
            StoreInstallProgressPanel.Visibility = Visibility.Collapsed;
            ShowStatus(StoreDetailStatusBar, res.Message, InfoBarSeverity.Error);
            StoreDetailInstallBtn.Content = GetStoreDetailActionLabel(FindInstalledMatch(item));
            StoreDetailInstallBtn.IsEnabled = true;
            StoreDetailBuilderBtn.IsEnabled = true;
            return;
        }

        await Task.Delay(450);
        StoreInstallProgressText.Text = L10n.T("Snelkoppelingen & Windows-registratie...", "Shortcuts & Windows registration...");
        StoreInstallProgressBar.Value = 92;
        await RefreshLibraryAsync();
        await Task.Delay(500);

        StoreInstallProgressText.Text = L10n.T("Voltooid!", "Done!");
        StoreInstallProgressBar.Value = 100;
        await Task.Delay(450);

        StoreInstallProgressPanel.Visibility = Visibility.Collapsed;
        StoreDetailInstallBtn.Content = GetStoreDetailActionLabel(FindInstalledMatch(item));
        StoreDetailInstallBtn.IsEnabled = true;
        StoreDetailBuilderBtn.IsEnabled = true;
    }

    private Border CreateStoreRowCard(StoreItem item, bool flatInCard)
    {
        var defaultBg = flatInCard
            ? GetThemeBrush("SubtleFillColorTransparentBrush", Colors.Transparent)
            : GetThemeBrush("CardBackgroundFillColorDefaultBrush", Colors.Transparent);
        var hoverBg = GetThemeBrush("SubtleFillColorSecondaryBrush", Colors.Transparent);
        var borderBrush = GetThemeBrush("CardStrokeColorDefaultBrush", Colors.Transparent);
        var iconBg = GetThemeBrush("ControlFillColorDefaultBrush", Colors.Transparent);
        var ctrlBorder = GetThemeBrush("ControlStrokeColorDefaultBrush", Colors.Transparent);
        var primaryFg = GetThemeBrush("TextFillColorPrimaryBrush", Colors.White);
        var secondaryFg = GetThemeBrush("TextFillColorSecondaryBrush", Colors.Gray);

        var border = new Border
        {
            Background = defaultBg,
            BorderBrush = flatInCard ? new SolidColorBrush(Colors.Transparent) : borderBrush,
            BorderThickness = new Thickness(flatInCard ? 0 : 1),
            CornerRadius = new CornerRadius(8),
            Padding = flatInCard ? new Thickness(8, 8, 8, 8) : new Thickness(14, 12, 14, 12),
        };
        border.PointerEntered += (_, _) => border.Background = hoverBg;
        border.PointerExited += (_, _) => border.Background = defaultBg;

        var grid = new Grid { ColumnSpacing = 14 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var accent = ParseAccentOrFallback(item);
        var iconBorder = new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(46, accent.R, accent.G, accent.B)),
        };
        if (!string.IsNullOrEmpty(item.IconUrl))
        {
            var img = new Image
            {
                Width = 26,
                Height = 26,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            img.Source = CreateIconSource(item.IconUrl, img, item.Url);
            iconBorder.Child = img;
        }
        Grid.SetColumn(iconBorder, 0);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        text.Children.Add(new TextBlock { Text = item.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = primaryFg });
        text.Children.Add(new TextBlock { Text = item.Description, FontSize = 12, Foreground = secondaryFg, TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(text, 1);

        var btn = new Button
        {
            Content = "Bekijken",
            Background = iconBg,
            BorderBrush = ctrlBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(14, 5, 14, 5),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };
        btn.Click += (_, _) => OpenStoreDetail(item);
        Grid.SetColumn(btn, 2);

        grid.Children.Add(iconBorder);
        grid.Children.Add(text);
        grid.Children.Add(btn);
        border.Child = grid;
        return border;
    }

    private void LoadStoreItemIntoBuild(StoreItem item)
    {
        BuildNameBox.Text = item.Name;
        BuildUrlBox.Text = item.Url;
        BuildStoreDescBox.Text = item.Description;
        BuildStoreAuthorBox.Text = string.IsNullOrWhiteSpace(item.Author) ? "Mica Frame" : item.Author;
        SelectStoreCategory(item.Category);
        _darkCaptionColor = item.DarkCaption;
        _lightCaptionColor = item.LightCaption;
        _storeAccentColor = ParseAccentOrFallback(item);
        SyncStoreMetaColorUi();
        _selectedUserAgent = item.UserAgent;
        _selectedIconUrl = item.Url;
        _storeIconUrl = item.IconUrl;
        _customIconPath = null;
        _cachedRenderedIconDataUrl = null;
        IconSourceCombo.SelectedIndex = 0;

        if (item.PatchSources is { Count: > 0 })
        {
            foreach (var repo in item.PatchSources)
            {
                if (!string.IsNullOrWhiteSpace(repo) && !_githubRepos.Contains(repo))
                    _githubRepos.Add(repo);
            }
        }
        if (item.CustomPatches is { Count: > 0 })
        {
            foreach (var cp in item.CustomPatches)
            {
                if (_patches.All(x => x.Id != cp.Id)) _patches.Add(cp);
            }
        }

        var enableSet = new HashSet<string>(item.Patches);
        if (item.ExternalLinks) enableSet.Add("external-links-browser");
        foreach (var p in _patches)
        {
            p.Enabled = enableSet.Contains(p.Id);
        }
        UpdateExportAvailability();
        RefreshIconPreview();
        RenderPatches();
        SwitchMode("builder", "build-general");
    }

    private void TrendingStreamingHeader_Click(object sender, RoutedEventArgs e)
    {
        _activeCategory = "Video & Muziek";
        BuildCategoryPills();
        RenderCatalog();
        ShowPage("apps");
    }

    private void TrendingAppsHeader_Click(object sender, RoutedEventArgs e)
    {
        _activeCategory = "Alle";
        BuildCategoryPills();
        RenderCatalog();
        ShowPage("apps");
    }

    private bool MatchesCurrentUrl(PatchConfig p)
    {
        var url = BuildUrlBox.Text.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(url)) return false;
        return p.Matches.Any(m =>
        {
            var clean = m.Trim().ToLowerInvariant()
                .Replace("https://", "")
                .Replace("http://", "")
                .Trim('*')
                .TrimEnd('/');
            return !string.IsNullOrEmpty(clean) && url.Contains(clean);
        });
    }

    private static string GlyphForPatch(PatchConfig p)
    {
        var id = p.Id.ToLowerInvariant();
        if (id.Contains("adblock")) return "\uEA18";
        if (id.Contains("sponsor")) return "\uE893";
        if (id.Contains("youtube") || id.Contains("short") || id.Contains("video")) return "\uE768";
        if (id.Contains("scroll")) return "\uE9E9";
        if (id.Contains("copy") || id.Contains("right")) return "\uE8C8";
        if (id.Contains("external")) return "\uE8A7";
        if (id.Contains("pip")) return "\uEE49";
        if (id.Contains("fullscreen")) return "\uE740";
        return "\uE713";
    }

    // Crisp pill tags using exact Height=20 & CornerRadius=10 (no Direct2D 999 clipping glitch!)
    private static Border CreatePillTag(string text, bool accentStyle) =>
        new()
        {
            Height = 20,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(9, 0, 9, 0),
            Background = accentStyle
                ? GetThemeBrush("AccentFillColorDefaultBrush", Colors.CornflowerBlue)
                : GetThemeBrush("ControlFillColorDefaultBrush", Colors.Transparent),
            BorderBrush = accentStyle
                ? new SolidColorBrush(Colors.Transparent)
                : GetThemeBrush("ControlStrokeColorDefaultBrush", Colors.Gray),
            BorderThickness = new Thickness(accentStyle ? 0 : 1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                LineHeight = 14,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = accentStyle
                    ? GetThemeBrush("TextOnAccentFillColorPrimaryBrush", Colors.White)
                    : GetThemeBrush("TextFillColorSecondaryBrush", Colors.Gray),
            },
        };

    private static bool IsStoreInstalled(InstalledAppItem? app) =>
        app != null && string.Equals(app.Source, "store", StringComparison.OrdinalIgnoreCase);

    private static string GetStoreDetailActionLabel(InstalledAppItem? app)
    {
        if (app == null) return L10n.T("Installeren", "Install");
        return IsStoreInstalled(app) ? L10n.T("Openen", "Open") : L10n.T("Vervangen", "Replace");
    }

    private static Border CreateOfficialBadge()
    {
        var badge = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(10),
            Background = GetThemeBrush("AccentFillColorDefaultBrush", Colors.CornflowerBlue),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new FontIcon
            {
                Glyph = "\uEA18",
                FontSize = 11,
                Foreground = GetThemeBrush("TextOnAccentFillColorPrimaryBrush", Colors.White),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        ToolTipService.SetToolTip(badge, L10n.T("Officieel", "Official"));
        return badge;
    }

    private static Viewbox CreateStoreBagIcon(double size, Brush stroke)
    {
        var back = CreateBrandIconPath("M8 1.5 C9.38 1.5 10.5 2.62 10.5 4 V5");
        var bag = CreateBrandIconPath("M3 5 H13 A1.2 1.2 0 0 1 14.2 6.2 V11.2 A3 3 0 0 1 11.2 14.2 H4.8 A3 3 0 0 1 1.8 11.2 V6.2 A1.2 1.2 0 0 1 3 5 Z");
        var front = CreateBrandIconPath("M5.5 6.8 V4 C5.5 2.62 6.62 1.5 8 1.5");
        back.Stroke = stroke;
        bag.Stroke = stroke;
        front.Stroke = stroke;
        var canvas = new Canvas { Width = 16, Height = 16 };
        canvas.Children.Add(back);
        canvas.Children.Add(bag);
        canvas.Children.Add(front);
        return new Viewbox { Width = size, Height = size, Child = canvas, VerticalAlignment = VerticalAlignment.Center };
    }

    private static Border CreatePatchSourceTag(PatchConfig p) =>
        string.Equals(p.Source, "builtin", StringComparison.OrdinalIgnoreCase)
            ? CreateOfficialBadge()
            : CreatePillTag("Community", accentStyle: false);

    private static Border CreateDeprecatedTag() => CreatePillTag(L10n.T("Verouderd", "Legacy"), accentStyle: false);

    private Border CreateUserAgentPatchCard()
    {
        var cardBg = GetThemeBrush("CardBackgroundFillColorDefaultBrush", Colors.Transparent);
        var cardBorder = GetThemeBrush("CardStrokeColorDefaultBrush", Colors.Transparent);
        var primaryFg = GetThemeBrush("TextFillColorPrimaryBrush", Colors.White);
        var secondaryFg = GetThemeBrush("TextFillColorSecondaryBrush", Colors.Gray);

        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new FontIcon { Glyph = "\uE774", FontSize = 20, Foreground = primaryFg, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 0) });

        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(new TextBlock { Text = "User-Agent", FontSize = 14, Foreground = primaryFg, VerticalAlignment = VerticalAlignment.Center });
        titleRow.Children.Add(CreateOfficialBadge());

        var info = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(titleRow);
        info.Children.Add(new TextBlock { Text = "Stel in als welke browser de app zich voordoet op websites.", FontSize = 12, Foreground = secondaryFg, TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(info, 1);
        grid.Children.Add(info);

        var customBox = new TextBox
        {
            PlaceholderText = "Voer een eigen User-Agent in...",
            Text = _selectedUserAgent,
            Margin = new Thickness(0, 12, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        customBox.TextChanged += (_, _) =>
        {
            if (customBox.Visibility == Visibility.Visible)
            {
                _selectedUserAgent = customBox.Text.Trim();
            }
        };

        var combo = new ComboBox { Width = 186, VerticalAlignment = VerticalAlignment.Center };
        int selectedIdx = -1;
        for (int i = 0; i < UserAgentPresets.Length; i++)
        {
            combo.Items.Add(new ComboBoxItem { Content = UserAgentPresets[i].Label, Tag = UserAgentPresets[i].Value });
            if (UserAgentPresets[i].Value == _selectedUserAgent) selectedIdx = i;
        }
        combo.Items.Add(new ComboBoxItem { Content = "Eigen...", Tag = "__custom__" });
        if (selectedIdx < 0)
        {
            selectedIdx = UserAgentPresets.Length;
            customBox.Visibility = Visibility.Visible;
        }
        combo.SelectedIndex = selectedIdx;
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is ComboBoxItem ci)
            {
                var tag = ci.Tag as string ?? "";
                if (tag == "__custom__")
                {
                    customBox.Visibility = Visibility.Visible;
                    _selectedUserAgent = customBox.Text.Trim();
                }
                else
                {
                    customBox.Visibility = Visibility.Collapsed;
                    _selectedUserAgent = tag;
                }
            }
        };
        Grid.SetColumn(combo, 2);
        grid.Children.Add(combo);

        var outer = new StackPanel();
        outer.Children.Add(grid);
        outer.Children.Add(customBox);

        return new Border
        {
            Background = cardBg,
            BorderBrush = cardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(18, 14, 18, 14),
            Child = outer,
        };
    }

    private Border CreatePatchCard(PatchConfig p, bool refreshExportOnToggle = false)
    {
        var cardBg = GetThemeBrush("CardBackgroundFillColorDefaultBrush", Colors.Transparent);
        var cardBorder = GetThemeBrush("CardStrokeColorDefaultBrush", Colors.Transparent);
        var primaryFg = GetThemeBrush("TextFillColorPrimaryBrush", Colors.White);
        var secondaryFg = GetThemeBrush("TextFillColorSecondaryBrush", Colors.Gray);

        var card = new Border
        {
            Background = cardBg,
            BorderBrush = cardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(18, 14, 18, 14),
        };

        var grid = new Grid { ColumnSpacing = 16 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var iconEl = new FontIcon
        {
            Glyph = GlyphForPatch(p),
            FontSize = 20,
            Foreground = primaryFg,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 2, 0),
        };
        Grid.SetColumn(iconEl, 0);

        var info = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(new TextBlock { Text = L10n.PatchName(p.Id, p.Name), FontSize = 14, Foreground = primaryFg, VerticalAlignment = VerticalAlignment.Center });
        titleRow.Children.Add(CreatePatchSourceTag(p));
        if (p.Id == "rusty-scrollbars")
        {
            titleRow.Children.Add(CreateDeprecatedTag());
        }
        info.Children.Add(titleRow);
        var patchDesc = L10n.PatchDesc(p.Id, p.Description);
        if (!string.IsNullOrWhiteSpace(patchDesc))
        {
            info.Children.Add(new TextBlock { Text = patchDesc, FontSize = 12, Foreground = secondaryFg, TextWrapping = TextWrapping.Wrap });
        }
        Grid.SetColumn(info, 1);

        var stateLbl = new TextBlock { Text = p.Enabled ? L10n.T("Aan", "On") : L10n.T("Uit", "Off"), FontSize = 13, Foreground = secondaryFg, VerticalAlignment = VerticalAlignment.Center };
        var sw = new ToggleSwitch { IsOn = p.Enabled, MinWidth = 0, OnContent = "", OffContent = "", Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        var localPatch = p;
        sw.Toggled += (_, _) =>
        {
            localPatch.Enabled = sw.IsOn;
            stateLbl.Text = sw.IsOn ? L10n.T("Aan", "On") : L10n.T("Uit", "Off");
            if (refreshExportOnToggle)
            {
                RenderPatches();
                UpdateExportSummary();
            }
        };
        var rightStack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Children = { stateLbl, sw } };
        Grid.SetColumn(rightStack, 2);

        grid.Children.Add(iconEl);
        grid.Children.Add(info);
        grid.Children.Add(rightStack);
        card.Child = grid;
        return card;
    }

    private void RenderPatches()
    {
        UniversalPatchesList.Children.Clear();
        SitePatchesList.Children.Clear();

        UniversalPatchesList.Children.Add(CreateUserAgentPatchCard());

        foreach (var p in _patches)
        {
            var isSiteSpecific = !string.Equals(p.Category, "universeel", StringComparison.OrdinalIgnoreCase)
                || (p.Matches.Count > 0 && !p.Matches.Any(m => m.Trim() == "*"));

            if (isSiteSpecific && !MatchesCurrentUrl(p))
            {
                p.Enabled = false;
                continue;
            }

            var card = CreatePatchCard(p);
            if (isSiteSpecific) SitePatchesList.Children.Add(card);
            else UniversalPatchesList.Children.Add(card);
        }

        SitePatchesSection.Visibility = SitePatchesList.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void AddGithubPatch_Click(object sender, RoutedEventArgs e)
    {
        var input = new TextBox { Header = "GitHub repository", PlaceholderText = "eigenaar/repo", Width = 360 };
        var dialog = new ContentDialog
        {
            Title = "Patch toevoegen",
            Content = input,
            PrimaryButtonText = "Ophalen",
            CloseButtonText = "Annuleren",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var repo = input.Text.Trim();
        if (string.IsNullOrEmpty(repo)) return;

        ShowStatus(PatchesStatusBar, $"Patches ophalen uit {repo}...", InfoBarSeverity.Informational);
        var (ok, fetched, err) = await RustyBridge.FetchGithubAsync(repo);
        if (!ok)
        {
            ShowStatus(PatchesStatusBar, err, InfoBarSeverity.Error);
            return;
        }
        if (!_githubRepos.Contains(repo)) _githubRepos.Add(repo);
        _patches.AddRange(fetched);
        RenderPatches();
        ShowStatus(PatchesStatusBar, $"{fetched.Count} patch(es) toegevoegd uit {repo}.", InfoBarSeverity.Success);
    }

    private async Task<AppConfig?> CollectConfigAsync()
    {
        var name = BuildNameBox.Text.Trim();
        var url = BuildUrlBox.Text.Trim();
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url))
        {
            ShowStatus(BuildStatusBar, "Vul minimaal een naam en website-URL in.", InfoBarSeverity.Error);
            return null;
        }
        if (!url.StartsWith("http://") && !url.StartsWith("https://")) url = "https://" + url;

        var logoDataUrl = await RenderPreviewToDataUrlAsync()
            ?? await RustyBridge.FetchFaviconDataUrlAsync(!string.IsNullOrEmpty(_selectedIconUrl) ? _selectedIconUrl : url);

        return new AppConfig
        {
            Name = name,
            Author = "Mica Frame",
            Url = url,
            UserAgent = _selectedUserAgent,
            LogoDataUrl = logoDataUrl,
            SingleInstance = true,
            RememberWindowState = true,
            OpenExternalLinksInBrowser = _patches.Any(p => p.Enabled && p.Id == "external-links-browser"),
            Source = "builder",
            RuntimeVersion = "2.0.1",
            ProfileId = GetSelectedProfileOption(ExportProfileCombo).ProfileId,
            MultiProfilePrompt = GetSelectedProfileOption(ExportProfileCombo).MultiPrompt,
            Topbar = new TopbarConfig
            {
                BgColor = _darkCaptionColor,
                BgColorDark = _darkCaptionColor,
                BgColorLight = _lightCaptionColor,
            },
            Patches = _patches,
            GithubRepos = _githubRepos,
        };
    }

    // === .mica PACKAGE EXPORT & IMPORT ===
    private async Task<string?> TryGetCurrentSvgAsync()
    {
        try
        {
            var isCustom = (IconSourceCombo?.SelectedItem as ComboBoxItem)?.Tag as string == "custom";
            if (isCustom && !string.IsNullOrEmpty(_customIconPath) &&
                _customIconPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(_customIconPath))
            {
                return await File.ReadAllTextAsync(_customIconPath);
            }
            if (!isCustom && !string.IsNullOrEmpty(_storeIconUrl) &&
                _storeIconUrl.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            {
                return await Http.GetStringAsync(_storeIconUrl);
            }
        }
        catch { }
        return null;
    }

    private async Task<string?> TryReadRawIconSourceDataUrlAsync()
    {
        try
        {
            var isCustom = (IconSourceCombo?.SelectedItem as ComboBoxItem)?.Tag as string == "custom";
            string? path = null;
            if (isCustom && !string.IsNullOrEmpty(_customIconPath) && File.Exists(_customIconPath))
            {
                path = _customIconPath;
            }
            else if (!isCustom && !string.IsNullOrEmpty(_storeIconUrl) &&
                     Uri.TryCreate(_storeIconUrl, UriKind.Absolute, out var localUri) &&
                     localUri.IsFile && File.Exists(localUri.LocalPath))
            {
                path = localUri.LocalPath;
            }

            if (!string.IsNullOrEmpty(path))
            {
                var ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".svg") return null;
                var mime = ext switch
                {
                    ".jpg" or ".jpeg" => "image/jpeg",
                    ".webp" => "image/webp",
                    ".ico" => "image/x-icon",
                    _ => "image/png",
                };
                var bytes = await File.ReadAllBytesAsync(path);
                return $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
            }
        }
        catch { }
        return null;
    }

    private async void ExportMica_Click(object sender, RoutedEventArgs e)
    {
        var name = BuildNameBox.Text.Trim();
        var url = BuildUrlBox.Text.Trim();
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url)) return;
        if (!url.StartsWith("http://") && !url.StartsWith("https://")) url = "https://" + url;

        var picker = new FileSavePicker();
        picker.FileTypeChoices.Add("Mica Frame pakket", new List<string> { ".mica" });
        picker.SuggestedFileName = name;
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var file = await picker.PickSaveFileAsync();
        if (file == null) return;

        var hasIconStyling = _iconBgColor.HasValue
            || Math.Abs(IconZoomSlider.Value - 100.0) > 0.5
            || IconRadiusSlider.Value > 0.5;
        var svg = await TryGetCurrentSvgAsync();
        var rawSourceDataUrl = await TryReadRawIconSourceDataUrlAsync();
        var pngDataUrl = await RenderPreviewToDataUrlAsync()
            ?? _cachedRenderedIconDataUrl
            ?? rawSourceDataUrl
            ?? await RustyBridge.FetchFaviconDataUrlAsync(url);

        var pkg = new MicaPackage
        {
            FormatVersion = 1,
            Name = name,
            Author = string.IsNullOrWhiteSpace(BuildStoreAuthorBox.Text) ? "Mica Frame" : BuildStoreAuthorBox.Text.Trim(),
            Url = url,
            Category = (BuildStoreCategoryCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "Productivity",
            Description = BuildStoreDescBox.Text.Trim(),
            AccentHex = $"#{_storeAccentColor.R:X2}{_storeAccentColor.G:X2}{_storeAccentColor.B:X2}",
            DarkCaption = _darkCaptionColor,
            LightCaption = _lightCaptionColor,
            UserAgent = _selectedUserAgent,
            IconSvg = svg,
            IconDataUrl = pngDataUrl,
            IconSourceDataUrl = rawSourceDataUrl,
            IconZoom = hasIconStyling ? IconZoomSlider.Value : 100.0,
            IconRadius = hasIconStyling ? IconRadiusSlider.Value : 0.0,
            IconBgHex = _iconBgColor is Color bg ? $"#{bg.R:X2}{bg.G:X2}{bg.B:X2}" : null,
            EnabledPatchIds = _patches.Where(p => p.Enabled).Select(p => p.Id).ToList(),
            CustomPatches = _patches.Where(p => !string.Equals(p.Source, "builtin", StringComparison.OrdinalIgnoreCase)).ToList(),
            PatchSources = _githubRepos.ToList(),
            GithubRepos = _githubRepos.ToList(),
        };

        var json = JsonSerializer.Serialize(pkg, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(file.Path, json);
        ShowStatus(BuildStatusBar, L10n.T($"Opgeslagen als .mica: {file.Name}", $"Saved as .mica: {file.Name}"), InfoBarSeverity.Success);
    }

    private async void ImportMica_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".mica");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var file = await picker.PickSingleFileAsync();
        if (file == null) return;

        try
        {
            var json = await File.ReadAllTextAsync(file.Path);
            var pkg = JsonSerializer.Deserialize<MicaPackage>(json);
            if (pkg == null) return;

            BuildNameBox.Text = pkg.Name;
            BuildUrlBox.Text = pkg.Url;
            BuildStoreDescBox.Text = pkg.Description ?? "";
            BuildStoreAuthorBox.Text = string.IsNullOrWhiteSpace(pkg.Author) ? "Mica Frame" : pkg.Author;
            SelectStoreCategory(pkg.Category);
            _darkCaptionColor = pkg.DarkCaption;
            _lightCaptionColor = pkg.LightCaption;
            _storeAccentColor = TryParseHexColor(pkg.AccentHex, out var ac) ? ac : Color.FromArgb(255, 58, 74, 110);
            SyncStoreMetaColorUi();
            _selectedUserAgent = pkg.UserAgent ?? "";

            var hasRawSource = !string.IsNullOrWhiteSpace(pkg.IconSourceDataUrl) || !string.IsNullOrWhiteSpace(pkg.IconSvg);
            if (hasRawSource)
            {
                IconZoomSlider.Value = Math.Clamp(pkg.IconZoom, 50, 200);
                IconRadiusSlider.Value = Math.Clamp(pkg.IconRadius, 0, 50);
                _iconBgColor = TryParseHexColor(pkg.IconBgHex, out var bg) ? bg : null;
            }
            else
            {
                // Legacy .mica where IconDataUrl already contains baked styling — avoid double transform
                IconZoomSlider.Value = 100;
                IconRadiusSlider.Value = 0;
                _iconBgColor = null;
            }
            if (_iconBgColor is Color cc) IconBgColorPicker.Color = cc;
            UpdateIconBgUi();

            var cachedIcon = CacheMicaIcon(pkg, $"builder-import-{Guid.NewGuid():N}", preferSource: true);
            _cachedRenderedIconDataUrl = pkg.IconDataUrl;
            if (!string.IsNullOrEmpty(cachedIcon))
            {
                _customIconPath = cachedIcon;
                IconSourceCombo.SelectedIndex = 1;
            }
            else
            {
                _customIconPath = null;
                IconSourceCombo.SelectedIndex = 0;
            }

            var importSources = pkg.PatchSources is { Count: > 0 } ? pkg.PatchSources : pkg.GithubRepos;
            if (importSources is { Count: > 0 })
            {
                foreach (var repo in importSources)
                {
                    if (!string.IsNullOrWhiteSpace(repo) && !_githubRepos.Contains(repo))
                        _githubRepos.Add(repo);
                }
            }
            if (pkg.CustomPatches.Count > 0)
            {
                foreach (var cp in pkg.CustomPatches)
                {
                    if (_patches.All(x => x.Id != cp.Id)) _patches.Add(cp);
                }
            }
            var enabledSet = new HashSet<string>(pkg.EnabledPatchIds);
            foreach (var p in _patches) p.Enabled = enabledSet.Contains(p.Id);

            UpdateExportAvailability();
            UpdateBuilderStoreNotice();
            RefreshIconPreview();
            RenderPatches();
        }
        catch { }
    }

    private static string? CacheMicaIcon(MicaPackage pkg, string key, bool preferSource = false)
    {
        try
        {
            Directory.CreateDirectory(CustomStoreIconsDir);
            var safe = string.Concat(key.Where(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_'));
            if (string.IsNullOrEmpty(safe)) safe = Guid.NewGuid().ToString("N");

            string? WriteDataUrl(string? dataUrl)
            {
                if (string.IsNullOrWhiteSpace(dataUrl)) return null;
                var comma = dataUrl.IndexOf(',');
                if (comma <= 0) return null;
                var header = dataUrl[..comma].ToLowerInvariant();
                var ext = header.Contains("jpeg") ? ".jpg" : header.Contains("webp") ? ".webp" : header.Contains("icon") ? ".ico" : ".png";
                var bytes = Convert.FromBase64String(dataUrl[(comma + 1)..]);
                var path = Path.Combine(CustomStoreIconsDir, $"{safe}{ext}");
                File.WriteAllBytes(path, bytes);
                return path;
            }

            if (preferSource)
            {
                if (!string.IsNullOrWhiteSpace(pkg.IconSvg))
                {
                    var svgPath = Path.Combine(CustomStoreIconsDir, $"{safe}.svg");
                    File.WriteAllText(svgPath, pkg.IconSvg);
                    return svgPath;
                }
                if (WriteDataUrl(pkg.IconSourceDataUrl) is string srcPath) return srcPath;
                if (WriteDataUrl(pkg.IconDataUrl) is string bakedPath) return bakedPath;
            }
            else
            {
                var hasIconStyling = !string.IsNullOrWhiteSpace(pkg.IconBgHex)
                    || Math.Abs(pkg.IconZoom - 100.0) > 0.5
                    || pkg.IconRadius > 0.5;
                if (hasIconStyling && WriteDataUrl(pkg.IconDataUrl) is string styledPath) return styledPath;
                if (!string.IsNullOrWhiteSpace(pkg.IconSvg))
                {
                    var svgPath = Path.Combine(CustomStoreIconsDir, $"{safe}.svg");
                    File.WriteAllText(svgPath, pkg.IconSvg);
                    return svgPath;
                }
                if (WriteDataUrl(pkg.IconDataUrl) is string pngPath) return pngPath;
            }
        }
        catch { }
        return null;
    }

    private void LoadCustomStoreItems()
    {
        _customStoreItems.Clear();
        try
        {
            Directory.CreateDirectory(CustomStoreDir);
            foreach (var f in Directory.GetFiles(CustomStoreDir, "*.mica"))
            {
                try
                {
                    var json = File.ReadAllText(f);
                    var pkg = JsonSerializer.Deserialize<MicaPackage>(json);
                    if (pkg == null || string.IsNullOrWhiteSpace(pkg.Name)) continue;
                    var key = Path.GetFileNameWithoutExtension(f);
                    var iconPath = CacheMicaIcon(pkg, key);
                    _customStoreItems.Add(new StoreItem
                    {
                        Name = pkg.Name,
                        Author = string.IsNullOrWhiteSpace(pkg.Author) ? "Mica Frame" : pkg.Author,
                        Category = string.IsNullOrWhiteSpace(pkg.Category) ? "Productiviteit" : pkg.Category,
                        Url = pkg.Url,
                        Description = pkg.Description,
                        IconUrl = iconPath != null ? new Uri(iconPath).AbsoluteUri : (FaviconUrlForSite(pkg.Url) ?? ""),
                        IconSvg = pkg.IconSvg,
                        IconDataUrl = pkg.IconDataUrl,
                        DarkCaption = pkg.DarkCaption,
                        LightCaption = pkg.LightCaption,
                        AccentHex = pkg.AccentHex,
                        UserAgent = pkg.UserAgent,
                        ExternalLinks = pkg.EnabledPatchIds.Contains("external-links-browser"),
                        PackageHash = StoreCatalog.ComputePackageHash(json),
                        Patches = pkg.EnabledPatchIds.ToArray(),
                    });
                }
                catch { }
            }
        }
        catch { }
        RenderCustomStoreList();
    }

    private void EnsureOfficialStoreSource()
    {
        _settings.StoreSources ??= new List<StoreSourceConfig>();
        foreach (var s in _settings.StoreSources)
        {
            if (s.Id != StoreCatalog.OfficialSourceId)
            {
                s.IsOfficial = false;
            }
        }
        var official = _settings.StoreSources.FirstOrDefault(s => s.Id == StoreCatalog.OfficialSourceId);
        if (official == null)
        {
            _settings.StoreSources.Insert(0, StoreCatalog.CreateOfficialSource());
        }
        else
        {
            official.IsOfficial = true;
            official.Enabled = true;
            official.Name = "Mica Frame Store";
            official.Owner = "Mica Frame";
            if (!string.Equals(official.Repo, StoreCatalog.OfficialRepo, StringComparison.OrdinalIgnoreCase))
            {
                official.Repo = StoreCatalog.OfficialRepo;
                SaveStudioSettings();
            }
            if (string.IsNullOrWhiteSpace(official.Description))
                official.Description = "De officiële Mica Frame app-catalogus met geteste en geoptimaliseerde apps.";
            _settings.StoreSources.Remove(official);
            _settings.StoreSources.Insert(0, official);
        }
    }

    private async Task RefreshStoreSourcesAsync()
    {
        EnsureOfficialStoreSource();
        var merged = new List<StoreItem>();
        foreach (var src in _settings.StoreSources.Where(s => s.Enabled).ToList())
        {
            var items = await StoreCatalog.FetchSourceAppsAsync(Http, src);
            merged.AddRange(items);
        }
        _remoteStoreItems = merged;
        RenderStoreSourcesList();
        RenderCatalog();
        UpdateBuilderStoreNotice();
    }

    private async void RefreshStoreSources_Click(object sender, RoutedEventArgs e)
    {
        ShowStatus(StoreSourcesStatusBar, "Sources worden vernieuwd...", InfoBarSeverity.Informational);
        await RefreshStoreSourcesAsync();
        ShowStatus(StoreSourcesStatusBar, $"{_remoteStoreItems.Count} app(s) geladen uit ingeschakelde sources.", InfoBarSeverity.Success);
    }

    private async void AddStoreSource_Click(object sender, RoutedEventArgs e)
    {
        var input = new TextBox
        {
            Header = "GitHub repository",
            PlaceholderText = "eigenaar/repo",
            Width = 360,
        };
        var dialog = new ContentDialog
        {
            Title = "Source toevoegen",
            Content = input,
            PrimaryButtonText = "Toevoegen",
            CloseButtonText = "Annuleren",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var repo = StoreCatalog.NormalizeRepo(input.Text);
        if (string.IsNullOrWhiteSpace(repo) || !repo.Contains('/'))
        {
            ShowStatus(StoreSourcesStatusBar, "Voer een geldige GitHub repository in (eigenaar/repo).", InfoBarSeverity.Error);
            return;
        }
        if (_settings.StoreSources.Any(s => string.Equals(StoreCatalog.NormalizeRepo(s.Repo), repo, StringComparison.OrdinalIgnoreCase)))
        {
            ShowStatus(StoreSourcesStatusBar, "Deze source is al toegevoegd.", InfoBarSeverity.Informational);
            return;
        }

        ShowStatus(StoreSourcesStatusBar, $"source.json ophalen uit {repo}...", InfoBarSeverity.Informational);
        var manifest = await StoreCatalog.FetchSourceManifestAsync(Http, repo);
        if (manifest == null)
        {
            ShowStatus(StoreSourcesStatusBar, $"Geen geldige source.json gevonden in {repo}.", InfoBarSeverity.Error);
            return;
        }

        var cfg = new StoreSourceConfig
        {
            Id = $"src-{Guid.NewGuid():N}",
            Repo = repo,
            Name = manifest.Name.Trim(),
            Owner = string.IsNullOrWhiteSpace(manifest.Owner) ? repo.Split('/')[0] : manifest.Owner.Trim(),
            Description = manifest.Description?.Trim() ?? "",
            IsOfficial = false,
            Enabled = true,
        };
        _settings.StoreSources.Add(cfg);
        SaveStudioSettings();
        await RefreshStoreSourcesAsync();
        ShowStatus(StoreSourcesStatusBar, $"Source toegevoegd: {cfg.Name}", InfoBarSeverity.Success);
    }

    private void RenderStoreSourcesList()
    {
        if (StoreSourcesList == null) return;
        EnsureOfficialStoreSource();
        StoreSourcesList.Children.Clear();

        var cardBg = GetThemeBrush("CardBackgroundFillColorDefaultBrush", Colors.Transparent);
        var cardBorder = GetThemeBrush("CardStrokeColorDefaultBrush", Colors.Transparent);
        var primaryFg = GetThemeBrush("TextFillColorPrimaryBrush", Colors.White);
        var secondaryFg = GetThemeBrush("TextFillColorSecondaryBrush", Colors.Gray);

        foreach (var src in _settings.StoreSources)
        {
            var grid = new Grid { ColumnSpacing = 16 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            grid.Children.Add(CreateStoreBagIcon(20, primaryFg));

            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(new TextBlock { Text = src.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = primaryFg, VerticalAlignment = VerticalAlignment.Center });
            if (src.IsOfficial)
            {
                titleRow.Children.Add(CreateOfficialBadge());
            }

            var info = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(titleRow);
            var sub = string.IsNullOrWhiteSpace(src.Description)
                ? $"{src.Owner}  •  {src.Repo}"
                : $"{src.Owner}  •  {src.Description}";
            info.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = secondaryFg, TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(info, 1);
            grid.Children.Add(info);

            var localSrc = src;
            var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            var stateLbl = new TextBlock { Text = localSrc.Enabled ? L10n.T("Aan", "On") : L10n.T("Uit", "Off"), FontSize = 13, Foreground = secondaryFg, VerticalAlignment = VerticalAlignment.Center };
            var toggle = new ToggleSwitch
            {
                IsOn = localSrc.IsOfficial || localSrc.Enabled,
                IsEnabled = !localSrc.IsOfficial,
                MinWidth = 0,
                OnContent = "",
                OffContent = "",
                Padding = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            toggle.Toggled += async (_, _) =>
            {
                if (localSrc.IsOfficial) return;
                localSrc.Enabled = toggle.IsOn;
                stateLbl.Text = toggle.IsOn ? L10n.T("Aan", "On") : L10n.T("Uit", "Off");
                SaveStudioSettings();
                await RefreshStoreSourcesAsync();
            };
            right.Children.Add(stateLbl);
            right.Children.Add(toggle);

            if (!localSrc.IsOfficial)
            {
                var delBtn = new Button
                {
                    Padding = new Thickness(8, 6, 8, 6),
                    CornerRadius = new CornerRadius(4),
                    Content = new FontIcon { Glyph = "\uE74D", FontSize = 14 },
                };
                ToolTipService.SetToolTip(delBtn, "Source verwijderen");
                delBtn.Click += async (_, _) =>
                {
                    _settings.StoreSources.Remove(localSrc);
                    SaveStudioSettings();
                    await RefreshStoreSourcesAsync();
                };
                right.Children.Add(delBtn);
            }

            Grid.SetColumn(right, 2);
            grid.Children.Add(right);

            StoreSourcesList.Children.Add(new Border
            {
                Background = cardBg,
                BorderBrush = cardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(18, 14, 18, 14),
                Child = grid,
            });
        }
    }

    private void RenderCustomStoreList()
    {
        if (CustomStoreItemsList == null || CustomStoreCountText == null) return;
        CustomStoreItemsList.Children.Clear();
        CustomStoreCountText.Text = _customStoreItems.Count == 0
            ? L10n.T("Nog geen eigen apps geïmporteerd.", "No custom apps imported yet.")
            : L10n.T($"{_customStoreItems.Count} eigen .mica app(s) geladen.", $"{_customStoreItems.Count} custom .mica app(s) loaded.");

        var cardBg = GetThemeBrush("CardBackgroundFillColorDefaultBrush", Colors.Transparent);
        var cardBorder = GetThemeBrush("CardStrokeColorDefaultBrush", Colors.Transparent);
        var primaryFg = GetThemeBrush("TextFillColorPrimaryBrush", Colors.White);
        var secondaryFg = GetThemeBrush("TextFillColorSecondaryBrush", Colors.Gray);

        foreach (var item in _customStoreItems)
        {
            var grid = new Grid { ColumnSpacing = 12 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = item.Name, FontSize = 14, Foreground = primaryFg });
            text.Children.Add(new TextBlock { Text = item.Url, FontSize = 12, Foreground = secondaryFg });
            grid.Children.Add(text);

            var localName = item.Name;
            var del = new Button { Content = "Verwijderen", CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 5, 12, 5) };
            del.Click += (_, _) =>
            {
                foreach (var f in Directory.GetFiles(CustomStoreDir, "*.mica"))
                {
                    try
                    {
                        var pkg = JsonSerializer.Deserialize<MicaPackage>(File.ReadAllText(f));
                        if (pkg != null && pkg.Name == localName) File.Delete(f);
                    }
                    catch { }
                }
                LoadCustomStoreItems();
                RenderCatalog();
            };
            Grid.SetColumn(del, 1);
            grid.Children.Add(del);

            CustomStoreItemsList.Children.Add(new Border
            {
                Background = cardBg,
                BorderBrush = cardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(16, 10, 16, 10),
                Child = grid,
            });
        }
    }

    private async void ImportCustomStoreMica_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".mica");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var files = await picker.PickMultipleFilesAsync();
        if (files == null || files.Count == 0) return;

        Directory.CreateDirectory(CustomStoreDir);
        foreach (var file in files)
        {
            var dest = Path.Combine(CustomStoreDir, file.Name);
            File.Copy(file.Path, dest, overwrite: true);
        }
        LoadCustomStoreItems();
        RenderCatalog();
    }

    private void ClearCustomStore_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Directory.Exists(CustomStoreDir))
            {
                foreach (var f in Directory.GetFiles(CustomStoreDir, "*.mica")) File.Delete(f);
            }
        }
        catch { }
        LoadCustomStoreItems();
        RenderCatalog();
    }

    private static Microsoft.UI.Xaml.Shapes.Path CreateBrandIconPath(string data) =>
        (Microsoft.UI.Xaml.Shapes.Path)XamlReader.Load(
            $"<Path xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Data='{data}' StrokeThickness='1.2' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' />");

    private void DeveloperModeToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings) return;
        _settings.DeveloperMode = DeveloperModeToggle.IsOn;
        SaveStudioSettings();
        ApplyDeveloperUiState();
        RenderCatalog();
    }

    private async void TestSplashScreen_Click(object sender, RoutedEventArgs e)
    {
        DevSplashTestBtn.IsEnabled = false;
        SplashWindow? splash = null;
        try
        {
            splash = new SplashWindow();
            splash.Activate();
            await Task.Delay(2000);
        }
        catch { }
        finally
        {
            try { splash?.Close(); } catch { }
            DevSplashTestBtn.IsEnabled = true;
        }
    }

    private void SettingsUpdateChannelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiReady || _loadingSettings) return;
        if (SettingsUpdateChannelCombo.SelectedItem is ComboBoxItem item && item.Tag is string ch)
        {
            _settings.UpdateChannel = ch;
            SaveStudioSettings();
            _pendingUpdate = null;
            AppUpdateBanner.IsOpen = false;
            InstallAppUpdateBtn.Visibility = Visibility.Collapsed;
            UpdateStatusText.Text = L10n.T(
                $"Kanaal ingesteld op {(ch == "dev" ? "Dev" : "Release")}. Klik op Controleren om te zoeken.",
                $"Channel set to {(ch == "dev" ? "Dev" : "Release")}. Click Check now to look for updates.");
        }
    }

    private void SettingsAutoUpdateToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_uiReady || _loadingSettings) return;
        _settings.AutoCheckUpdates = SettingsAutoUpdateToggle.IsOn;
        AutoUpdateStateText.Text = _settings.AutoCheckUpdates ? L10n.T("Aan", "On") : L10n.T("Uit", "Off");
        SaveStudioSettings();
    }

    // === LOCAL ANALYTICS & SCREEN TIME ===
    private static string AnalyticsPath => Path.Combine(SettingsDir, "analytics.json");
    private static string ProfilesPath => Path.Combine(SettingsDir, "profiles.json");
    private static string TodayKey => DateTime.UtcNow.ToString("yyyy-MM-dd");

    private static AnalyticsStore LoadAnalyticsStore()
    {
        try
        {
            if (File.Exists(AnalyticsPath))
            {
                return JsonSerializer.Deserialize<AnalyticsStore>(File.ReadAllText(AnalyticsPath)) ?? new AnalyticsStore();
            }
        }
        catch { }
        return new AnalyticsStore();
    }

    private static void SaveAnalyticsStore(AnalyticsStore store)
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            File.WriteAllText(AnalyticsPath, JsonSerializer.Serialize(store, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    private static string FormatDuration(ulong secs)
    {
        if (secs < 60) return $"{secs}s";
        var mins = secs / 60;
        if (mins < 60) return $"{mins}m";
        var hrs = mins / 60;
        var rem = mins % 60;
        return rem > 0 ? $"{hrs}u {rem}m" : $"{hrs}u";
    }

    private void ScreenTimeRefresh_Click(object sender, RoutedEventArgs e) => RenderScreenTimePage();

    private void ScreenTimeReset_Click(object sender, RoutedEventArgs e)
    {
        SaveAnalyticsStore(new AnalyticsStore());
        RenderScreenTimePage();
    }

    private void RenderScreenTimePage()
    {
        if (ScreenTimeAppsList == null || StStatTodayValue == null) return;
        var store = LoadAnalyticsStore();
        var today = TodayKey;

        ulong totalToday = 0;
        ulong totalOpens = 0;
        string topName = "—";
        ulong topSecs = 0;

        foreach (var (_, entry) in store.Apps)
        {
            var tSecs = entry.DailySeconds.TryGetValue(today, out var d) ? d : 0;
            totalToday += tSecs;
            totalOpens += entry.OpenCount;
            if (entry.TotalSeconds > topSecs)
            {
                topSecs = entry.TotalSeconds;
                topName = string.IsNullOrWhiteSpace(entry.Name) ? "App" : entry.Name;
            }
        }

        StStatTodayValue.Text = FormatDuration(totalToday);
        StStatOpensValue.Text = $"{totalOpens}×";
        StStatTopValue.Text = topName;

        ScreenTimeAppsList.Children.Clear();
        var cardBg = GetThemeBrush("CardBackgroundFillColorDefaultBrush", Colors.Transparent);
        var cardBorder = GetThemeBrush("CardStrokeColorDefaultBrush", Colors.Transparent);
        var primaryFg = GetThemeBrush("TextFillColorPrimaryBrush", Colors.White);
        var secondaryFg = GetThemeBrush("TextFillColorSecondaryBrush", Colors.Gray);

        var items = store.Apps
            .OrderByDescending(kv => kv.Value.DailySeconds.TryGetValue(today, out var d) ? d : 0)
            .ThenByDescending(kv => kv.Value.TotalSeconds)
            .ToList();

        if (items.Count == 0)
        {
            ScreenTimeAppsList.Children.Add(new Border
            {
                Background = cardBg,
                BorderBrush = cardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(18, 16, 18, 16),
                Child = new TextBlock
                {
                    Text = L10n.T(
                        "Nog geen gebruiksgegevens. Open een geïnstalleerde app om schermtijd bij te houden.",
                        "No usage data yet. Open an installed app to start tracking screen time."),
                    FontSize = 13,
                    Foreground = secondaryFg,
                    TextWrapping = TextWrapping.Wrap,
                },
            });
            return;
        }

        var limitOptions = new (uint minutes, string nl, string en)[]
        {
            (0, "Geen limiet", "No limit"),
            (15, "15 min", "15 min"),
            (30, "30 min", "30 min"),
            (45, "45 min", "45 min"),
            (60, "1 uur", "1 hour"),
            (120, "2 uur", "2 hours"),
            (180, "3 uur", "3 hours"),
        };

        foreach (var (slug, entry) in items)
        {
            var todaySecs = entry.DailySeconds.TryGetValue(today, out var d) ? d : 0;
            var grid = new Grid { ColumnSpacing = 16 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(entry.Name) ? slug : entry.Name,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = primaryFg,
            });
            var sub = L10n.T(
                $"Vandaag: {FormatDuration(todaySecs)}  •  Totaal: {FormatDuration(entry.TotalSeconds)}  •  {entry.OpenCount}× geopend",
                $"Today: {FormatDuration(todaySecs)}  •  Total: {FormatDuration(entry.TotalSeconds)}  •  Opened {entry.OpenCount}×");
            info.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = secondaryFg });

            if (entry.DailyLimitMinutes > 0)
            {
                var limitSecs = (double)entry.DailyLimitMinutes * 60.0;
                var pct = Math.Clamp((todaySecs / limitSecs) * 100.0, 0, 100);
                info.Children.Add(new ProgressBar
                {
                    Minimum = 0,
                    Maximum = 100,
                    Value = pct,
                    Height = 4,
                    Margin = new Thickness(0, 2, 0, 0),
                });
            }

            var combo = new ComboBox { Width = 140, VerticalAlignment = VerticalAlignment.Center };
            int selIdx = 0;
            for (int i = 0; i < limitOptions.Length; i++)
            {
                combo.Items.Add(new ComboBoxItem { Content = L10n.T(limitOptions[i].nl, limitOptions[i].en), Tag = limitOptions[i].minutes });
                if (limitOptions[i].minutes == entry.DailyLimitMinutes) selIdx = i;
            }
            combo.SelectedIndex = selIdx;
            var localSlug = slug;
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is ComboBoxItem ci && ci.Tag is uint mins)
                {
                    var s = LoadAnalyticsStore();
                    if (s.Apps.TryGetValue(localSlug, out var eItem))
                    {
                        eItem.DailyLimitMinutes = mins;
                        SaveAnalyticsStore(s);
                        RenderScreenTimePage();
                    }
                }
            };

            Grid.SetColumn(info, 0);
            Grid.SetColumn(combo, 1);
            grid.Children.Add(info);
            grid.Children.Add(combo);

            ScreenTimeAppsList.Children.Add(new Border
            {
                Background = cardBg,
                BorderBrush = cardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(18, 14, 18, 14),
                Child = grid,
            });
        }
    }

    // === MULTI DATA PROFILES ===
    private static List<DataProfile> LoadProfiles()
    {
        var list = new List<DataProfile>
        {
            new() { Id = "default", Name = L10n.T("Standaard", "Default") },
        };
        try
        {
            if (File.Exists(ProfilesPath))
            {
                var store = JsonSerializer.Deserialize<ProfileStore>(File.ReadAllText(ProfilesPath));
                if (store?.Profiles != null)
                {
                    foreach (var p in store.Profiles)
                    {
                        if (!string.IsNullOrWhiteSpace(p.Id) && p.Id != "default" && list.All(x => x.Id != p.Id))
                        {
                            list.Add(p);
                        }
                    }
                }
            }
        }
        catch { }
        return list;
    }

    private static void SaveProfiles(List<DataProfile> profiles)
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            var custom = profiles.Where(p => p.Id != "default").ToList();
            File.WriteAllText(ProfilesPath, JsonSerializer.Serialize(new ProfileStore { Profiles = custom }, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    private void PopulateProfileCombos()
    {
        var profiles = LoadProfiles();
        foreach (var combo in new[] { StoreDetailProfileCombo, ExportProfileCombo })
        {
            if (combo == null) continue;
            combo.Items.Clear();
            foreach (var p in profiles)
            {
                combo.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p.Id });
            }
            combo.Items.Add(new ComboBoxItem
            {
                Content = L10n.T("Kies bij opstarten", "Ask on startup"),
                Tag = "__ask__",
            });
            combo.SelectedIndex = 0;
        }
    }

    private static (string ProfileId, bool MultiPrompt) GetSelectedProfileOption(ComboBox? combo)
    {
        if (combo?.SelectedItem is ComboBoxItem ci && ci.Tag is string tag)
        {
            if (tag == "__ask__") return ("default", true);
            return (tag, false);
        }
        return ("default", false);
    }

    private void AddProfile_Click(object sender, RoutedEventArgs e) => CreateNewProfileFromBox();

    private void NewProfileNameBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter) CreateNewProfileFromBox();
    }

    private void CreateNewProfileFromBox()
    {
        var name = NewProfileNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name)) return;
        var list = LoadProfiles();
        var slug = new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        if (string.IsNullOrWhiteSpace(slug)) slug = "profiel";
        var id = slug;
        var n = 2;
        while (list.Any(p => p.Id == id)) { id = $"{slug}-{n++}"; }
        list.Add(new DataProfile { Id = id, Name = name });
        SaveProfiles(list);
        NewProfileNameBox.Text = "";
        PopulateProfileCombos();
        RenderProfilesList();
    }

    private void RenderProfilesList()
    {
        if (ProfilesListPanel == null) return;
        ProfilesListPanel.Children.Clear();
        var list = LoadProfiles();
        var cardBg = GetThemeBrush("CardBackgroundFillColorDefaultBrush", Colors.Transparent);
        var cardBorder = GetThemeBrush("CardStrokeColorDefaultBrush", Colors.Transparent);
        var primaryFg = GetThemeBrush("TextFillColorPrimaryBrush", Colors.White);
        var secondaryFg = GetThemeBrush("TextFillColorSecondaryBrush", Colors.Gray);

        foreach (var p in list)
        {
            var grid = new Grid { ColumnSpacing = 14 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            grid.Children.Add(new FontIcon { Glyph = "\uE77B", FontSize = 18, Foreground = primaryFg, VerticalAlignment = VerticalAlignment.Center });

            var info = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Text = p.Name, FontSize = 14, Foreground = primaryFg });
            info.Children.Add(new TextBlock
            {
                Text = p.Id == "default"
                    ? L10n.T("Standaardprofiel (gedeeld)", "Default profile (shared)")
                    : $"Profiles\\{p.Id}",
                FontSize = 12,
                Foreground = secondaryFg,
            });
            Grid.SetColumn(info, 1);
            grid.Children.Add(info);

            if (p.Id != "default")
            {
                var delBtn = new Button
                {
                    Content = new FontIcon { Glyph = "\uE74D", FontSize = 14 },
                    Padding = new Thickness(8, 6, 8, 6),
                    CornerRadius = new CornerRadius(4),
                    Background = new SolidColorBrush(Colors.Transparent),
                    BorderThickness = new Thickness(0),
                };
                var localId = p.Id;
                delBtn.Click += (_, _) =>
                {
                    var cur = LoadProfiles().Where(x => x.Id != localId).ToList();
                    SaveProfiles(cur);
                    PopulateProfileCombos();
                    RenderProfilesList();
                };
                Grid.SetColumn(delBtn, 2);
                grid.Children.Add(delBtn);
            }

            ProfilesListPanel.Children.Add(new Border
            {
                Background = cardBg,
                BorderBrush = cardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(18, 12, 18, 12),
                Child = grid,
            });
        }
    }

    private static bool IsAppMultiProfileEnabled(string exePath)
    {
        try
        {
            var cfgPath = Path.Combine(Path.GetDirectoryName(exePath) ?? "", "app-config.json");
            if (!File.Exists(cfgPath)) return false;
            var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(cfgPath));
            return cfg?.MultiProfilePrompt ?? false;
        }
        catch { return false; }
    }

    private static void SetAppMultiProfileEnabled(string exePath, bool enabled)
    {
        try
        {
            var cfgPath = Path.Combine(Path.GetDirectoryName(exePath) ?? "", "app-config.json");
            if (!File.Exists(cfgPath)) return;
            var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(cfgPath));
            if (cfg == null) return;
            cfg.MultiProfilePrompt = enabled;
            File.WriteAllText(cfgPath, JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    private async void CheckUpdatesBtn_Click(object sender, RoutedEventArgs e)
    {
        await CheckForAppUpdateAsync(manual: true);
    }

    private async Task CheckForAppUpdateAsync(bool manual)
    {
        CheckUpdatesBtn.IsEnabled = false;
        if (manual)
        {
            AboutLogoLoadingStoryboard.Begin();
            UpdateStatusText.Text = L10n.T("Controleren op updates...", "Checking for updates...");
        }
        try
        {
            var update = await UpdateService.CheckForUpdateAsync(_settings.UpdateChannel);
            _pendingUpdate = update;
            if (update != null)
            {
                var chLabel = update.IsPrerelease ? "Dev" : "Release";
                UpdateStatusText.Text = L10n.T(
                    $"Update beschikbaar: v{update.Version} ({chLabel})",
                    $"Update available: v{update.Version} ({chLabel})");
                InstallAppUpdateBtn.Visibility = Visibility.Visible;
                AppUpdateBanner.Title = L10n.T("Update beschikbaar", "Update available");
                AppUpdateBanner.Message = L10n.T(
                    $"Mica Frame v{update.Version} ({chLabel}) is klaar om te installeren.",
                    $"Mica Frame v{update.Version} ({chLabel}) is ready to install.");
                AppUpdateBanner.IsOpen = true;
            }
            else if (manual)
            {
                InstallAppUpdateBtn.Visibility = Visibility.Collapsed;
                AppUpdateBanner.IsOpen = false;
                UpdateStatusText.Text = L10n.T(
                    $"Je gebruikt de nieuwste versie (v{UpdateService.CurrentVersion}).",
                    $"You are up to date (v{UpdateService.CurrentVersion}).");
            }
        }
        catch (Exception ex)
        {
            if (manual)
            {
                UpdateStatusText.Text = L10n.T(
                    $"Kan niet controleren op updates: {ex.Message}",
                    $"Could not check for updates: {ex.Message}");
            }
        }
        finally
        {
            if (manual) AboutLogoLoadingStoryboard.Stop();
            CheckUpdatesBtn.IsEnabled = true;
        }
    }

    private async void InstallAppUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate == null) return;
        InstallAppUpdateBtn.IsEnabled = false;
        AppUpdateBannerBtn.IsEnabled = false;
        CheckUpdatesBtn.IsEnabled = false;
        UpdateDownloadProgress.Visibility = Visibility.Visible;
        UpdateDownloadProgress.Value = 0;
        AboutLogoLoadingStoryboard.Begin();
        try
        {
            var progress = new Progress<double>(p =>
            {
                var pct = (int)Math.Round(p * 100);
                UpdateDownloadProgress.Value = pct;
                UpdateStatusText.Text = L10n.T($"Downloaden... {pct}%", $"Downloading... {pct}%");
                AppUpdateBanner.Message = L10n.T($"Mica Frame v{_pendingUpdate.Version} downloaden... {pct}%", $"Downloading Mica Frame v{_pendingUpdate.Version}... {pct}%");
            });
            await UpdateService.DownloadAndLaunchInstallerAsync(_pendingUpdate, progress);
            UpdateDownloadProgress.Value = 100;
            UpdateStatusText.Text = L10n.T("Installer gestart!", "Installer launched!");
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = L10n.T($"Download mislukt: {ex.Message}", $"Download failed: {ex.Message}");
        }
        finally
        {
            AboutLogoLoadingStoryboard.Stop();
            InstallAppUpdateBtn.IsEnabled = true;
            AppUpdateBannerBtn.IsEnabled = true;
            CheckUpdatesBtn.IsEnabled = true;
        }
    }

    private void CustomStoreToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings) return;
        _settings.UseCustomStore = CustomStoreToggle.IsOn;
        SaveStudioSettings();
        ApplyDeveloperUiState();
        RenderCatalog();
        UpdateBuilderStoreNotice();
    }

    private async void InstallNow_Click(object sender, RoutedEventArgs e)
    {
        var cfg = await CollectConfigAsync();
        if (cfg == null) return;
        ShowStatus(BuildStatusBar, $"{cfg.Name} wordt gebouwd & geïnstalleerd...", InfoBarSeverity.Informational);
        var res = await RustyBridge.InstallAsync(cfg);
        ShowStatus(BuildStatusBar, res.Message, res.Ok ? InfoBarSeverity.Success : InfoBarSeverity.Error);
        if (res.Ok) await RefreshLibraryAsync();
    }

    private async void SaveInstaller_Click(object sender, RoutedEventArgs e)
    {
        var cfg = await CollectConfigAsync();
        if (cfg == null) return;

        var picker = new FileSavePicker();
        picker.FileTypeChoices.Add("Windows Installer", new List<string> { ".exe" });
        picker.SuggestedFileName = $"{cfg.Name}-Setup";
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));

        var file = await picker.PickSaveFileAsync();
        if (file == null) return;

        ShowStatus(BuildStatusBar, "Installer wordt opgeslagen...", InfoBarSeverity.Informational);
        var res = await RustyBridge.SaveInstallerAsync(cfg, file.Path);
        ShowStatus(BuildStatusBar, res.Message, res.Ok ? InfoBarSeverity.Success : InfoBarSeverity.Error);
    }

    private void LibrarySearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        RenderLibrary();
    }

    private async Task RefreshLibraryAsync()
    {
        _installedApps = await RustyBridge.ListInstalledAsync();
        RenderLibrary();
        RenderCatalog();
        if (_activeDetailItem != null)
        {
            StoreDetailInstallBtn.Content = GetStoreDetailActionLabel(FindInstalledMatch(_activeDetailItem));
        }
    }

    private void RenderLibrary()
    {
        var cardBg = GetThemeBrush("CardBackgroundFillColorDefaultBrush", Colors.Transparent);
        var cardBorder = GetThemeBrush("CardStrokeColorDefaultBrush", Colors.Transparent);
        var primaryFg = GetThemeBrush("TextFillColorPrimaryBrush", Colors.White);
        var secondaryFg = GetThemeBrush("TextFillColorSecondaryBrush", Colors.Gray);
        var hoverBg = GetThemeBrush("SubtleFillColorSecondaryBrush", Colors.Transparent);

        var q = LibrarySearchBox?.Text.Trim().ToLowerInvariant() ?? "";
        var filtered = _installedApps
            .Where(a => string.IsNullOrEmpty(q)
                || a.Name.ToLowerInvariant().Contains(q)
                || a.Url.ToLowerInvariant().Contains(q))
            .ToList();

        LibraryCountText.Text = filtered.Count == 1 ? "1 app" : $"{filtered.Count} apps";
        LibraryAppsList.Children.Clear();

        if (filtered.Count == 0)
        {
            LibraryAppsList.Children.Add(new TextBlock
            {
                Text = _installedApps.Count == 0
                    ? "Nog geen geïnstalleerde apps gevonden."
                    : "Geen apps gevonden voor je zoekopdracht.",
                Foreground = secondaryFg,
                Margin = new Thickness(0, 8, 0, 0),
            });
            return;
        }

        foreach (var app in filtered)
        {
            var border = new Border
            {
                Background = cardBg,
                BorderBrush = cardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(16, 12, 16, 12),
            };
            border.PointerEntered += (_, _) => border.Background = hoverBg;
            border.PointerExited += (_, _) => border.Background = cardBg;

            var grid = new Grid { ColumnSpacing = 16 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var iconHost = new Grid { Width = 40, Height = 40, VerticalAlignment = VerticalAlignment.Center };
            if (!string.IsNullOrEmpty(app.IcoPath) && File.Exists(app.IcoPath))
            {
                var img = new Image
                {
                    Width = 38,
                    Height = 38,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                iconHost.Children.Add(img);
                _ = LoadHighResAppIconAsync(app, img);
            }
            else
            {
                iconHost.Children.Add(new FontIcon { Glyph = "\uE74C", FontSize = 20, Foreground = secondaryFg });
            }
            Grid.SetColumn(iconHost, 0);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
            text.Children.Add(new TextBlock { Text = app.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = primaryFg, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock { Text = app.Url, FontSize = 12, Foreground = secondaryFg, TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(text, 1);

            var sourceLabel = string.Equals(app.Source, "store", StringComparison.OrdinalIgnoreCase) ? "Store" : "Builder";
            var typeLabel = new TextBlock { Text = $"{sourceLabel}  •  Runtime v{app.RuntimeVersion}", FontSize = 12, Foreground = secondaryFg, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(typeLabel, 2);

            var localApp = app;
            var storeMatch = FindStoreMatchForInstalled(localApp);
            var micaUpdate = storeMatch != null
                && !string.IsNullOrEmpty(storeMatch.PackageHash)
                && !string.Equals(localApp.PackageHash, storeMatch.PackageHash, StringComparison.OrdinalIgnoreCase);
            var hasUpdate = localApp.UpdateAvailable || micaUpdate;

            var primaryBtn = new Button
            {
                Width = 112,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10, 6, 10, 6),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            var menu = new MenuFlyout();

            async Task RunInlineUpdateAsync()
            {
                primaryBtn.IsEnabled = false;
                primaryBtn.Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new ProgressRing { Width = 14, Height = 14, IsActive = true },
                        new TextBlock { Text = "Updaten...", FontSize = 12, VerticalAlignment = VerticalAlignment.Center },
                    },
                };
                LibraryStatusBar.IsOpen = false;
                CliResult r;
                if (storeMatch != null)
                {
                    var cfg = await BuildStoreAppConfigAsync(storeMatch);
                    r = await RustyBridge.InstallAsync(cfg);
                }
                else
                {
                    r = await RustyBridge.UpdateAppAsync(localApp.Slug);
                }
                if (!r.Ok) ShowStatus(LibraryStatusBar, r.Message, InfoBarSeverity.Error);
                await RefreshLibraryAsync();
            }

            if (hasUpdate)
            {
                primaryBtn.Content = "Updaten";
                primaryBtn.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
                primaryBtn.Click += async (_, _) => await RunInlineUpdateAsync();

                var openItem = new MenuFlyoutItem { Text = "Openen", Icon = new FontIcon { Glyph = "\uE8A7" } };
                openItem.Click += (_, _) => RustyBridge.LaunchApp(localApp.ExePath);
                menu.Items.Add(openItem);
            }
            else
            {
                primaryBtn.Content = "Openen";
                primaryBtn.Click += (_, _) => RustyBridge.LaunchApp(localApp.ExePath);

                var updItem = new MenuFlyoutItem { Text = "Bijwerken", Icon = new FontIcon { Glyph = "\uE72C" } };
                updItem.Click += async (_, _) => await RunInlineUpdateAsync();
                menu.Items.Add(updItem);
            }

            var delItem = new MenuFlyoutItem { Text = "Verwijderen", Icon = new FontIcon { Glyph = "\uE74D" } };
            delItem.Click += async (_, _) =>
            {
                var r = await RustyBridge.UninstallAppAsync(localApp.Slug);
                if (!r.Ok) ShowStatus(LibraryStatusBar, r.Message, InfoBarSeverity.Error);
                await RefreshLibraryAsync();
            };

            var profileToggleItem = new ToggleMenuFlyoutItem
            {
                Text = L10n.T("Meerdere profielen bij opstarten", "Ask profile on startup"),
                IsChecked = IsAppMultiProfileEnabled(localApp.ExePath),
            };
            profileToggleItem.Click += (_, _) =>
            {
                SetAppMultiProfileEnabled(localApp.ExePath, profileToggleItem.IsChecked);
            };
            menu.Items.Add(profileToggleItem);
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(delItem);

            var moreBtn = new Button
            {
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(8, 6, 8, 6),
                CornerRadius = new CornerRadius(4),
                Flyout = menu,
                Content = new FontIcon { Glyph = "\uE712", FontSize = 16, Foreground = primaryFg },
            };

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { primaryBtn, moreBtn },
            };
            Grid.SetColumn(actions, 3);

            grid.Children.Add(iconHost);
            grid.Children.Add(text);
            grid.Children.Add(typeLabel);
            grid.Children.Add(actions);
            border.Child = grid;
            LibraryAppsList.Children.Add(border);
        }
    }

    private static async Task LoadHighResAppIconAsync(InstalledAppItem app, Image target)
    {
        try
        {
            if (!string.IsNullOrEmpty(app.IcoPath) && File.Exists(app.IcoPath))
            {
                var icoBytes = await File.ReadAllBytesAsync(app.IcoPath);
                if (icoBytes.Length >= 22)
                {
                    int count = BitConverter.ToUInt16(icoBytes, 4);
                    int bestSize = -1;
                    int bestOffset = 0;
                    int bestLen = 0;
                    for (int i = 0; i < count && 6 + (i + 1) * 16 <= icoBytes.Length; i++)
                    {
                        int off = 6 + i * 16;
                        int w = icoBytes[off] == 0 ? 256 : icoBytes[off];
                        int h = icoBytes[off + 1] == 0 ? 256 : icoBytes[off + 1];
                        int len = BitConverter.ToInt32(icoBytes, off + 8);
                        int dataOff = BitConverter.ToInt32(icoBytes, off + 12);
                        int sz = Math.Max(w, h);
                        if (sz > bestSize && dataOff >= 0 && len > 8 && dataOff + len <= icoBytes.Length)
                        {
                            bestSize = sz;
                            bestOffset = dataOff;
                            bestLen = len;
                        }
                    }

                    if (bestLen > 8 &&
                        icoBytes[bestOffset] == 0x89 &&
                        icoBytes[bestOffset + 1] == 0x50 &&
                        icoBytes[bestOffset + 2] == 0x4E &&
                        icoBytes[bestOffset + 3] == 0x47)
                    {
                        using var stream = new InMemoryRandomAccessStream();
                        await stream.WriteAsync(icoBytes.AsBuffer(bestOffset, bestLen));
                        stream.Seek(0);
                        var bmp = new BitmapImage();
                        await bmp.SetSourceAsync(stream);
                        target.Source = bmp;
                        return;
                    }
                }
            }

            if (!string.IsNullOrEmpty(app.ExePath))
            {
                var cfgPath = Path.Combine(Path.GetDirectoryName(app.ExePath) ?? "", "app-config.json");
                if (File.Exists(cfgPath))
                {
                    var json = await File.ReadAllTextAsync(cfgPath);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("logo_data_url", out var logoProp))
                    {
                        var dataUrl = logoProp.GetString();
                        var comma = dataUrl?.IndexOf(',') ?? -1;
                        if (dataUrl != null && comma > 0)
                        {
                            var pngBytes = Convert.FromBase64String(dataUrl[(comma + 1)..]);
                            using var stream = new InMemoryRandomAccessStream();
                            await stream.WriteAsync(pngBytes.AsBuffer());
                            stream.Seek(0);
                            var bmp = new BitmapImage();
                            await bmp.SetSourceAsync(stream);
                            target.Source = bmp;
                            return;
                        }
                    }
                }
            }

            if (!string.IsNullOrEmpty(app.IcoPath) && File.Exists(app.IcoPath))
            {
                target.Source = new BitmapImage(new Uri(app.IcoPath));
            }
        }
        catch { }
    }

    private void ApplyTheme(string theme)
    {
        if (Content is not FrameworkElement root) return;
        root.RequestedTheme = theme switch
        {
            "dark" => ElementTheme.Dark,
            "light" => ElementTheme.Light,
            _ => ElementTheme.Default,
        };
    }

    private void ApplyBackdrop(string backdrop)
    {
        SystemBackdrop = backdrop switch
        {
            "mica-alt" => new MicaBackdrop { Kind = MicaKind.BaseAlt },
            "acrylic" => new DesktopAcrylicBackdrop(),
            _ => new MicaBackdrop { Kind = MicaKind.Base },
        };
    }

    private void SettingsThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettings || SettingsThemeCombo.SelectedItem is not ComboBoxItem item) return;
        _settings.Theme = item.Tag as string ?? "default";
        ApplyTheme(_settings.Theme);
        SaveStudioSettings();
    }

    private void SettingsBackdropCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettings || SettingsBackdropCombo.SelectedItem is not ComboBoxItem item) return;
        _settings.Backdrop = item.Tag as string ?? "mica";
        ApplyBackdrop(_settings.Backdrop);
        SaveStudioSettings();
    }

    private void OpenInstallFolder_Click(object sender, RoutedEventArgs e)
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            "RustyWeb");
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
    }

    private async void UpdateAll_Click(object sender, RoutedEventArgs e)
    {
        UpdateAllBtn.IsEnabled = false;
        UpdateAllBtn.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new ProgressRing { Width = 14, Height = 14, IsActive = true },
                new TextBlock { Text = "Bijwerken...", FontSize = 13, VerticalAlignment = VerticalAlignment.Center },
            },
        };
        LibraryStatusBar.IsOpen = false;

        var failed = new List<string>();
        foreach (var app in _installedApps.ToList())
        {
            var storeMatch = FindStoreMatchForInstalled(app);
            CliResult r;
            if (storeMatch != null)
            {
                var cfg = await BuildStoreAppConfigAsync(storeMatch);
                r = await RustyBridge.InstallAsync(cfg);
            }
            else
            {
                r = await RustyBridge.UpdateAppAsync(app.Slug);
            }
            if (!r.Ok) failed.Add($"{app.Name}: {r.Message}");
        }

        await RefreshLibraryAsync();

        if (failed.Count > 0)
        {
            ShowStatus(LibraryStatusBar, string.Join(" | ", failed), InfoBarSeverity.Error);
            UpdateAllBtn.Content = "Alle apps bijwerken";
            UpdateAllBtn.IsEnabled = true;
            return;
        }

        UpdateAllBtn.Content = "Bijgewerkt";
        await Task.Delay(1200);
        UpdateAllBtn.Content = "Alle apps bijwerken";
        UpdateAllBtn.IsEnabled = true;
    }

    private static void ShowStatus(InfoBar bar, string msg, InfoBarSeverity sev)
    {
        bar.Message = msg;
        bar.Severity = sev;
        bar.IsOpen = true;
    }
}
