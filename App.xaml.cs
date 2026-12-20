using System.IO;
using System.Text.Json;
using System.Windows;
using Nexus.Models;
using Nexus.Services;

namespace Nexus;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // `Nexus --scan` : headless detection + harvest report, then exit.
        // Used to verify auto-detection without opening the GUI.
        if (e.Args.Any(a => string.Equals(a, "--scan", StringComparison.OrdinalIgnoreCase)))
        {
            var config = new ConfigService();
            config.Load();
            var (found, changed) = config.DiscoverAndMerge();

            var report = config.Config.Games.Select(g => new
            {
                g.Id,
                g.Name,
                detected = g.Detected,
                assetSource = g.AssetSource,
                art = config.ResolveAssetPath(g.Art),
                logo = config.ResolveAssetPath(g.Logo),
                artExists = g.Art is not null && File.Exists(config.ResolveAssetPath(g.Art)!),
                logoExists = g.Logo is not null && File.Exists(config.ResolveAssetPath(g.Logo)!),
                options = g.Options.Select(o => new
                {
                    o.Id, o.Label, mode = o.Mode.ToString(),
                    gameExe = o.GameExe,
                    gameExeExists = o.GameExe is null || File.Exists(o.GameExe),
                    launcherExe = o.LauncherExe,
                    launcherExeExists = o.LauncherExe is null || File.Exists(o.LauncherExe),
                    o.SteamAppId,
                }),
            }).ToList();

            // WinExe has no console, so the report goes to a file.
            var reportPath = Path.Combine(config.ConfigDir, "scan-report.json");
            File.WriteAllText(reportPath, JsonSerializer.Serialize(new { found, changed, games = report },
                new JsonSerializerOptions { WriteIndented = true }));
            Shutdown();
            return;
        }
        base.OnStartup(e);
    }
}
