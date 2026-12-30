using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RustyStudio;

public sealed class AppUpdateInfo
{
    public string TagName { get; init; } = "";
    public string Version { get; init; } = "";
    public string Name { get; init; } = "";
    public string Body { get; init; } = "";
    public string DownloadUrl { get; init; } = "";
    public string AssetName { get; init; } = "";
    public bool IsPrerelease { get; init; }
}

public static class UpdateService
{
    public const string CurrentVersion = "2.0.3-dev.1";
    public static bool IsDevBuild => CurrentVersion.Contains("-dev", StringComparison.OrdinalIgnoreCase);

    public static readonly string[] CurrentChangelogNl =
    {
        "Vernieuwde Homepagina met categorie-kaarten die direct naar Apps filteren.",
        "Changelog op de Homepagina zodat je direct ziet wat er nieuw is in elke versie.",
        "Mooier Over-scherm met het Mica Frame-logo en download-animatie tijdens updates.",
        "Realistischere app-installatie met stap-voor-stap voortgangsbalk.",
        "DEV-badge rechtsbovenin de topbar op developer builds.",
    };

    public static readonly string[] CurrentChangelogEn =
    {
        "Redesigned Home page with category cards that jump straight to filtered Apps.",
        "Changelog card on the Home page showing what's new in the current version.",
        "Refreshed About screen with the Mica Frame logo and animated download state.",
        "More realistic app installation with step-by-step progress bar.",
        "DEV badge in the top-right titlebar on developer builds.",
    };

    public const string Repo = "RenevDev/Mica-Frame";
    private const string ReleasesApiUrl = $"https://api.github.com/repos/{Repo}/releases?per_page=15";

    private sealed class GhRelease
    {
        [JsonPropertyName("tag_name")] public string TagName { get; set; } = "";
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("body")] public string Body { get; set; } = "";
        [JsonPropertyName("draft")] public bool Draft { get; set; }
        [JsonPropertyName("prerelease")] public bool Prerelease { get; set; }
        [JsonPropertyName("assets")] public List<GhAsset> Assets { get; set; } = new();
    }

    private sealed class GhAsset
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("browser_download_url")] public string BrowserDownloadUrl { get; set; } = "";
    }

    public static async Task<AppUpdateInfo?> CheckForUpdateAsync(string channel)
    {
        var includePrerelease = string.Equals(channel, "dev", StringComparison.OrdinalIgnoreCase);

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        using var req = new HttpRequestMessage(HttpMethod.Get, ReleasesApiUrl);
        req.Headers.UserAgent.ParseAdd($"MicaFrame/{CurrentVersion}");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");

        using var resp = await http.SendAsync(req);
        if (!resp.IsSuccessStatusCode) return null;

        var json = await resp.Content.ReadAsStringAsync();
        var releases = JsonSerializer.Deserialize<List<GhRelease>>(json);
        if (releases == null || releases.Count == 0) return null;

        AppUpdateInfo? best = null;
        foreach (var rel in releases)
        {
            if (rel.Draft) continue;
            if (!includePrerelease && rel.Prerelease) continue;

            var asset = rel.Assets.FirstOrDefault(a =>
                a.Name.StartsWith("MicaFrame-Setup-", StringComparison.OrdinalIgnoreCase)
                && a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            if (asset == null || string.IsNullOrWhiteSpace(asset.BrowserDownloadUrl)) continue;

            var candidateVer = NormalizeVersion(rel.TagName);
            if (!IsNewerVersion(candidateVer, best?.Version ?? CurrentVersion)) continue;

            best = new AppUpdateInfo
            {
                TagName = rel.TagName,
                Version = candidateVer,
                Name = string.IsNullOrWhiteSpace(rel.Name) ? rel.TagName : rel.Name,
                Body = rel.Body ?? "",
                DownloadUrl = asset.BrowserDownloadUrl,
                AssetName = asset.Name,
                IsPrerelease = rel.Prerelease,
            };
        }

        return best;
    }

    public static async Task DownloadAndLaunchInstallerAsync(AppUpdateInfo update, IProgress<double>? progress = null)
    {
        var fileName = string.IsNullOrWhiteSpace(update.AssetName)
            ? $"MicaFrame-Setup-{update.Version}.exe"
            : update.AssetName;
        var tempPath = Path.Combine(Path.GetTempPath(), fileName);

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        using var req = new HttpRequestMessage(HttpMethod.Get, update.DownloadUrl);
        req.Headers.UserAgent.ParseAdd($"MicaFrame/{CurrentVersion}");

        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        resp.EnsureSuccessStatusCode();

        var totalBytes = resp.Content.Headers.ContentLength ?? -1L;
        await using var src = await resp.Content.ReadAsStreamAsync();
        await using var dst = File.Create(tempPath);

        var buffer = new byte[65536];
        long readTotal = 0;
        int read;
        while ((read = await src.ReadAsync(buffer)) > 0)
        {
            await dst.WriteAsync(buffer.AsMemory(0, read));
            readTotal += read;
            if (totalBytes > 0)
            {
                progress?.Report((double)readTotal / totalBytes);
            }
        }

        await dst.FlushAsync();
        dst.Close();

        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{tempPath}\"",
            UseShellExecute = true,
        });
    }

    public static string NormalizeVersion(string tag) => tag.Trim().TrimStart('v', 'V');

    public static bool IsNewerVersion(string candidate, string current)
    {
        var (cCore, cPre) = ParseSemVer(candidate);
        var (bCore, bPre) = ParseSemVer(current);

        for (var i = 0; i < 3; i++)
        {
            if (cCore[i] != bCore[i]) return cCore[i] > bCore[i];
        }

        if (string.IsNullOrEmpty(cPre) && string.IsNullOrEmpty(bPre)) return false;
        if (string.IsNullOrEmpty(cPre)) return true;  // stable > prerelease
        if (string.IsNullOrEmpty(bPre)) return false; // prerelease < stable
        return string.Compare(cPre, bPre, StringComparison.OrdinalIgnoreCase) > 0;
    }

    private static (int[] Core, string Pre) ParseSemVer(string v)
    {
        var clean = NormalizeVersion(v);
        var dash = clean.IndexOf('-');
        var coreStr = dash >= 0 ? clean[..dash] : clean;
        var preStr = dash >= 0 ? clean[(dash + 1)..] : "";
        var parts = coreStr.Split('.');
        var core = new int[3];
        for (var i = 0; i < 3 && i < parts.Length; i++)
        {
            int.TryParse(parts[i], out core[i]);
        }
        return (core, preStr);
    }
}
