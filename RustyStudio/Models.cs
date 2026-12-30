using System.Text.Json.Serialization;

namespace RustyStudio;

public sealed class TopbarConfig
{
    [JsonPropertyName("show_logo")] public bool ShowLogo { get; set; } = true;
    [JsonPropertyName("show_border")] public bool ShowBorder { get; set; } = true;
    [JsonPropertyName("adaptive_color")] public bool AdaptiveColor { get; set; } = false;
    [JsonPropertyName("bg_color")] public string BgColor { get; set; } = "#111114";
    [JsonPropertyName("bg_color_dark")] public string BgColorDark { get; set; } = "#111114";
    [JsonPropertyName("bg_color_light")] public string BgColorLight { get; set; } = "#FFFFFF";
    [JsonPropertyName("fg_color")] public string FgColor { get; set; } = "#F2F2F5";
    [JsonPropertyName("pip_button")] public bool PipButton { get; set; } = false;
    [JsonPropertyName("fullscreen_button")] public bool FullscreenButton { get; set; } = false;
}

public sealed class PatchConfig
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("author")] public string Author { get; set; } = "Mica Frame";
    [JsonPropertyName("version")] public string Version { get; set; } = "1.0.0";
    [JsonPropertyName("category")] public string Category { get; set; } = "universeel";
    [JsonPropertyName("source")] public string Source { get; set; } = "builtin";
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = false;
    [JsonPropertyName("matches")] public List<string> Matches { get; set; } = new() { "*" };
    [JsonPropertyName("css")] public string? Css { get; set; }
    [JsonPropertyName("js")] public string? Js { get; set; }
    [JsonPropertyName("network_rules")] public List<object> NetworkRules { get; set; } = new();
}

public sealed class AppConfig
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("author")] public string Author { get; set; } = "Mica Frame";
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    [JsonPropertyName("logo_data_url")] public string? LogoDataUrl { get; set; }
    [JsonPropertyName("logo_file")] public string? LogoFile { get; set; }
    [JsonPropertyName("user_agent")] public string UserAgent { get; set; } = "";
    [JsonPropertyName("tabs_enabled")] public bool TabsEnabled { get; set; } = false;
    [JsonPropertyName("topbar")] public TopbarConfig Topbar { get; set; } = new();
    [JsonPropertyName("single_instance")] public bool SingleInstance { get; set; } = true;
    [JsonPropertyName("remember_window_state")] public bool RememberWindowState { get; set; } = true;
    [JsonPropertyName("open_external_links_in_browser")] public bool OpenExternalLinksInBrowser { get; set; } = false;
    [JsonPropertyName("source")] public string Source { get; set; } = "builder";
    [JsonPropertyName("runtime_version")] public string RuntimeVersion { get; set; } = "2.0.1";
    [JsonPropertyName("package_hash")] public string? PackageHash { get; set; }
    [JsonPropertyName("profile_id")] public string ProfileId { get; set; } = "default";
    [JsonPropertyName("multi_profile_prompt")] public bool MultiProfilePrompt { get; set; } = false;
    [JsonPropertyName("patches")] public List<PatchConfig> Patches { get; set; } = new();
    [JsonPropertyName("github_repos")] public List<string> GithubRepos { get; set; } = new();
}

public sealed class InstalledAppItem
{
    [JsonPropertyName("slug")] public string Slug { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("author")] public string Author { get; set; } = "";
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    [JsonPropertyName("source")] public string Source { get; set; } = "builder";
    [JsonPropertyName("runtime_version")] public string RuntimeVersion { get; set; } = "1.0";
    [JsonPropertyName("package_hash")] public string? PackageHash { get; set; }
    [JsonPropertyName("update_available")] public bool UpdateAvailable { get; set; } = false;
    [JsonPropertyName("exe_path")] public string ExePath { get; set; } = "";
    [JsonPropertyName("ico_path")] public string? IcoPath { get; set; }
}

public sealed class CliResult
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = "";
}

