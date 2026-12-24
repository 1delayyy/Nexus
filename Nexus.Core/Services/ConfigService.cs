using System.IO;
using System.Text.Json;
using Nexus.Models;

namespace Nexus.Services;

/// <summary>Loads/saves config.json in %AppData%\Nexus and seeds it with the discovered installs.</summary>
public class ConfigService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public string ConfigDir { get; }
    public string ConfigPath { get; }
    public AppConfig Config { get; private set; } = new();

    private readonly object _saveLock = new();

    public ConfigService()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nexus"))
    {
    }

    /// <summary>Create a service rooted at an explicit config directory (useful for isolated tests).</summary>
    public ConfigService(string configDir)
    {
        ConfigDir = configDir;
        ConfigPath = Path.Combine(ConfigDir, "config.json");
        Directory.CreateDirectory(ConfigDir);
    }

    public void Load()
    {
        if (File.Exists(ConfigPath))
        {
            try
            {
                var json = File.ReadAllText(ConfigPath);
                Config = JsonSerializer.Deserialize<AppConfig>(json, JsonOpts) ?? new AppConfig();
            }
            catch
            {
                // Corrupt config -> back it up and reseed.
                try { File.Copy(ConfigPath, ConfigPath + ".bak", true); } catch { /* ignore */ }
                Config = BuildDefaults();
                Save();
                return;
            }
        }
        else
        {
            Config = BuildDefaults();
            Save();
        }

        // Explicit JSON nulls (e.g. "games": null, "home": null) deserialize
        // as null — coalesce everything the rest of the app dereferences.
        Config.Games ??= new List<GameDefinition>();
        Config.User ??= new Dictionary<string, GameUserSetting>();
        Config.Download ??= new DownloadSettings();
        Config.ReadNewsIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Config.NotifiedNewsIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Config.Games = Config.Games.Where(game => game is not null).ToList();
        foreach (var g in Config.Games)
        {
            g.Home ??= new LauncherHome();
            g.Home.Tabs ??= new List<string>();
            g.Home.News ??= new List<NewsItem>();
            g.Home.News = g.Home.News.Where(news => news is not null).ToList();
            g.Home.Social ??= new List<string>();
            g.Home.SocialLinks ??= new List<SocialLink>();
            g.Home.SocialLinks = g.Home.SocialLinks.Where(link => link is not null).ToList();
            g.Home.EventBanners ??= new List<string>();
            g.Options ??= new List<LaunchOption>();
            g.Options = g.Options.Where(option => option is not null).ToList();
            foreach (var o in g.Options)
            {
                o.LauncherProcessNames ??= new List<string>();
                o.WatchProcesses ??= new List<string>();
                o.HdrIniEntries ??= new List<string>();
            }
        }

        // Make sure every game has a user setting entry and migrate new fields.
        foreach (var g in Config.Games)
        {
            var setting = GetSetting(g);
            setting.Profiles ??= new List<LaunchProfile>();
            setting.Profiles = setting.Profiles.Where(profile => profile is not null).ToList();
            setting.CustomArguments ??= "";
            setting.UpdateStatus ??= "";
        }
        RepairInvalidOptionSelections();
        NewsFeedService.EnsureNewsIds(Config);
        BackfillLauncherRequirements();
        // Persist migrated defaults and deterministic news IDs immediately;
        // otherwise an older config can remain schema-less until another change.
        Save();
    }

    /// <summary>Atomic, locked write: serialize to a temp file, then replace.
    /// I/O failures are swallowed — binding setters call this and must not
    /// crash the app over a read-only %AppData% or locked file.</summary>
    public void Save()
    {
        lock (_saveLock)
        {
            try
            {
                var json = JsonSerializer.Serialize(Config, JsonOpts);
                string tmp = ConfigPath + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, ConfigPath, overwrite: true);
            }
            catch (IOException) { /* disk/locked file — keep running with in-memory config */ }
            catch (UnauthorizedAccessException) { /* read-only profile folder */ }
        }
    }

    /// <summary>
    /// Scan the PC for installed gacha launchers, add any new games and any
    /// missing launch options (Steam / Epic / standalone) to existing ones,
    /// and harvest icons + splash art from the installs found. Existing
    /// user choices (selected option, strategy, custom art) are preserved.
    /// Returns (games found, anything changed).
    /// </summary>
    public (int Found, bool Changed) DiscoverAndMerge()
    {
        var detected = DetectionService.Scan();
        var harvester = new AssetHarvester();
        bool changed = false;
        // Detected means "found in this scan" — reset so uninstalled games
        // drop out of the InstalledOnly view instead of staying sticky.
        foreach (var g in Config.Games)
            if (g.Detected) { g.Detected = false; changed = true; }

        foreach (var d in detected)
        {
            var sig = d.Signature;
            var game = Config.Games.FirstOrDefault(g => string.Equals(g.Id, sig.Id, StringComparison.OrdinalIgnoreCase));

            if (game is null)
            {
                game = MakeCatalogueGame(sig);
                game.Detected = true;
                Config.Games.Add(game);
                changed = true;
            }
            // Backfill top-up links for games found before they existed.
            if (game.TopUpUrl is null && sig.TopUpUrl is not null)
            {
                game.TopUpUrl = sig.TopUpUrl;
                game.TopUpNote = sig.TopUpNote;
                changed = true;
            }
            // Backfill marketplace links for games found before they existed.
            if (game.SteamAppId is null && sig.SteamAppId is not null)
            {
                game.SteamAppId = sig.SteamAppId;
                changed = true;
            }
            if (string.IsNullOrWhiteSpace(game.EpicStoreUrl) && sig.EpicStoreUrl is not null)
            {
                game.EpicStoreUrl = sig.EpicStoreUrl;
                changed = true;
            }
            game.Detected = true;

            // Skip installs that duplicate an existing option's game or
            // launcher exe (e.g. a registry hit that only saw half the install).
            var seenSteam = new HashSet<int>(game.Options.Where(o => o.SteamAppId.HasValue).Select(o => o.SteamAppId!.Value));
            var seenGameExes = new HashSet<string>(game.Options.Where(o => o.GameExe is not null).Select(o => o.GameExe!), StringComparer.OrdinalIgnoreCase);
            var seenLaunchers = new HashSet<string>(game.Options.Where(o => o.LauncherExe is not null).Select(o => o.LauncherExe!), StringComparer.OrdinalIgnoreCase);
            int counter = 1;
            foreach (var install in d.Installs)
            {
                LaunchOption? option = install.SteamAppId.HasValue
                    ? MakeSteamOption(sig, install)
                    : MakeExeOption(sig, install, counter);
                if (option is null) continue;
                if (option.SteamAppId.HasValue && !seenSteam.Add(option.SteamAppId.Value)) continue;
                if (option.GameExe is not null && !seenGameExes.Add(option.GameExe)) continue;
                if (option.LauncherExe is not null && !seenLaunchers.Add(option.LauncherExe)) continue;
                // Option ids must stay unique — GetOption/SelectedOptionId
                // resolve by id, so a collision silently picks the wrong install.
                string baseId = option.Id;
                int suffix = 2;
                while (game.Options.Any(o => string.Equals(o.Id, option.Id, StringComparison.OrdinalIgnoreCase)))
                    option.Id = $"{baseId}-{suffix++}";
                game.Options.Add(option);
                if (string.IsNullOrWhiteSpace(game.DefaultOption)) game.DefaultOption = option.Id;
                changed = true;
                counter++;
            }

            // Backfill launcher preference for installs found before the
            // signature required it (existing options are deduped, not rebuilt).
            if (sig.RequiresLauncher)
            {
                foreach (var o in game.Options)
                    if (o.Mode == LaunchMode.Exe && !o.PreferLauncher) { o.PreferLauncher = true; changed = true; }
            }

            if (harvester.Harvest(game, d.Installs)) changed = true;
            if (!Config.User.ContainsKey(game.Id))
                Config.User[game.Id] = new GameUserSetting { SelectedOption = game.DefaultOption };
        }

        // Show the whole catalogue, not just installed games: a game that
        // isn't on this PC still gets a launcher page (Install instead of
        // Play, live news, socials, top-up).
        foreach (var sig in GameSignatures.All)
        {
            if (Config.Games.Any(g => string.Equals(g.Id, sig.Id, StringComparison.OrdinalIgnoreCase))) continue;
            var game = MakeCatalogueGame(sig);
            Config.Games.Add(game);
            if (!Config.User.ContainsKey(game.Id))
                Config.User[game.Id] = new GameUserSetting { SelectedOption = game.DefaultOption };
            changed = true;
        }

        // Seeded installs (not only newly detected ones) also need the
        // launcher-required backfill, e.g. Silver Palace's standard option.
        if (BackfillLauncherRequirements()) changed = true;
        if (RepairInvalidOptionSelections()) changed = true;

        if (EnsureHdrOptions()) changed = true;

        if (changed) Save();
        return (detected.Count, changed);
    }

    /// <summary>
    /// Add "HDR (native)" twins for detected installs that have a verified
    /// HDR switch: Wuthering Waves (bUseHDRDisplayOutput in
    /// GameUserSettings.ini) and Neverness to Everness (RendererSettings
    /// HDR entries in Engine.ini). Genshin's HDR option is seeded in
    /// BuildDefaults. Idempotent — existing HDR twins are left alone.
    /// </summary>
    private bool EnsureHdrOptions()
    {
        bool changed = false;
        foreach (var game in Config.Games)
        {
            if (string.Equals(game.Id, "wuthering", StringComparison.OrdinalIgnoreCase))
            {
                if (game.Options.Any(o => string.Equals(o.Id, "hdr", StringComparison.OrdinalIgnoreCase))) continue;
                var baseOption = game.Options.FirstOrDefault(o => o.Mode == LaunchMode.Exe
                    && !string.IsNullOrWhiteSpace(o.WorkingDir)
                    && o.WorkingDir.Contains("Wuthering Waves", StringComparison.OrdinalIgnoreCase));
                if (baseOption is null) continue;
                var twin = CloneOption(baseOption, "hdr", "HDR (native)");
                twin.HdrEnabled = true;
                twin.HdrIniPath = Path.Combine(baseOption.WorkingDir!, "Client", "Saved", "Config", "WindowsNoEditor", "GameUserSettings.ini");
                twin.HdrIniEntries = new List<string> { "[/Script/Engine.GameUserSettings]|bUseHDRDisplayOutput=True" };
                twin.HdrDescription = "Native HDR: Nexus sets bUseHDRDisplayOutput=True in GameUserSettings.ini before launching (the game may reset it on exit, so this is re-applied every launch). Requires an HDR-capable display with Windows HDR turned on. UI may look washed out and brightness is capped at ~140 nits.";
                game.Options.Add(twin);
                changed = true;
            }
            else if (string.Equals(game.Id, "nte", StringComparison.OrdinalIgnoreCase))
            {
                // Exe installs (standalone / Steam folder) plus pure-Steam
                // options — those use Saved_GlobalSteam too, even though
                // they have no WorkingDir to derive it from.
                var candidates = game.Options.Where(o =>
                    (o.Mode == LaunchMode.Exe && !string.IsNullOrWhiteSpace(o.WorkingDir)) ||
                    (o.Mode == LaunchMode.Steam && o.SteamAppId.HasValue)).ToList();
                foreach (var baseOption in candidates)
                {
                    bool isSteam = baseOption.Mode == LaunchMode.Steam ||
                        baseOption.WorkingDir!.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase);
                    string id = isSteam ? "hdr-steam" : "hdr";
                    if (game.Options.Any(o => string.Equals(o.Id, id, StringComparison.OrdinalIgnoreCase))) continue;
                    var twin = CloneOption(baseOption, id, isSteam ? "HDR (native) — Steam" : "HDR (native)");
                    twin.HdrEnabled = true;
                    twin.HdrIniPath = isSteam
                        ? @"{LocalAppData}\HT\Saved_GlobalSteam\Config\Windows\Engine.ini"
                        : @"{LocalAppData}\HT\Saved_Global\Config\Windows\Engine.ini";
                    twin.HdrIniEntries = new List<string>
                    {
                        "[/Script/Engine.RendererSettings]|r.HDR.EnableHDROutput=1",
                        "[/Script/Engine.RendererSettings]|r.HDR.UI.Level=1.0",
                        "[/Script/Engine.RendererSettings]|r.HDR.Display.MaxLuminance=1000",
                        "[/Script/Engine.RendererSettings]|r.HDR.Display.MidLuminance=18",
                    };
                    twin.HdrIniReadOnly = true;
                    twin.HdrIniReplace = true;
                    twin.HdrDescription = "Native HDR: Nexus writes Unreal HDR output settings into Engine.ini (backing up the original once) and marks it read-only so the game keeps them, then launches. Requires an HDR-capable display with Windows HDR turned on.";
                    game.Options.Add(twin);
                    changed = true;
                }
            }
        }
        return changed;
    }

    private static LaunchOption CloneOption(LaunchOption src, string id, string label) => new()
    {
        Id = id,
        Label = label,
        Mode = src.Mode,
        GameExe = src.GameExe,
        WorkingDir = src.WorkingDir,
        GameArgs = src.GameArgs,
        LauncherExe = src.LauncherExe,
        LauncherArgs = src.LauncherArgs,
        LauncherProcessNames = new List<string>(src.LauncherProcessNames),
        PreferLauncher = src.PreferLauncher,
        SteamAppId = src.SteamAppId,
        WatchProcesses = new List<string>(src.WatchProcesses),
    };

    private static GameDefinition MakeCatalogueGame(GameSignature sig)
    {
        var game = new GameDefinition
        {
            Id = sig.Id,
            Name = sig.Name,
            Tagline = sig.Tagline,
            Accent = sig.Accent,
            Layout = "rail",
            DownloadUrl = sig.DownloadUrl,
            SteamAppId = sig.SteamAppId,
            EpicStoreUrl = sig.EpicStoreUrl,
            TopUpUrl = sig.TopUpUrl,
            TopUpNote = sig.TopUpNote,
            Logo = sig.BundledLogo is not null && File.Exists(Path.Combine(AppContext.BaseDirectory, sig.BundledLogo))
                ? sig.BundledLogo : null,
            Art = sig.BundledArt is not null && File.Exists(Path.Combine(AppContext.BaseDirectory, sig.BundledArt))
                ? sig.BundledArt : null,
            Home = new LauncherHome
            {
                Headline = sig.HomeHeadline,
                Subheadline = sig.Tagline,
                StartLabel = "Play",
                EventUrl = sig.DownloadUrl ?? "",
                Tabs = new List<string> { "News", "Notices", "Events" },
                Social = sig.SocialLinks.Select(s => s.Icon).ToList(),
                SocialLinks = sig.SocialLinks.Select(s => new SocialLink { Icon = s.Icon, IconPath = s.IconPath, Name = s.Name, Url = s.Url }).ToList(),
            },
        };
        if (game.Art is not null) game.AssetSource = "bundled";
        if (string.Equals(sig.Id, "arknights", StringComparison.OrdinalIgnoreCase))
            SeedArknightsNews(game);
        return game;
    }

    /// <summary>Arknights has no discoverable news API; seed its latest official posts instead.</summary>
    private static void SeedArknightsNews(GameDefinition game)
    {
        game.Home.Tabs = new List<string> { "Events", "Notices", "News" };
        game.Home.News = new List<NewsItem>
        {
            new() { Text = "NEW STORY COLLECTION EVENT: BOLÍVAR DIAGNOSED", Date = "12/13", Tab = "Events", Url = "https://www.arknights.global/news/5338" },
            new() { Text = "[ARKNIGHTS X MY LITTLE PONY] FRIENDSHIP SIGN-IN COLLAB EVENT OPEN", Date = "12/10", Tab = "Events", Url = "https://www.arknights.global/news/5332" },
            new() { Text = "CONTINGENCY CONTRACT: SEASON #5 BATTLEPLAN OBLITERATION OPEN", Date = "12/07", Tab = "Events", Url = "https://www.arknights.global/news/5299" },
            new() { Text = "December 17, 2026, 04:00-08:00 (UTC-7) MAINTENANCE", Date = "12/17", Tab = "Notices", Url = "https://ark-us-static-online.yo-star.com/announce/Android/announcement/1693.html" },
            new() { Text = "[ARKNIGHTS X MONSTER HUNTER] SIDESTORY: A FLURRY TO THE FLAME RERUN", Date = "11/26", Tab = "Events", Url = "https://www.arknights.global/news" },
            new() { Text = "POSITIONAL FOOTBALL CHAMPIONSHIP LIMITED-TIME EVENT OPEN", Date = "11/19", Tab = "Events", Url = "https://www.arknights.global/news" },
        };
    }

    private static LaunchOption? MakeSteamOption(GameSignature sig, DetectedInstall install)
    {
        if (!install.SteamAppId.HasValue) return null;
        return new LaunchOption
        {
            Id = "steam",
            Label = "Steam",
            Mode = LaunchMode.Steam,
            SteamAppId = install.SteamAppId.Value,
            WatchProcesses = sig.GameExeNames.Select(n => Path.GetFileNameWithoutExtension(n)).ToList(),
        };
    }

    private static LaunchOption? MakeExeOption(GameSignature sig, DetectedInstall install, int counter)
    {
        if (install.GameExe is null && install.LauncherExe is null) return null;
        string label = install.InstallDir.Contains("Epic Games", StringComparison.OrdinalIgnoreCase) ? "Epic Games"
            : install.InstallDir.Contains("Netmarble", StringComparison.OrdinalIgnoreCase) ? "Netmarble"
            : install.InstallDir.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase) ? "Steam install"
            : "Standalone";
        if (install.LauncherExe is not null && install.LauncherExe.Contains("epic", StringComparison.OrdinalIgnoreCase))
            label = "Epic Games";

        return new LaunchOption
        {
            Id = label == "Standalone" ? "standalone" : $"{label.ToLowerInvariant().Replace(' ', '-')}-{counter}",
            Label = label,
            Mode = LaunchMode.Exe,
            GameExe = install.GameExe,
            WorkingDir = install.GameExe is not null ? Path.GetDirectoryName(install.GameExe)
                        : install.LauncherExe is not null ? Path.GetDirectoryName(install.LauncherExe) : install.InstallDir,
            LauncherExe = install.LauncherExe,
            LauncherArgs = sig.LauncherArgs,
            LauncherProcessNames = sig.LauncherExeNames.Select(n => Path.GetFileNameWithoutExtension(n)).ToList(),
            PreferLauncher = sig.RequiresLauncher,
            WatchProcesses = install.GameExe is not null
                ? new[] { Path.GetFileNameWithoutExtension(install.GameExe) }.ToList()
                : sig.GameExeNames.Select(name => Path.GetFileNameWithoutExtension(name)).ToList(),
        };
    }

    /// <summary>
    /// Backfill launch requirements for options that predate the catalogue
    /// signature. This runs during migration and every detection merge so a
    /// seeded or previously saved install cannot silently bypass its launcher.
    /// </summary>
    private bool BackfillLauncherRequirements()
    {
        bool changed = false;
        foreach (var sig in GameSignatures.All.Where(s => s.RequiresLauncher))
        {
            var game = Config.Games.FirstOrDefault(g =>
                string.Equals(g.Id, sig.Id, StringComparison.OrdinalIgnoreCase));
            if (game is null) continue;
            foreach (var option in game.Options.Where(o => o.Mode == LaunchMode.Exe && !o.PreferLauncher))
            {
                option.PreferLauncher = true;
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>
    /// Repair an empty or stale selected install option so launch and UI actions
    /// do not silently fall back to a different route.
    /// </summary>
    private bool RepairInvalidOptionSelections()
    {
        bool changed = false;
        foreach (var game in Config.Games)
        {
            if (game.Options.Count == 0) continue;
            var setting = GetSetting(game);
            bool valid = !string.IsNullOrWhiteSpace(setting.SelectedOption) &&
                         game.Options.Any(option => string.Equals(
                             option.Id, setting.SelectedOption, StringComparison.OrdinalIgnoreCase));
            if (valid) continue;

            setting.SelectedOption = game.Options.Any(option => string.Equals(
                    option.Id, game.DefaultOption, StringComparison.OrdinalIgnoreCase))
                ? game.DefaultOption
                : game.Options[0].Id;
            changed = true;
        }
        return changed;
    }

    public GameUserSetting GetSetting(GameDefinition game)
    {
        if (!Config.User.TryGetValue(game.Id, out var s) || s is null)
        {
            s = new GameUserSetting { SelectedOption = game.DefaultOption };
            Config.User[game.Id] = s;
        }
        s.Profiles ??= new List<LaunchProfile>();
        s.PlaySessions ??= new List<PlaySession>();
        s.PlaySessions = s.PlaySessions.Where(session => session is not null).ToList();
        s.CustomArguments ??= "";
        s.UpdateStatus ??= "";
        return s;
    }

    /// <summary>Resolve a relative asset path against the app folder (where Assets\ is deployed).</summary>
    public string? ResolveAssetPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        return Path.IsPathRooted(path) ? path : Path.Combine(AppContext.BaseDirectory, path);
    }

    private static AppConfig BuildDefaults()
    {
        var cfg = new AppConfig();

        // ---------------- Genshin Impact ----------------
        cfg.Games.Add(new GameDefinition
        {
            Id = "genshin",
            Name = "Genshin Impact",
            Tagline = "An epic open-world adventure across Teyvat.",
            Accent = "#5ad1ff",
            Layout = "rail",
            DownloadUrl = "https://genshin.hoyoverse.com/en/download",
            EpicStoreUrl = "https://store.epicgames.com/en-US/p/genshin-impact",
            TopUpUrl = "https://sdk.hoyoverse.com/payment/genshin/index.html",
            Logo = @"Assets\logos\genshin.png",
            Art = @"Assets\art\genshin.jpg",
            Home = new LauncherHome
            {
                VersionTitle = "VERSION 7.3",
                Headline = "The World She Loves",
                Subheadline = "Stand with Teyvat against the Heavenly Principles",
                Highlight = "Version Highlights",
                HighlightUrl = "https://genshin.hoyoverse.com/en/news/detail/167646",
                EventTitle = "Tsaritsa's Call to Arms",
                EventText = "Participate in the event to receive Primogems x40. There's also a chance to win Intertwined Fate x10.",
                EventUrl = "https://genshin.hoyoverse.com/en/news",
                Tabs = new() { "Events", "Notices", "News" },
                News = new()
                {
                    new NewsItem { Text = "Version 7.3 “The World She Loves” Strategy…", Date = "12/16", Tab = "News", Url = "https://genshin.hoyoverse.com/en/news",
                        Detail = "Strategy guide for the new limited-time character and recommended team compositions." },
                    new NewsItem { Text = "The new limited-time web event “Winter Nears I…”", Date = "12/16", Tab = "Events", Url = "https://genshin.hoyoverse.com/en/news",
                        Detail = "Limited-time web event — complete tasks to earn Primogems and in-game rewards." },
                },
                Social = new() { "▶", "𝕏", "🎮", "📘", "📸", "🎵" },
                SocialLinks = new()
                {
                    new SocialLink { Icon = "▶", IconPath = @"Assets\logos\social\youtube.png", Name = "YouTube", Url = "https://www.youtube.com/@GenshinImpact" },
                    new SocialLink { Icon = "𝕏", IconPath = @"Assets\logos\social\x.png", Name = "X", Url = "https://x.com/GenshinImpact" },
                    new SocialLink { Icon = "🎮", IconPath = @"Assets\logos\social\discord.png", Name = "Discord", Url = "https://discord.gg/genshinimpact" },
                    new SocialLink { Icon = "📘", IconPath = @"Assets\logos\social\facebook.png", Name = "Facebook", Url = "https://www.facebook.com/GenshinImpact" },
                    new SocialLink { Icon = "📸", IconPath = @"Assets\logos\social\instagram.png", Name = "Instagram", Url = "https://www.instagram.com/genshinimpact" },
                    new SocialLink { Icon = "🎵", IconPath = @"Assets\logos\social\tiktok.png", Name = "TikTok", Url = "https://www.tiktok.com/@genshinimpact" },
                    new SocialLink { Icon = "💜", IconPath = @"Assets\logos\social\twitch.png", Name = "Twitch", Url = "https://www.twitch.tv/genshinimpactofficial" },
                },
                StartLabel = "Play",
            },
            DefaultOption = "standard",
            Options =
            {
                new LaunchOption
                {
                    Id = "standard",
                    Label = "Standard install",
                    Mode = LaunchMode.Exe,
                    GameExe = @"D:\games\Genshin Impact game\GenshinImpact.exe",
                    WorkingDir = @"D:\games\Genshin Impact game",
                    LauncherExe = null,
                    WatchProcesses = { "GenshinImpact" },
                },
                new LaunchOption
                {
                    Id = "hdr",
                    Label = "HDR (native)",
                    Mode = LaunchMode.Exe,
                    GameExe = @"D:\games\Genshin Impact game\GenshinImpact.exe",
                    WorkingDir = @"D:\games\Genshin Impact game",
                    LauncherExe = null,
                    HdrEnabled = true,
                    HdrRegistryKey = @"SOFTWARE\miHoYo\Genshin Impact",
                    HdrRegistryValue = "WINDOWS_HDR_ON_h3132281285",
                    WatchProcesses = { "GenshinImpact" },
                },
            },
        });

        // ---------------- Neverness to Everness ----------------
        cfg.Games.Add(new GameDefinition
        {
            Id = "nte",
            Name = "Neverness to Everness",
            Tagline = "Open-world urban adventure in Hethereau.",
            Accent = "#b78cff",
            Layout = "rail",
            DownloadUrl = "https://nte.perfectworld.com/en/index.html",
            SteamAppId = 4508340,
            EpicStoreUrl = "https://store.epicgames.com/en-US/p/nte-neverness-to-everness-965a32",
            TopUpUrl = "https://nte.perfectworld.com/payment/web/index.html",
            Logo = @"Assets\logos\nte.png",
            Art = @"Assets\art\nte.jpg",
            Home = new LauncherHome
            {
                VersionTitle = "VERSION 1.3 NOW LIVE",
                Headline = "Rising from the Moonlit Fog",
                Subheadline = "",
                Highlight = "",
                EventTitle = "Offline Equations",
                EventText = "Exe",
                EventUrl = "https://nte.perfectworld.com/en/index.html",
                EventBanners = new() { @"Assets\art\nte-event.jpg", @"Assets\art\nte.jpg" },
                Tabs = new() { "News", "Notices", "Events" },
                News = new()
                {
                    new NewsItem { Text = "Ver. 1.4 「For Whom the Ve…」", Date = "09/29", Tab = "News", Url = "https://nte.perfectworld.com/en/index.html",
                        Detail = "Version 1.4 preview: new story chapter, characters and events." },
                    new NewsItem { Text = "Asia & SEA Server Maintena…", Date = "09/15", Tab = "Notices", Url = "https://nte.perfectworld.com/en/index.html",
                        Detail = "Scheduled maintenance notice for Asia and SEA servers." },
                },
                Social = new() { "▶", "𝕏", "🎮", "📘", "📸", "🎵" },
                SocialLinks = new()
                {
                    new SocialLink { Icon = "▶", IconPath = @"Assets\logos\social\youtube.png", Name = "YouTube", Url = "https://www.youtube.com/@NTE_Official" },
                    new SocialLink { Icon = "𝕏", IconPath = @"Assets\logos\social\x.png", Name = "X", Url = "https://x.com/NTE_GL" },
                    new SocialLink { Icon = "🎮", IconPath = @"Assets\logos\social\discord.png", Name = "Discord", Url = "https://discord.gg/DfCgSpc8ez" },
                    new SocialLink { Icon = "📘", IconPath = @"Assets\logos\social\facebook.png", Name = "Facebook", Url = "https://www.facebook.com/NTE.Official.EN" },
                    new SocialLink { Icon = "📸", IconPath = @"Assets\logos\social\instagram.png", Name = "Instagram", Url = "https://www.instagram.com/ntegame.official" },
                    new SocialLink { Icon = "🎵", IconPath = @"Assets\logos\social\tiktok.png", Name = "TikTok", Url = "https://www.tiktok.com/@ntegame.official" },
                },
                StartLabel = "Play",
                VersionInfo = "Current version: 1.2.14     Latest version: 1.4.11",
            },
            DefaultOption = "standalone",
            Options =
            {
                new LaunchOption
                {
                    Id = "standalone",
                    Label = "Standalone",
                    Mode = LaunchMode.Exe,
                    GameExe = @"D:\Neverness To Everness\NTEGlobal\NTEGlobalGame.exe",
                    WorkingDir = @"D:\Neverness To Everness\NTEGlobal",
                    LauncherExe = @"D:\Neverness To Everness\NTEGlobalLauncher.exe",
                    WatchProcesses = { "NTEGlobalGame" },
                },
                new LaunchOption
                {
                    Id = "steam",
                    Label = "Steam",
                    Mode = LaunchMode.Steam,
                    SteamAppId = 4508340,
                    WatchProcesses = { "NTEGlobalGame" },
                },
            },
        });

        // ---------------- Silver Palace ----------------
        cfg.Games.Add(new GameDefinition
        {
            Id = "silverpalace",
            Name = "Silver Palace",
            Tagline = "A noir detective story where shadows never lie.",
            Accent = "#e8c77a",
            Layout = "rail",
            DownloadUrl = "https://silverpalace.elementagames.com/en-us",
            EpicStoreUrl = "https://store.epicgames.com/en-US/p/silver-palace-9c18fb",
            TopUpUrl = "https://store.elementagames.com/store/silver/index",
            Logo = @"Assets\logos\silverpalace.png",
            Art = @"Assets\art\silverpalace.jpg",
            Home = new LauncherHome
            {
                VersionTitle = "2026  12.14",
                Headline = "Global Launch",
                Subheadline = "Where Shadows Whisper, Traces Never Lie",
                Highlight = "",
                EventTitle = "A Welcome Gift for Detectives",
                EventText = "Dec 15 · Judgement Shot x10     Dec 16 · Deduction Shot x10     Dec 17 · Judgement Shot x10",
                EventUrl = "https://silverpalace.elementagames.com/en-us",
                Tabs = new() { "Events", "Bulletins" },
                News = new()
                {
                    new NewsItem { Text = "Special Supplies: Stabiliser", Date = "", Tab = "Events", Url = "https://silverpalace.elementagames.com/en-us",
                        Detail = "Limited-time special supplies and the Stabiliser offer." },
                    new NewsItem { Text = "New Discount Packs Overview", Date = "", Tab = "Events", Url = "https://silverpalace.elementagames.com/en-us",
                        Detail = "Overview of the new discount packs now available in the shop." },
                },
                Social = new() { "▶", "𝕏", "🎮", "📘" },
                SocialLinks = new()
                {
                    new SocialLink { Icon = "▶", IconPath = @"Assets\logos\social\youtube.png", Name = "YouTube", Url = "https://www.youtube.com/@SilverPalace-Official" },
                    new SocialLink { Icon = "𝕏", IconPath = @"Assets\logos\social\x.png", Name = "X", Url = "https://x.com/SilverPalace_EN" },
                    new SocialLink { Icon = "🎮", IconPath = @"Assets\logos\social\discord.png", Name = "Discord", Url = "https://discord.gg/silverpalace" },
                    new SocialLink { Icon = "📘", IconPath = @"Assets\logos\social\facebook.png", Name = "Facebook", Url = "https://www.facebook.com/SilverPalaceOfficial" },
                    new SocialLink { Icon = "💜", IconPath = @"Assets\logos\social\twitch.png", Name = "Twitch", Url = "https://www.twitch.tv/silverpalaceofficial" },
                },
                StartLabel = "Play",
            },
            DefaultOption = "standard",
            Options =
            {
                new LaunchOption
                {
                    Id = "standard",
                    Label = "Standard install",
                    Mode = LaunchMode.Exe,
                    GameExe = @"D:\games\SilverPalaceLauncherGlobal\Silver Palace\SilverPalaceClient.exe",
                    WorkingDir = @"D:\games\SilverPalaceLauncherGlobal\Silver Palace",
                    LauncherExe = @"D:\games\SilverPalaceLauncherGlobal\Launcher.exe",
                    LauncherProcessNames = { "Launcher", "SilverPalaceLauncherGlobal" },
                    PreferLauncher = true,
                    WatchProcesses = { "SilverPalaceClient" },
                },
            },
        });

        // ---------------- The Seven Deadly Sins: Origin ----------------
        cfg.Games.Add(new GameDefinition
        {
            Id = "sdsorigin",
            Name = "The Seven Deadly Sins: Origin",
            Tagline = "Return to Britannia in this open-world adventure.",
            Accent = "#ff7a6b",
            Layout = "rail",
            DownloadUrl = "https://7origin.netmarble.com/en",
            SteamAppId = 3679080,
            TopUpUrl = "https://7origin.netmarble.com/en",
            TopUpNote = "In-game only",
            Logo = @"Assets\logos\sdsorigin.png",
            Art = @"Assets\art\sdsorigin.jpg",
            Home = new LauncherHome
            {
                VersionTitle = "",
                Headline = "Return to Britannia",
                Subheadline = "An all-new open-world adventure beyond the original story.",
                Highlight = "",
                EventTitle = "",
                EventText = "",
                EventUrl = "https://7origin.netmarble.com/en",
                Tabs = new() { "News" },
                News = new(),
                Social = new() { "▶", "𝕏", "🎮", "📘" },
                SocialLinks = new()
                {
                    new SocialLink { Icon = "▶", IconPath = @"Assets\logos\social\youtube.png", Name = "YouTube", Url = "https://www.youtube.com/@7ds_origin_en" },
                    new SocialLink { Icon = "𝕏", IconPath = @"Assets\logos\social\x.png", Name = "X", Url = "https://x.com/7DSO_EN" },
                    new SocialLink { Icon = "🎮", IconPath = @"Assets\logos\social\discord.png", Name = "Discord", Url = "https://discord.gg/7dsorigin" },
                    new SocialLink { Icon = "📘", IconPath = @"Assets\logos\social\facebook.png", Name = "Facebook", Url = "https://www.facebook.com/7DSO.EN" },
                },
                StartLabel = "Play",
            },
            DefaultOption = "netmarble",
            Options =
            {
                new LaunchOption
                {
                    Id = "netmarble",
                    Label = "Netmarble",
                    Mode = LaunchMode.Exe,
                    GameExe = @"C:\Program Files\Netmarble\Netmarble Game\SevenDeadlySins_Origin\SevenDeadlySins\Binaries\Win64\SevenDeadlySins_Origin-Win64-Shipping.exe",
                    WorkingDir = @"C:\Program Files\Netmarble\Netmarble Game\SevenDeadlySins_Origin",
                    LauncherExe = @"C:\Program Files\Netmarble\Netmarble Launcher\Netmarble Launcher.exe",
                    LauncherArgs = "--productcode=/Game/nanaori --buildcode=A",
                    WatchProcesses = { "SevenDeadlySins_Origin-Win64-Shipping" },
                },
                new LaunchOption
                {
                    Id = "steam",
                    Label = "Steam",
                    Mode = LaunchMode.Steam,
                    SteamAppId = 3679080,
                    WatchProcesses = { "SevenDeadlySins_Origin-Win64-Shipping" },
                },
            },
        });

        return cfg;
    }
}