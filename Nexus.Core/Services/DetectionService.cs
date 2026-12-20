using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Nexus.Services;

/// <summary>One physical install of a detected game (standalone folder, Steam library, Epic, …).</summary>
public sealed class DetectedInstall
{
    public required string InstallDir { get; init; }
    public string? LauncherExe { get; init; }
    public string? GameExe { get; init; }
    public int? SteamAppId { get; init; }
    /// <summary>Where this install was found, e.g. "Registry", "Steam", "Known root".</summary>
    public required string Source { get; init; }
}

public sealed class DetectedGame
{
    public required GameSignature Signature { get; init; }
    public List<DetectedInstall> Installs { get; } = new();
}

/// <summary>
/// Finds installed gacha launchers on this PC. Sources, in order:
/// 1. Windows uninstall registry (DisplayName / Publisher / InstallLocation).
/// 2. Steam: libraryfolders.vdf + appmanifest_*.acf, matched by Steam app id.
/// 3. Known game-hub roots (D:\games, D:\Epic Games, Steam "common" dirs, …)
///    scanned shallowly for signature folder names / executable names.
///
/// Deliberately NOT done: guessing from arbitrary *.exe files, or adding
/// every Steam game. Only titles in <see cref="GameSignatures"/> are detected.
/// </summary>
public static class DetectionService
{
    public static IReadOnlyList<DetectedGame> Scan()
    {
        var byId = new Dictionary<string, DetectedGame>(StringComparer.OrdinalIgnoreCase);

        void Add(GameSignature sig, DetectedInstall install)
        {
            if (!byId.TryGetValue(sig.Id, out var game))
            {
                game = new DetectedGame { Signature = sig };
                byId[sig.Id] = game;
            }
            // De-dupe: same Steam app, same folder, or the same launcher/game
            // exe seen via a different source (registry vs. folder scan).
            bool dup = game.Installs.Any(i =>
                (install.SteamAppId.HasValue && i.SteamAppId == install.SteamAppId) ||
                string.Equals(Normalize(i.InstallDir), Normalize(install.InstallDir), StringComparison.OrdinalIgnoreCase) ||
                (install.GameExe is not null && string.Equals(i.GameExe, install.GameExe, StringComparison.OrdinalIgnoreCase)) ||
                (install.LauncherExe is not null && string.Equals(i.LauncherExe, install.LauncherExe, StringComparison.OrdinalIgnoreCase)));
            if (!dup) game.Installs.Add(install);
        }

        // Each source is best-effort: a denied registry key, unreadable
        // libraryfolders.vdf or locked steamapps folder must not abort
        // detection (or startup) — the other sources still run.
        try { ScanRegistry(Add); } catch { /* registry unavailable */ }
        try { ScanSteam(Add); } catch { /* Steam unavailable */ }
        try { ScanKnownRoots(Add); } catch { /* known roots unavailable */ }

        return byId.Values.OrderBy(g => g.Signature.Name).ToList();
    }

    // ---------------- Registry ----------------

    private static void ScanRegistry(Action<GameSignature, DetectedInstall> add)
    {
        var keys = new[]
        {
            @"Software\Microsoft\Windows\CurrentVersion\Uninstall",
            @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
        };
        var hives = new[] { Registry.LocalMachine, Registry.CurrentUser };

        foreach (var hive in hives)
        foreach (var path in keys)
        {
            RegistryKey? root;
            try { root = hive.OpenSubKey(path); } catch { continue; }
            using (root)
            {
            if (root is null) continue;
            foreach (var subName in root.GetSubKeyNames())
            {
                using var k = root.OpenSubKey(subName);
                var displayName = k?.GetValue("DisplayName") as string ?? "";
                var publisher = k?.GetValue("Publisher") as string ?? "";
                var installDir = k?.GetValue("InstallLocation") as string ?? "";
                if (string.IsNullOrWhiteSpace(installDir) || !Directory.Exists(installDir)) continue;

                foreach (var sig in GameSignatures.All)
                {
                    bool nameHit = sig.NameKeywords.Any(kw => displayName.Contains(kw, StringComparison.OrdinalIgnoreCase));
                    bool pubHit = !string.IsNullOrWhiteSpace(publisher)
                                  && sig.Publishers.Any(p => publisher.Contains(p, StringComparison.OrdinalIgnoreCase));
                    if (!nameHit && !pubHit) continue;

                    var (launcher, gameExe) = ResolveExes(installDir, sig);
                    if (launcher is null && gameExe is null) continue; // registry entry without the files
                    add(sig, new DetectedInstall
                    {
                        InstallDir = installDir, LauncherExe = launcher, GameExe = gameExe, Source = "Registry",
                    });
                    break; // one signature per registry entry
                }
            }
            }
        }
    }

