using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RustyStudio;

public static class StoreCatalog
{
    public const string OfficialSourceId = "official-mica-frame";
    public const string OfficialRepo = "RenevDev/Mica-Frame-Store";

    public static readonly string[] Categories = { "All", "Video & Music", "Social", "Productivity", "AI" };

    private static readonly string BuiltinIconsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RustyWeb",
        "builtin-store-icons");

    private static readonly string RemoteIconsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RustyWeb",
        "source-store-icons");

    public static readonly List<StoreItem> Items = LoadBuiltinItems();

    public static StoreSourceConfig CreateOfficialSource() => new()
    {
        Id = OfficialSourceId,
        Repo = OfficialRepo,
        Name = "Mica Frame Store",
        Owner = "Mica Frame",
        Description = "The official Mica Frame app catalog with tested and optimized web apps.",
        IsOfficial = true,
        Enabled = true,
    };

    public static string ComputePackageHash(string rawJson)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawJson));
        return Convert.ToHexString(bytes)[..12].ToLowerInvariant();
    }

    public static string NormalizeRepo(string input)
    {
        var s = input.Trim().TrimEnd('/');
        if (s.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
            s = s["https://github.com/".Length..];
        else if (s.StartsWith("http://github.com/", StringComparison.OrdinalIgnoreCase))
            s = s["http://github.com/".Length..];
        if (s.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            s = s[..^4];
        return s.Trim('/');
    }

    public static async Task<StoreSourceManifest?> FetchSourceManifestAsync(HttpClient http, string repo)
    {
        var clean = NormalizeRepo(repo);
        if (string.IsNullOrWhiteSpace(clean) || !clean.Contains('/')) return null;

        foreach (var branch in new[] { "HEAD", "main", "master" })
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"https://raw.githubusercontent.com/{clean}/{branch}/source.json");
                req.Headers.UserAgent.ParseAdd("MicaFrame/2.0.3-dev.1");
                using var resp = await http.SendAsync(req);
                if (!resp.IsSuccessStatusCode) continue;
                var json = await resp.Content.ReadAsStringAsync();
                var manifest = JsonSerializer.Deserialize<StoreSourceManifest>(json);
                if (manifest != null && !string.IsNullOrWhiteSpace(manifest.Name))
                {
                    return manifest;
                }
            }
            catch { }
        }
        return null;
    }

    public static async Task<List<StoreItem>> FetchSourceAppsAsync(HttpClient http, StoreSourceConfig source)
    {
        var result = new List<StoreItem>();
        var clean = NormalizeRepo(source.Repo);
        if (!string.IsNullOrWhiteSpace(clean) && clean.Contains('/'))
        {
            var micaUrls = new List<(string Name, string DownloadUrl)>();
            foreach (var subPath in new[] { "", "apps" })
            {
                try
                {
                    var apiUrl = string.IsNullOrEmpty(subPath)
                        ? $"https://api.github.com/repos/{clean}/contents"
                        : $"https://api.github.com/repos/{clean}/contents/{subPath}";
                    using var req = new HttpRequestMessage(HttpMethod.Get, apiUrl);
                    req.Headers.UserAgent.ParseAdd("MicaFrame/2.0.3-dev.1");
                    using var resp = await http.SendAsync(req);
                    if (!resp.IsSuccessStatusCode) continue;
                    var json = await resp.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.ValueKind != JsonValueKind.Array) continue;
                    foreach (var el in doc.RootElement.EnumerateArray())
                    {
                        var type = el.TryGetProperty("type", out var t) ? t.GetString() : null;
                        var name = el.TryGetProperty("name", out var n) ? n.GetString() : null;
                        var dl = el.TryGetProperty("download_url", out var d) ? d.GetString() : null;
                        if (type == "file" && !string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(dl) &&
                            name.EndsWith(".mica", StringComparison.OrdinalIgnoreCase))
                        {
                            micaUrls.Add((name, dl));
                        }
                    }
                }
                catch { }
            }

            foreach (var (fileName, dlUrl) in micaUrls.DistinctBy(x => x.DownloadUrl))
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, dlUrl);
                    req.Headers.UserAgent.ParseAdd("MicaFrame/2.0.3-dev.1");
                    using var resp = await http.SendAsync(req);
                    if (!resp.IsSuccessStatusCode) continue;
                    var json = await resp.Content.ReadAsStringAsync();
                    var pkg = JsonSerializer.Deserialize<MicaPackage>(json);
                    if (pkg == null || string.IsNullOrWhiteSpace(pkg.Name)) continue;

                    var key = $"{source.Id}-{Path.GetFileNameWithoutExtension(fileName)}";
                    var iconPath = CacheIcon(RemoteIconsDir, pkg, key);
                    result.Add(ToStoreItem(pkg, json, iconPath, source.Name, source.IsOfficial));
                }
                catch { }
            }
        }

        if (result.Count == 0 && source.IsOfficial)
        {
            return LoadBuiltinItems();
        }
        return result;
    }

    private static StoreItem ToStoreItem(MicaPackage pkg, string rawJson, string? iconPath, string sourceName, bool isOfficial) => new()
    {
        Name = pkg.Name,
        Author = string.IsNullOrWhiteSpace(pkg.Author) ? "Mica Frame" : pkg.Author,
        Category = L10n.NormalizeCategory(pkg.Category),
        Url = pkg.Url,
        Description = pkg.Description ?? "",
        IconUrl = iconPath != null ? new Uri(iconPath).AbsoluteUri : "",
        IconSvg = pkg.IconSvg,
        IconDataUrl = pkg.IconDataUrl,
        DarkCaption = string.IsNullOrWhiteSpace(pkg.DarkCaption) ? "#111114" : pkg.DarkCaption,
        LightCaption = string.IsNullOrWhiteSpace(pkg.LightCaption) ? "#FFFFFF" : pkg.LightCaption,
        AccentHex = string.IsNullOrWhiteSpace(pkg.AccentHex) ? "#3A4A6E" : pkg.AccentHex,
        UserAgent = pkg.UserAgent ?? "",
        ExternalLinks = pkg.EnabledPatchIds.Contains("external-links-browser"),
        PackageHash = ComputePackageHash(rawJson),
        SourceName = sourceName,
        IsOfficialSource = isOfficial,
        CustomPatches = pkg.CustomPatches ?? new(),
        PatchSources = (pkg.PatchSources is { Count: > 0 } ? pkg.PatchSources : pkg.GithubRepos) ?? new(),
        Patches = pkg.EnabledPatchIds.ToArray(),
    };

    private static List<StoreItem> LoadBuiltinItems()
    {
        var items = new List<StoreItem>();
        try
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "StorePackages");
            if (!Directory.Exists(dir)) return items;

            foreach (var file in Directory.GetFiles(dir, "*.mica").OrderBy(f => f))
            {
                try
                {
                    var json = File.ReadAllText(file);
                    var pkg = JsonSerializer.Deserialize<MicaPackage>(json);
                    if (pkg == null || string.IsNullOrWhiteSpace(pkg.Name)) continue;

                    var key = Path.GetFileNameWithoutExtension(file);
                    var iconPath = CacheIcon(BuiltinIconsDir, pkg, key);
                    items.Add(ToStoreItem(pkg, json, iconPath, "Mica Frame Store", isOfficial: true));
                }
                catch { }
            }
        }
        catch { }
        return items;
    }

    private static string? CacheIcon(string targetDir, MicaPackage pkg, string key)
    {
        try
        {
            Directory.CreateDirectory(targetDir);
            var safe = string.Concat(key.Where(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_'));
            if (string.IsNullOrEmpty(safe)) safe = Guid.NewGuid().ToString("N");

            var hasIconStyling = !string.IsNullOrWhiteSpace(pkg.IconBgHex)
                || Math.Abs(pkg.IconZoom - 100.0) > 0.5
                || pkg.IconRadius > 0.5;

            if (hasIconStyling && !string.IsNullOrWhiteSpace(pkg.IconDataUrl))
            {
                var comma = pkg.IconDataUrl.IndexOf(',');
                if (comma > 0)
                {
                    var bytes = Convert.FromBase64String(pkg.IconDataUrl[(comma + 1)..]);
                    var pngPath = Path.Combine(targetDir, $"{safe}.png");
                    File.WriteAllBytes(pngPath, bytes);
                    return pngPath;
                }
            }
            if (!string.IsNullOrWhiteSpace(pkg.IconSvg))
            {
                var svgPath = Path.Combine(targetDir, $"{safe}.svg");
                File.WriteAllText(svgPath, pkg.IconSvg);
                return svgPath;
            }
            if (!string.IsNullOrWhiteSpace(pkg.IconDataUrl))
            {
                var comma = pkg.IconDataUrl.IndexOf(',');
                if (comma > 0)
                {
                    var bytes = Convert.FromBase64String(pkg.IconDataUrl[(comma + 1)..]);
                    var pngPath = Path.Combine(targetDir, $"{safe}.png");
                    File.WriteAllBytes(pngPath, bytes);
                    return pngPath;
                }
            }
        }
        catch { }
        return null;
    }
}
