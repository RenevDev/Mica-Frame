namespace RustyStudio;

public static class L10n
{
    public static string CurrentLanguage { get; set; } = "nl";
    public static bool IsEn => string.Equals(CurrentLanguage, "en", StringComparison.OrdinalIgnoreCase);

    public static string T(string nl, string en) => IsEn ? en : nl;

    public static string NormalizeCategory(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Productivity";
        var s = raw.Trim().ToLowerInvariant();
        return s switch
        {
            "alle" or "all" => "All",
            "video & muziek" or "video & music" or "streaming" => "Video & Music",
            "sociaal" or "social" => "Social",
            "productiviteit" or "productivity" => "Productivity",
            "ai" => "AI",
            _ => raw.Trim(),
        };
    }

    public static string CategoryDisplay(string canonical) => NormalizeCategory(canonical) switch
    {
        "All" => T("Alle", "All"),
        "Video & Music" => T("Video & Muziek", "Video & Music"),
        "Social" => T("Sociaal", "Social"),
        "Productivity" => T("Productiviteit", "Productivity"),
        "AI" => "AI",
        _ => canonical,
    };

    public static string PatchName(string id, string fallback) => !IsEn ? fallback : id.ToLowerInvariant() switch
    {
        "rusty-adblock" => "Mica Adblock",
        "youtube-sponsorblock" => "SponsorBlock",
        "youtube-hide-shorts" => "Hide YouTube Shorts",
        "hide-scrollbars" => "Hide scrollbars",
        "rusty-scrollbars" => "Thin scrollbars",
        "enable-copy-rightclick" => "Force right-click & copy",
        "external-links-browser" => "Open external links in browser",
        "pip-mode" => "Picture-in-Picture",
        "fullscreen-mode" => "Fullscreen",
        _ => fallback,
    };

    public static string PatchDesc(string id, string fallback) => !IsEn ? fallback : id.ToLowerInvariant() switch
    {
        "rusty-adblock" => "Blocks ads and trackers at the network and page level.",
        "youtube-sponsorblock" => "Automatically skips sponsored segments on YouTube.",
        "youtube-hide-shorts" => "Hides YouTube Shorts shelves and tabs.",
        "hide-scrollbars" => "Hides visible scrollbars while keeping scrolling enabled.",
        "rusty-scrollbars" => "Legacy custom scrollbar styling.",
        "enable-copy-rightclick" => "Restores text selection and the context menu on locked pages.",
        "external-links-browser" => "Opens external links in your default Windows browser.",
        "pip-mode" => "Adds Picture-in-Picture to the titlebar menu, context menu and Ctrl+Shift+P.",
        "fullscreen-mode" => "Adds Fullscreen to the titlebar menu, context menu and F11.",
        _ => fallback,
    };
}