    // ---------------- Steam ----------------

    private static IEnumerable<string> SteamRoots()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
        {
            if (k?.GetValue("SteamPath") is string p && Directory.Exists(p)) roots.Add(p);
        }
        foreach (var candidate in new[]
                 {
                     @"C:\Program Files (x86)\Steam", @"C:\Program Files\Steam",
                     @"D:\Steam", @"D:\SteamLibrary", @"D:\SteamLibrary2",
                 })
            if (Directory.Exists(candidate)) roots.Add(candidate);
        if (roots.Count == 0) yield break;

        // libraryfolders.vdf lists additional library roots under the main install.
        foreach (var root in roots.ToArray())
        {
            var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
            {
                string vdfText;
                try { vdfText = File.ReadAllText(vdf); } catch { continue; }
                foreach (Match m in Regex.Matches(vdfText, "\"path\"\\s*\"([^\"]+)\""))
                    if (Directory.Exists(m.Groups[1].Value)) roots.Add(m.Groups[1].Value);
            }
        }
        foreach (var root in roots) yield return root;
    }

    private static void ScanSteam(Action<GameSignature, DetectedInstall> add)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in SteamRoots())
        {
            var steamapps = Path.Combine(root, "steamapps");
            if (!Directory.Exists(steamapps) || !seen.Add(steamapps)) continue;
            IEnumerable<string> acfs;
            try { acfs = Directory.EnumerateFiles(steamapps, "appmanifest_*.acf").ToList(); }
            catch { continue; }
            foreach (var acf in acfs)
            {
                string text;
                try { text = File.ReadAllText(acf); } catch { continue; }
                var appIdM = Regex.Match(text, "\"appid\"\\s*\"(\\d+)\"");
                var dirM = Regex.Match(text, "\"installdir\"\\s*\"([^\"]+)\"");
                if (!appIdM.Success || !dirM.Success) continue;
                if (!int.TryParse(appIdM.Groups[1].Value, out int appId)) continue;

                var sig = GameSignatures.All.FirstOrDefault(s => s.SteamAppIds.Contains(appId));
                if (sig is null) continue;

                var installDir = Path.Combine(steamapps, "common", dirM.Groups[1].Value);
                if (!Directory.Exists(installDir)) continue;
                var (launcher, gameExe) = ResolveExes(installDir, sig);
                add(sig, new DetectedInstall
                {
                    InstallDir = installDir, LauncherExe = launcher, GameExe = gameExe,
                    SteamAppId = appId, Source = "Steam",
                });
            }
        }
    }

    // ---------------- Known roots ----------------

    private static void ScanKnownRoots(Action<GameSignature, DetectedInstall> add)
    {
        var roots = new List<(string Path, int Depth)>
        {
            (@"D:\games", 2),
            (@"D:\Epic Games", 2),
            (@"C:\Program Files\Netmarble", 2),
            (@"D:\", 1), // immediate children only: e.g. D:\Neverness To Everness
        };
        foreach (var steamRoot in SteamRoots())
            roots.Add((Path.Combine(steamRoot, "steamapps", "common"), 1));

        var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (root, depth) in roots)
        {
            if (!Directory.Exists(root)) continue;
            foreach (var dir in EnumerateDirs(root, depth))
            {
                // A matched install covers its subfolders (e.g. a launcher
                // version subdir) — don't report those as separate installs.
                if (matched.Any(m => dir.StartsWith(m.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))) continue;
                foreach (var sig in GameSignatures.All)
                {
                    if (!IsLikelyInstall(dir, sig)) continue;
                    var (launcher, gameExe) = ResolveExes(dir, sig);
                    if (launcher is null && gameExe is null) continue;
                    matched.Add(Normalize(dir));
                    add(sig, new DetectedInstall
                    {
                        InstallDir = dir, LauncherExe = launcher, GameExe = gameExe, Source = "Known root",
                    });
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Cheap evidence test before the fuller exe resolve. A bare
    /// "launcher.exe" proves nothing (War Thunder, Wallpaper Engine, … all
    /// have one), so it only counts when the folder name also matches.
    /// Distinctive launcher/game exe names count on their own.
    /// </summary>
    private static bool IsLikelyInstall(string dir, GameSignature sig)
    {
        string name = Path.GetFileName(dir.TrimEnd('\\'));
        if (sig.NameKeywords.Any(kw => name.Contains(kw, StringComparison.OrdinalIgnoreCase))) return true;
        try
        {
            foreach (var file in Directory.GetFiles(dir))
            {
                string fn = Path.GetFileName(file);
                if (sig.GameExeNames.Contains(fn, StringComparer.OrdinalIgnoreCase)) return true;
                if (sig.LauncherExeNames.Contains(fn, StringComparer.OrdinalIgnoreCase)
                    && !string.Equals(fn, "launcher.exe", StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        catch { /* inaccessible folder */ }
        return false;
    }

    /// <summary>Find the launcher / game exe anywhere within 3 levels of the install dir.</summary>
    private static (string? Launcher, string? Game) ResolveExes(string installDir, GameSignature sig)
    {
        string? launcher = null, game = null;
        try
        {
            var files = EnumerateFilesBounded(installDir, 3).ToList();
            foreach (var f in files)
            {
                string fn = Path.GetFileName(f);
                if (launcher is null && sig.LauncherExeNames.Contains(fn, StringComparer.OrdinalIgnoreCase)) launcher = f;
                if (game is null && sig.GameExeNames.Contains(fn, StringComparer.OrdinalIgnoreCase)) game = f;
                if (launcher is not null && game is not null) break;
            }
        }
        catch { /* locked / inaccessible subtree */ }
        return (launcher, game);
    }

    private static IEnumerable<string> EnumerateDirs(string root, int maxDepth)
    {
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((root, 0));
        while (queue.Count > 0)
        {
            var (dir, depth) = queue.Dequeue();
            if (depth >= maxDepth) continue;
            string[] children;
            try { children = Directory.GetDirectories(dir); } catch { continue; }
            foreach (var child in children)
            {
                yield return child;
                queue.Enqueue((child, depth + 1));
            }
        }
    }

    /// <summary>Files within <paramref name="maxDepth"/> folders below root (does not descend deeper).</summary>
    private static IEnumerable<string> EnumerateFilesBounded(string root, int maxDepth)
    {
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((root, 0));
        while (queue.Count > 0)
        {
            var (dir, depth) = queue.Dequeue();
            string[] files, children = Array.Empty<string>();
            try
            {
                files = Directory.GetFiles(dir);
                if (depth < maxDepth) children = Directory.GetDirectories(dir);
            }
            catch { continue; }
            foreach (var file in files) yield return file;
            foreach (var child in children) queue.Enqueue((child, depth + 1));
        }
    }

    private static string Normalize(string path) => path.TrimEnd('\\', '/');
}
