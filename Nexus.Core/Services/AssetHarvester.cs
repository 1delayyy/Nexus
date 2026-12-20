using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net.Http;
using System.Net;
using System.Runtime.InteropServices;
using Nexus.Models;

namespace Nexus.Services;

/// <summary>
/// Pulls a game's displayed identity out of the install itself:
///  * icon  — the .exe's embedded icon (what the launcher/taskbar shows),
///  * art   — images the launcher has already cached on disk (e.g. NTE's
///            UserData\cache\*.png), or, for Steam games, Steam's public
///            capsule art for that app id.
///  * version — HoYo-style config.ini game_version= where present.
///
/// What this deliberately does NOT do: scrape publisher news / promo APIs or
/// unpack embedded launcher bundles (.asar / .pak / SkinRes.dll). Those are
/// Electron/CEF internals that change per launcher version, and promo feeds
/// are not a stable public API. Bundled art stays as the fallback.
/// </summary>
public sealed class AssetHarvester
{
    private static readonly string[] ArtExtensions = { ".png", ".jpg", ".jpeg", ".webp", ".bmp" };
    private static readonly string[] ArtFolders = { "cache", "resources", "art", "skin", "ui", "images", "textures", "res" };
    private static readonly string[] SteamArtFiles =
        { "library_hero.jpg", "header.jpg", "capsule_616x353.jpg", "hero_capsule.jpg" };

    private readonly HttpClient _http;
    public string CacheDir { get; }

    public AssetHarvester()
    {
        CacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nexus", "cache");
        Directory.CreateDirectory(CacheDir);
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
    }