public sealed class StoreItem
{
    public string Name { get; init; } = "";
    public string Author { get; init; } = "Mica Frame";
    public string Category { get; init; } = "Productiviteit";
    public string Url { get; init; } = "";
    public string Description { get; init; } = "";
    public string IconUrl { get; init; } = "";
    public string? IconSvg { get; init; }
    public string? IconDataUrl { get; init; }
    public string DarkCaption { get; init; } = "#111114";
    public string LightCaption { get; init; } = "#FFFFFF";
    public string AccentHex { get; init; } = "#3A4A6E";
    public string UserAgent { get; init; } = "";
    public bool Pip { get; init; }
    public bool Fullscreen { get; init; }
    public bool ExternalLinks { get; init; }
    public string PackageHash { get; init; } = "";
    public string SourceName { get; init; } = "Mica Frame Store";
    public bool IsOfficialSource { get; init; } = true;
    public List<PatchConfig> CustomPatches { get; init; } = new();
    public List<string> PatchSources { get; init; } = new();
    public string[] Patches { get; init; } = Array.Empty<string>();
}

public sealed class MicaPackage
{
    [JsonPropertyName("format_version")] public int FormatVersion { get; set; } = 1;
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("author")] public string Author { get; set; } = "Mica Frame";
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "Productiviteit";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("accent_hex")] public string AccentHex { get; set; } = "#3A4A6E";
    [JsonPropertyName("dark_caption")] public string DarkCaption { get; set; } = "#111114";
    [JsonPropertyName("light_caption")] public string LightCaption { get; set; } = "#FFFFFF";
    [JsonPropertyName("user_agent")] public string UserAgent { get; set; } = "";
    [JsonPropertyName("icon_svg")] public string? IconSvg { get; set; }
    [JsonPropertyName("icon_data_url")] public string? IconDataUrl { get; set; }
    [JsonPropertyName("icon_source_data_url")] public string? IconSourceDataUrl { get; set; }
    [JsonPropertyName("icon_zoom")] public double IconZoom { get; set; } = 100.0;
    [JsonPropertyName("icon_radius")] public double IconRadius { get; set; } = 18.0;
    [JsonPropertyName("icon_bg_hex")] public string? IconBgHex { get; set; }
    [JsonPropertyName("enabled_patch_ids")] public List<string> EnabledPatchIds { get; set; } = new();
    [JsonPropertyName("custom_patches")] public List<PatchConfig> CustomPatches { get; set; } = new();
    [JsonPropertyName("patch_sources")] public List<string> PatchSources { get; set; } = new();
    [JsonPropertyName("github_repos")] public List<string> GithubRepos { get; set; } = new();
}

public sealed class StoreSourceManifest
{
    [JsonPropertyName("format_version")] public int FormatVersion { get; set; } = 1;
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("owner")] public string Owner { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
}

public sealed class StoreSourceConfig
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("repo")] public string Repo { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("owner")] public string Owner { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("is_official")] public bool IsOfficial { get; set; } = false;
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
}

public sealed class StudioSettings
{
    [JsonPropertyName("language")] public string Language { get; set; } = "nl";
    [JsonPropertyName("developer_mode")] public bool DeveloperMode { get; set; } = false;
    [JsonPropertyName("use_custom_store")] public bool UseCustomStore { get; set; } = false;
    [JsonPropertyName("theme")] public string Theme { get; set; } = "default";
    [JsonPropertyName("backdrop")] public string Backdrop { get; set; } = "mica";
    [JsonPropertyName("update_channel")] public string UpdateChannel { get; set; } = "release";
    [JsonPropertyName("auto_check_updates")] public bool AutoCheckUpdates { get; set; } = true;
    [JsonPropertyName("store_sources")] public List<StoreSourceConfig> StoreSources { get; set; } = new();
}

public sealed class DataProfile
{
    [JsonPropertyName("id")] public string Id { get; set; } = "default";
    [JsonPropertyName("name")] public string Name { get; set; } = "Standaard";
}

public sealed class ProfileStore
{
    [JsonPropertyName("profiles")] public List<DataProfile> Profiles { get; set; } = new();
}

public sealed class AppAnalyticsEntry
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("total_seconds")] public ulong TotalSeconds { get; set; }
    [JsonPropertyName("open_count")] public ulong OpenCount { get; set; }
    [JsonPropertyName("last_opened_unix")] public ulong LastOpenedUnix { get; set; }
    [JsonPropertyName("daily_limit_minutes")] public uint DailyLimitMinutes { get; set; }
    [JsonPropertyName("bonus_date")] public string BonusDate { get; set; } = "";
    [JsonPropertyName("bonus_minutes")] public uint BonusMinutes { get; set; }
    [JsonPropertyName("daily_seconds")] public Dictionary<string, ulong> DailySeconds { get; set; } = new();
}

public sealed class AnalyticsStore
{
    [JsonPropertyName("apps")] public Dictionary<string, AppAnalyticsEntry> Apps { get; set; } = new();
}
