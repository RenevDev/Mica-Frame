using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace RustyStudio;

public static class RustyBridge
{
    private static string FindCliPath()
    {
        var baseDir = AppContext.BaseDirectory;
        var sibling = Path.Combine(baseDir, "rusty-cli.exe");
        if (File.Exists(sibling)) return sibling;

        var devRelease = @"c:\Developer\Rusty Web\v2.0\target\release\rusty-cli.exe";
        if (File.Exists(devRelease)) return devRelease;

        return "rusty-cli.exe";
    }

    private static async Task<(int Code, string Stdout, string Stderr)> RunAsync(params string[] args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = FindCliPath(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Kan rusty-cli.exe niet starten.");
        var stdout = await proc.StandardOutput.ReadToEndAsync();
        var stderr = await proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        return (proc.ExitCode, stdout.Trim(), stderr.Trim());
    }

    public static async Task<List<PatchConfig>> ListPatchesAsync()
    {
        var (code, stdout, _) = await RunAsync("list-patches");
        if (code != 0 || string.IsNullOrEmpty(stdout)) return new();
        return JsonSerializer.Deserialize<List<PatchConfig>>(stdout) ?? new();
    }

    public static async Task<List<InstalledAppItem>> ListInstalledAsync()
    {
        var (code, stdout, _) = await RunAsync("list-installed");
        if (code != 0 || string.IsNullOrEmpty(stdout)) return new();
        return JsonSerializer.Deserialize<List<InstalledAppItem>>(stdout) ?? new();
    }

    public static async Task<CliResult> InstallAsync(AppConfig config)
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"rusty_cfg_{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(config));
            var (code, stdout, stderr) = await RunAsync("install", tmp);
            if (code != 0) return new CliResult { Ok = false, Message = string.IsNullOrEmpty(stderr) ? "Installatie mislukt." : stderr };
            return JsonSerializer.Deserialize<CliResult>(stdout) ?? new CliResult { Ok = true, Message = "Geïnstalleerd." };
        }
        finally
        {
            try { File.Delete(tmp); } catch { }
        }
    }

    public static async Task<CliResult> SaveInstallerAsync(AppConfig config, string outExe)
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"rusty_cfg_{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(config));
            var (code, stdout, stderr) = await RunAsync("save-installer", tmp, outExe);
            if (code != 0) return new CliResult { Ok = false, Message = string.IsNullOrEmpty(stderr) ? "Installer opslaan mislukt." : stderr };
            return JsonSerializer.Deserialize<CliResult>(stdout) ?? new CliResult { Ok = true, Message = $"Opgeslagen: {outExe}" };
        }
        finally
        {
            try { File.Delete(tmp); } catch { }
        }
    }

    public static async Task<CliResult> UpdateAppAsync(string slug)
    {
        var (code, stdout, stderr) = await RunAsync("update", slug);
        if (code != 0) return new CliResult { Ok = false, Message = stderr };
        return JsonSerializer.Deserialize<CliResult>(stdout) ?? new CliResult { Ok = true, Message = "Bijgewerkt." };
    }

    public static async Task<CliResult> UpdateAllAsync()
    {
        var (code, stdout, stderr) = await RunAsync("update-all");
        if (code != 0 && string.IsNullOrEmpty(stdout)) return new CliResult { Ok = false, Message = stderr };
        return JsonSerializer.Deserialize<CliResult>(stdout) ?? new CliResult { Ok = true, Message = "Klaar." };
    }

    public static async Task<CliResult> UninstallAppAsync(string slug)
    {
        var (code, stdout, stderr) = await RunAsync("uninstall", slug);
        if (code != 0) return new CliResult { Ok = false, Message = stderr };
        return JsonSerializer.Deserialize<CliResult>(stdout) ?? new CliResult { Ok = true, Message = "Verwijderd." };
    }

    public static async Task<(bool Ok, List<PatchConfig> Patches, string Error)> FetchGithubAsync(string repo)
    {
        var (code, stdout, stderr) = await RunAsync("fetch-github", repo);
        if (code != 0) return (false, new(), stderr);
        var list = JsonSerializer.Deserialize<List<PatchConfig>>(stdout) ?? new();
        return (true, list, "");
    }

    public static async Task<string?> FetchFaviconDataUrlAsync(string url)
    {
        var (code, stdout, _) = await RunAsync("fetch-favicon", url);
        if (code != 0 || string.IsNullOrEmpty(stdout)) return null;
        using var doc = JsonDocument.Parse(stdout);
        return doc.RootElement.TryGetProperty("data_url", out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
    }

    public static void LaunchApp(string exePath)
    {
        if (File.Exists(exePath))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{exePath}\"",
                UseShellExecute = true,
            });
        }
    }
}