    /// <summary>Fill in icon / art / version for a game from its installs. Returns true if anything changed.</summary>
    public bool Harvest(GameDefinition game, IReadOnlyList<DetectedInstall> installs)
    {
        bool changed = false;
        var install = installs.FirstOrDefault(i => i.LauncherExe is not null)
                      ?? installs.FirstOrDefault(i => i.GameExe is not null)
                      ?? installs.FirstOrDefault();
        if (install is null) return false;

        // Icon: prefer the launcher exe, fall back to the game exe.
        // Only replace bundled / harvested logos, never a user-set path.
        bool logoIsAuto = string.IsNullOrWhiteSpace(game.Logo)
                          || game.Logo.StartsWith("Assets\\", StringComparison.OrdinalIgnoreCase)
                          || game.Logo.Contains($"{Path.DirectorySeparatorChar}cache{Path.DirectorySeparatorChar}icons{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
        if (logoIsAuto)
        {
            var iconPath = TryExtractIcon(install.LauncherExe ?? install.GameExe, game.Id);
            if (iconPath is not null && !string.Equals(game.Logo, iconPath, StringComparison.OrdinalIgnoreCase))
            {
                game.Logo = iconPath;
                changed = true;
            }
        }

        // Art: only replace bundled / auto-harvested art, never a user-set path
        // (an absolute path in config, or anything not under Assets\).
        bool artIsAuto = game.AssetSource is "bundled" or "local-cache" or "steam-cdn"
                         || (string.IsNullOrWhiteSpace(game.AssetSource)
                             && (string.IsNullOrWhiteSpace(game.Art)
                                 || game.Art.StartsWith("Assets\\", StringComparison.OrdinalIgnoreCase)));
        if (artIsAuto)
        {
            // Try every install's local cache — the first install found
            // (registry order is arbitrary) may be a bare Steam copy with
            // no cached promo art, while another copy has it.
            string? localArt = null;
            foreach (var candidate in installs)
            {
                localArt = FindLocalArt(candidate.InstallDir);
                if (localArt is not null) break;
            }
            if (localArt is not null)
            {
                var dest = CopyToCache(localArt, Path.Combine(CacheDir, "art"), game.Id);
                if (dest is not null && !string.Equals(game.Art, dest, StringComparison.OrdinalIgnoreCase))
                {
                    game.Art = dest; game.AssetSource = "local-cache"; changed = true;
                }
            }
            else
            {
                var steamId = installs.FirstOrDefault(i => i.SteamAppId.HasValue)?.SteamAppId;
                if (steamId.HasValue)
                {
                    var steamArt = TrySteamArt(steamId.Value);
                    if (steamArt is not null && !string.Equals(game.Art, steamArt, StringComparison.OrdinalIgnoreCase))
                    {
                        game.Art = steamArt; game.AssetSource = "steam-cdn"; changed = true;
                    }
                }
            }
        }

        var version = ReadVersion(install.InstallDir);
        if (version is not null && string.IsNullOrWhiteSpace(game.Home.VersionTitle))
        {
            game.Home.VersionTitle = version;
            changed = true;
        }
        return changed;
    }

    // ---------------- icon ----------------

    private string? TryExtractIcon(string? exe, string gameId)
    {
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return null;
        var dest = Path.Combine(CacheDir, "icons", gameId + ".png");
        try
        {
            IntPtr large = IntPtr.Zero, small = IntPtr.Zero;
            if (!ExtractIconEx(exe, 0, ref large, ref small, 1) || large == IntPtr.Zero)
            {
                if (small != IntPtr.Zero) DestroyIcon(small);
                return null;
            }
            try
            {
                using var icon = Icon.FromHandle(large);
                using var bmp = icon.ToBitmap();
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                bmp.Save(dest, ImageFormat.Png);
            }
            finally { DestroyIcon(large); }
            return new FileInfo(dest).Length > 1024 ? dest : null;
        }
        catch { return null; }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool ExtractIconEx(string lpszFile, int nIconIndex, ref IntPtr phiconLarge,
        ref IntPtr phiconSmall, uint nIcons);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    // ---------------- local art ----------------

    /// <summary>Largest plausible banner in launcher cache/resource folders, or null.</summary>
    private string? FindLocalArt(string installDir)
    {
        string? best = null;
        long bestSize = 80 * 1024; // ignore thumbnails / UI sprites
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((installDir, 0));
        while (queue.Count > 0)
        {
            var (dir, depth) = queue.Dequeue();
            try
            {
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    if (!ArtExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) continue;
                    // Reject window-size images: launchers cache screenshots of
                    // their own UI (1280x720), which are not splash art.
                    // Real key art / banners are 1600px wide or more.
                    try { using var probe = new Bitmap(file); if (probe.Width < 1600) continue; }
                    catch { continue; }
                    long len = new FileInfo(file).Length;
                    if (len > bestSize) { best = file; bestSize = len; }
                }
                if (depth < 4)
                    foreach (var child in Directory.EnumerateDirectories(dir))
                    {
                        string name = Path.GetFileName(child);
                        // Descend everywhere shallowly, but only follow cache-like
                        // folders deeper — game content folders are gigabytes.
                        if (depth >= 2 && !ArtFolders.Any(f => name.Contains(f, StringComparison.OrdinalIgnoreCase))) continue;
                        queue.Enqueue((child, depth + 1));
                    }
            }
            catch { /* inaccessible */ }
        }
        return best;
    }

    // ---------------- Steam art ----------------

    private string? TrySteamArt(int appId)
    {
        // Local Steam library cache first (already downloaded by Steam itself).
        foreach (var root in SteamCacheRoots())
        {
            foreach (var file in Directory.EnumerateFiles(root, $"{appId}*", SearchOption.TopDirectoryOnly))
            {
                if (ArtExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)
                    && new FileInfo(file).Length > 20 * 1024)
                {
                    var dest = CopyToCache(file, Path.Combine(CacheDir, "art"), $"steam-{appId}");
                    if (dest is not null) return dest;
                }
            }
        }

        // Public Steam CDN pattern (no auth needed).
        foreach (var name in SteamArtFiles)
        {
            try
            {
                using var resp = _http.GetAsync($"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/{name}")
                    .GetAwaiter().GetResult();
                if (!resp.IsSuccessStatusCode) continue;
                var bytes = resp.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                if (bytes.Length < 20 * 1024) continue;
                var dir = Path.Combine(CacheDir, "art");
                Directory.CreateDirectory(dir);
                var dest = Path.Combine(dir, $"steam-{appId}.jpg");
                File.WriteAllBytes(dest, bytes);
                return dest;
            }
            catch { /* offline / CDN miss — bundled fallback stays */ }
        }
        return null;
    }

    private static IEnumerable<string> SteamCacheRoots()
    {
        foreach (var root in new[]
                 {
                     @"C:\Program Files (x86)\Steam\appcache\librarycache",
                     @"C:\Program Files (x86)\Steam\config\grid",
                     @"C:\Program Files\Steam\appcache\librarycache",
                 })
            if (Directory.Exists(root)) yield return root;
    }

    // ---------------- version ----------------

    /// <summary>HoYo launchers write game_version=… into config.ini next to the game exe.</summary>
    private static string? ReadVersion(string installDir)
    {
        try
        {
            foreach (var ini in Directory.EnumerateFiles(installDir, "config.ini", SearchOption.AllDirectories).Take(4))
            {
                foreach (var line in File.ReadLines(ini))
                {
                    if (line.TrimStart().StartsWith("game_version=", StringComparison.OrdinalIgnoreCase))
                    {
                        string v = line.Split('=', 2)[1].Trim();
                        if (v.Length > 0) return "VERSION " + v.ToUpperInvariant();
                    }
                }
            }
        }
        catch { /* ignore */ }
        return null;
    }

    private static string? CopyToCache(string source, string destDir, string baseName)
    {
        try
        {
            Directory.CreateDirectory(destDir);
            var dest = Path.Combine(destDir, baseName + Path.GetExtension(source));
            File.Copy(source, dest, true);
            return dest;
        }
        catch { return null; }
    }
}
