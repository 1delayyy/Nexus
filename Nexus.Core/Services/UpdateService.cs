using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace Nexus.Services;

/// <summary>A newer Nexus release found on GitHub.</summary>
public sealed record UpdateInfo(
    string Version,
    string Tag,
    string ReleaseUrl,
    string AssetName,
    string AssetUrl,
    string? Sha256AssetUrl);

/// <summary>
/// Nexus self-updater: checks the GitHub Releases API for a newer
/// release, downloads its installer to %TEMP%, verifies the published
/// .sha256 checksum when one is attached, then runs it silently.
/// </summary>
public static class UpdateService
{
    public const string Repo = "1delayyy/Nexus";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    static UpdateService()
    {
        // GitHub's API rejects requests without a User-Agent.
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("Nexus-Updater");
    }

    /// <summary>Returns the latest release when it's newer than
    /// <paramref name="currentVersion"/>, otherwise null.</summary>
    public static async Task<UpdateInfo?> CheckAsync(string currentVersion, CancellationToken ct = default)
    {
        using var doc = await Http.GetFromJsonAsync<JsonDocument>(
            $"https://api.github.com/repos/{Repo}/releases/latest", ct)
            ?? throw new InvalidOperationException("Empty response from the GitHub API");
        if (!doc.RootElement.TryGetProperty("tag_name", out var tagEl) ||
            tagEl.ValueKind != JsonValueKind.String)
            return null;
        string tag = tagEl.GetString() ?? "";
        // Tolerate "v1.1.0" tags and "1.0.0+<commit>" build metadata.
        static string Clean(string v) => v.TrimStart('v').Split('+', '-')[0];
        if (!Version.TryParse(Clean(tag), out var latest) ||
            !Version.TryParse(Clean(currentVersion), out var current) ||
            latest <= current)
            return null;

        string releaseUrl = doc.RootElement.TryGetProperty("html_url", out var urlEl) &&
                            urlEl.ValueKind == JsonValueKind.String
            ? urlEl.GetString() ?? "" : $"https://github.com/{Repo}/releases/tag/{tag}";

        if (!doc.RootElement.TryGetProperty("assets", out var assets))
            return null;
        string? assetUrl = null, assetName = null, shaUrl = null;
        foreach (var asset in assets.EnumerateArray())
        {
            if (!asset.TryGetProperty("name", out var nameEl) ||
                !asset.TryGetProperty("browser_download_url", out var dlEl) ||
                nameEl.ValueKind != JsonValueKind.String ||
                dlEl.ValueKind != JsonValueKind.String)
                continue;
            string name = nameEl.GetString() ?? "";
            if (name.Equals($"NexusSetup-{latest}.exe", StringComparison.OrdinalIgnoreCase))
            {
                assetName = name;
                assetUrl = dlEl.GetString();
            }
            else if (name.StartsWith("NexusSetup-", StringComparison.OrdinalIgnoreCase) &&
                     name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && assetUrl is null)
            {
                assetName = name;
                assetUrl = dlEl.GetString();
            }
            if (assetUrl is not null && name.Equals(assetName + ".sha256", StringComparison.OrdinalIgnoreCase))
                shaUrl = dlEl.GetString();
        }
        if (assetUrl is null || assetName is null) return null;
        return new UpdateInfo(latest.ToString(), tag, releaseUrl, assetName, assetUrl, shaUrl);
    }

    /// <summary>Download the installer to %TEMP% and verify its checksum
    /// when the release publishes one. Returns the local installer path.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo info, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        string dest = Path.Combine(Path.GetTempPath(), info.AssetName);
        using var response = await Http.GetAsync(info.AssetUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        long? total = response.Content.Headers.ContentLength;
        await using var src = await response.Content.ReadAsStreamAsync(ct);
        await using (var dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            byte[] buffer = new byte[81920];
            long read = 0;
            int n;
            while ((n = await src.ReadAsync(buffer, ct)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, n), ct);
                read += n;
                if (progress is not null && total.HasValue && total.Value > 0)
                    progress.Report(100.0 * read / total.Value);
            }
        }

        if (!string.IsNullOrWhiteSpace(info.Sha256AssetUrl))
        {
            string expected = (await Http.GetStringAsync(info.Sha256AssetUrl, ct)).Split(' ', '\t', '\r', '\n')[0];
            using var sha = SHA256.Create();
            string actual = Convert.ToHexString(await sha.ComputeHashAsync(File.OpenRead(dest), ct));
            if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(dest); } catch { }
                throw new InvalidDataException("The downloaded installer failed its checksum verification and was discarded.");
            }
        }
        return dest;
    }

    /// <summary>Run the downloaded installer silently. Inno Setup restarts
    /// the running application after a successful install.</summary>
    public static void Install(string installerPath)
    {
        Process.Start(new ProcessStartInfo(installerPath)
        {
            Arguments = "/SILENT",
            UseShellExecute = true,
        })?.Dispose();
    }
}
