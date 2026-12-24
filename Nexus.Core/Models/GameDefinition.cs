using System.Text.Json.Serialization;

namespace Nexus.Models;

/// <summary>How a given install option starts the game.</summary>
public enum LaunchMode
{
    /// <summary>Launch the game executable directly (optionally via official launcher hidden).</summary>
    Exe,
    /// <summary>Launch through the Steam client using its app id.</summary>
    Steam,
}

/// <summary>Launch strategy the user picked for an exe-based option.</summary>
public enum LaunchStrategy
{
    /// <summary>Try a direct launch first; fall back to the hidden official launcher if it fails.</summary>
    Auto,
    /// <summary>Always launch the game executable directly, bypassing the official launcher.</summary>
    Direct,
    /// <summary>Always start the official launcher hidden in the background so it handles login/updates.</summary>
    Hidden,
}

/// <summary>Optional window treatment applied after a game window appears.</summary>
public enum LaunchWindowMode
{
    /// <summary>Leave the game's own window settings untouched.</summary>
    Default,
    Windowed,
    Borderless,
    Fullscreen,
}

/// <summary>A reusable per-game launch configuration.</summary>
public class LaunchProfile
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("selectedOption")]
    public string? SelectedOption { get; set; }

    [JsonPropertyName("strategy")]
    public LaunchStrategy Strategy { get; set; } = LaunchStrategy.Auto;

    [JsonPropertyName("focusWhenRunning")]
    public bool FocusWhenRunning { get; set; } = true;

    /// <summary>Use the verified HDR twin of SelectedOption when true.</summary>
    [JsonPropertyName("hdrEnabled")]
    public bool HdrEnabled { get; set; }

    [JsonPropertyName("windowMode")]
    public LaunchWindowMode WindowMode { get; set; } = LaunchWindowMode.Default;

    [JsonPropertyName("width")]
    public int Width { get; set; } = 1280;

    [JsonPropertyName("height")]
    public int Height { get; set; } = 720;

    [JsonPropertyName("customArguments")]
    public string CustomArguments { get; set; } = "";
}

/// <summary>One concrete way a game can be installed / launched on this PC.</summary>
public class LaunchOption
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("label")]
    public string Label { get; set; } = "";

    [JsonPropertyName("mode")]
    public LaunchMode Mode { get; set; } = LaunchMode.Exe;

    // --- Exe mode ---
    [JsonPropertyName("gameExe")]
    public string? GameExe { get; set; }

    [JsonPropertyName("workingDir")]
    public string? WorkingDir { get; set; }

    [JsonPropertyName("gameArgs")]
    public string? GameArgs { get; set; }

    [JsonPropertyName("launcherExe")]
    public string? LauncherExe { get; set; }

    [JsonPropertyName("launcherArgs")]
    public string? LauncherArgs { get; set; }

    /// <summary>Extra process names (without .exe) the launcher may run as — some stubs hand off to a differently-named exe.</summary>
    [JsonPropertyName("launcherProcessNames")]
    public List<string> LauncherProcessNames { get; set; } = new();

    /// <summary>Auto launches use the official launcher instead of the game
    /// exe (the exe needs the launcher's session handshake and exits early).</summary>
    [JsonPropertyName("preferLauncher")]
    public bool PreferLauncher { get; set; }

    /// <summary>When true, Nexus sets HdrRegistryValue under HdrRegistryKey (HKCU) to 1 before launching, then starts the game directly.</summary>
    [JsonPropertyName("hdrEnabled")]
    public bool HdrEnabled { get; set; }

    /// <summary>HKCU subkey for the native-HDR switch (e.g. SOFTWARE\miHoYo\Genshin Impact).</summary>
    [JsonPropertyName("hdrRegistryKey")]
    public string? HdrRegistryKey { get; set; }

    /// <summary>Value name for the native-HDR switch (e.g. WINDOWS_HDR_ON_h3132281285).</summary>
    [JsonPropertyName("hdrRegistryValue")]
    public string? HdrRegistryValue { get; set; }

    /// <summary>Unreal-style ini file to edit before launching (e.g. ...\GameUserSettings.ini).
    /// "{LocalAppData}" expands at launch. Mutually exclusive in practice with the registry switch.</summary>
    [JsonPropertyName("hdrIniPath")]
    public string? HdrIniPath { get; set; }

    /// <summary>Entries to upsert into HdrIniPath, each "Section|Key=Value".</summary>
    [JsonPropertyName("hdrIniEntries")]
    public List<string> HdrIniEntries { get; set; } = new();

    /// <summary>When true, the ini is marked read-only after writing so the game cannot rewrite it on launch.</summary>
    [JsonPropertyName("hdrIniReadOnly")]
    public bool HdrIniReadOnly { get; set; }

    /// <summary>When true, replace the ini wholesale (its original content is encoded, e.g. NTE's
    /// Engine.ini) instead of upserting into it. The original is backed up first.</summary>
    [JsonPropertyName("hdrIniReplace")]
    public bool HdrIniReplace { get; set; }

    /// <summary>Short explanation shown in the Options menu / Settings when this option is selected.</summary>
    [JsonPropertyName("hdrDescription")]
    public string? HdrDescription { get; set; }

    // --- Steam mode ---
    [JsonPropertyName("steamAppId")]
    public int? SteamAppId { get; set; }

    /// <summary>Process names (without .exe) that indicate the game is running.</summary>
    [JsonPropertyName("watchProcesses")]
    public List<string> WatchProcesses { get; set; } = new();

    [JsonIgnore]
    public bool IsSteam => Mode == LaunchMode.Steam;

    [JsonIgnore]
    public bool HasDirectExe => Mode == LaunchMode.Exe && !string.IsNullOrWhiteSpace(GameExe);

    [JsonIgnore]
    public bool HasLauncher => Mode == LaunchMode.Exe && !string.IsNullOrWhiteSpace(LauncherExe);
}

/// <summary>A game in the library.</summary>
public class GameDefinition
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("tagline")]
    public string Tagline { get; set; } = "";

    /// <summary>Hex accent colour, e.g. "#5ad1ff".</summary>
    [JsonPropertyName("accent")]
    public string Accent { get; set; } = "#5ad1ff";

    /// <summary>Optional background image (absolute path or relative to the app folder).</summary>
    [JsonPropertyName("art")]
    public string? Art { get; set; }

    /// <summary>Optional sidebar logo (absolute path or relative to the app folder).</summary>
    [JsonPropertyName("logo")]
    public string? Logo { get; set; }

    /// <summary>Launcher-style home page content for this game.</summary>
    [JsonPropertyName("home")]
    public LauncherHome Home { get; set; } = new();

    /// <summary>Optional icon overlay (absolute path or relative to config folder).</summary>
    [JsonPropertyName("icon")]
    public string? Icon { get; set; }

    [JsonPropertyName("options")]
    public List<LaunchOption> Options { get; set; } = new();

    /// <summary>Default option id used on first run.</summary>
    [JsonPropertyName("defaultOption")]
    public string DefaultOption { get; set; } = "";

    /// <summary>True when this entry was found by auto-detection instead of the seed config.</summary>
    [JsonPropertyName("detected")]
    public bool Detected { get; set; }

    /// <summary>Where the current art came from: "bundled", "local-cache", "steam-cdn" or null (user-set).</summary>
    [JsonPropertyName("assetSource")]
    public string? AssetSource { get; set; }

    /// <summary>Launcher page layout: "panel" (right news panel) or "rail" (NTE-style social rail + banner).</summary>
    [JsonPropertyName("layout")]
    public string Layout { get; set; } = "panel";

    /// <summary>Official download page opened by the Install button ("" = none known).</summary>
    [JsonPropertyName("downloadUrl")]
    public string? DownloadUrl { get; set; }

    /// <summary>Steam store app id, when the game is on Steam (preferred marketplace).</summary>
    [JsonPropertyName("steamAppId")]
    public int? SteamAppId { get; set; }

    /// <summary>Epic Games Store product page, when the game is on Epic (fallback marketplace).</summary>
    [JsonPropertyName("epicStoreUrl")]
    public string? EpicStoreUrl { get; set; }

    /// <summary>Official web top-up / recharge centre (null = no web top-up; use the in-game shop).</summary>
    [JsonPropertyName("topUpUrl")]
    public string? TopUpUrl { get; set; }

    /// <summary>Short qualifier for the Top Up menu (e.g. "In-game shop only").</summary>
    [JsonPropertyName("topUpNote")]
    public string? TopUpNote { get; set; }

    public LaunchOption? GetOption(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
            return Options.FirstOrDefault(o => string.Equals(o.Id, id, StringComparison.OrdinalIgnoreCase));

        return Options.FirstOrDefault(o => string.Equals(o.Id, DefaultOption, StringComparison.OrdinalIgnoreCase))
               ?? Options.FirstOrDefault();
    }
}

/// <summary>A single news / announcement row.</summary>
public class NewsItem
{
    /// <summary>Stable identity used for read state and notifications.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("text")]
    public string Text { get; set; } = "";

    [JsonPropertyName("date")]
    public string Date { get; set; } = "";

    /// <summary>Real publication time when the publisher supplied one.</summary>
    [JsonPropertyName("publishedUtc")]
    public DateTimeOffset? PublishedUtc { get; set; }

    /// <summary>Which launcher tab this row belongs to ("" = shown under every tab).</summary>
    [JsonPropertyName("tab")]
    public string Tab { get; set; } = "";

    /// <summary>Longer text shown when the row is selected.</summary>
    [JsonPropertyName("detail")]
    public string Detail { get; set; } = "";

    /// <summary>Official page this row opens in the browser ("" = detail only).</summary>
    [JsonPropertyName("url")]
    public string Url { get; set; } = "";
}

/// <summary>A social/community link shown on the launcher page.</summary>
public class SocialLink
{
    /// <summary>Fallback glyph shown if no logo image is available.</summary>
    [JsonPropertyName("icon")]
    public string Icon { get; set; } = "";

    /// <summary>Brand logo image (relative to the app folder, e.g. Assets\logos\social\x.png).</summary>
    [JsonPropertyName("iconPath")]
    public string? IconPath { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("url")]
    public string Url { get; set; } = "";
}

/// <summary>
/// The content shown on a game's launcher-style home page (version headline, event card,
/// news tabs, social rail, start button), mirroring what the game's official launcher shows.
/// </summary>
public class LauncherHome
{
    [JsonPropertyName("versionTitle")]
    public string VersionTitle { get; set; } = "";

    [JsonPropertyName("headline")]
    public string Headline { get; set; } = "";

    [JsonPropertyName("subheadline")]
    public string Subheadline { get; set; } = "";

    [JsonPropertyName("highlight")]
    public string Highlight { get; set; } = "";

    /// <summary>Official page the highlight chip opens ("" = decorative).</summary>
    [JsonPropertyName("highlightUrl")]
    public string HighlightUrl { get; set; } = "";

    [JsonPropertyName("eventTitle")]
    public string EventTitle { get; set; } = "";

    [JsonPropertyName("eventText")]
    public string EventText { get; set; } = "";

    /// <summary>Official event page the event card opens ("" = expand detail only).</summary>
    [JsonPropertyName("eventUrl")]
    public string EventUrl { get; set; } = "";

    /// <summary>Event banner images for the rail layout carousel (relative to the app folder).</summary>
    [JsonPropertyName("eventBanners")]
    public List<string> EventBanners { get; set; } = new();

    [JsonPropertyName("tabs")]
    public List<string> Tabs { get; set; } = new();

    [JsonPropertyName("news")]
    public List<NewsItem> News { get; set; } = new();

    [JsonPropertyName("social")]
    public List<string> Social { get; set; } = new();

    /// <summary>Social links with real URLs (preferred over the icon-only Social list).</summary>
    [JsonPropertyName("socialLinks")]
    public List<SocialLink> SocialLinks { get; set; } = new();

    [JsonPropertyName("startLabel")]
    public string StartLabel { get; set; } = "Play";

    [JsonPropertyName("downloadBar")]
    public bool DownloadBar { get; set; } = false;

    [JsonPropertyName("downloadText")]
    public string DownloadText { get; set; } = "";

    [JsonPropertyName("versionInfo")]
    public string VersionInfo { get; set; } = "";
}

/// <summary>One recorded play session for a game.</summary>
public class PlaySession
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("gameId")]
    public string GameId { get; set; } = "";

    [JsonPropertyName("optionId")]
    public string? OptionId { get; set; }

    [JsonPropertyName("profileId")]
    public string? ProfileId { get; set; }

    [JsonPropertyName("startedUtc")]
    public DateTime StartedUtc { get; set; }

    [JsonPropertyName("endedUtc")]
    public DateTime EndedUtc { get; set; }

    [JsonPropertyName("durationMilliseconds")]
    public long DurationMilliseconds { get; set; }
}

/// <summary>Per-game user preferences persisted in config.json.</summary>
public class GameUserSetting
{
    [JsonPropertyName("selectedOption")]
    public string? SelectedOption { get; set; }

    [JsonPropertyName("strategy")]
    public LaunchStrategy Strategy { get; set; } = LaunchStrategy.Auto;

    /// <summary>Bring the game window to the front if it is already running.</summary>
    [JsonPropertyName("focusWhenRunning")]
    public bool FocusWhenRunning { get; set; } = true;

    /// <summary>Named launch profiles saved for this game.</summary>
    [JsonPropertyName("profiles")]
    public List<LaunchProfile> Profiles { get; set; } = new();

    [JsonPropertyName("activeProfileId")]
    public string? ActiveProfileId { get; set; }

    /// <summary>Effective profile values used by LaunchService.</summary>
    [JsonPropertyName("windowMode")]
    public LaunchWindowMode WindowMode { get; set; } = LaunchWindowMode.Default;

    [JsonPropertyName("width")]
    public int Width { get; set; } = 1280;

    [JsonPropertyName("height")]
    public int Height { get; set; } = 720;

    [JsonPropertyName("customArguments")]
    public string CustomArguments { get; set; } = "";

    /// <summary>Follow this game's posts in the unified news inbox.</summary>
    [JsonPropertyName("watchNews")]
    public bool WatchNews { get; set; }

    /// <summary>Library insights and official-update metadata.</summary>
    [JsonPropertyName("lastPlayedUtc")]
    public DateTime? LastPlayedUtc { get; set; }

    [JsonPropertyName("totalPlayMilliseconds")]
    public long TotalPlayMilliseconds { get; set; }

    [JsonPropertyName("playSessions")]
    public List<PlaySession> PlaySessions { get; set; } = new();

    [JsonPropertyName("installSizeBytes")]
    public long InstallSizeBytes { get; set; }

    [JsonPropertyName("installSizeCalculatedUtc")]
    public DateTime? InstallSizeCalculatedUtc { get; set; }

    [JsonPropertyName("lastUpdateCheckUtc")]
    public DateTime? LastUpdateCheckUtc { get; set; }

    [JsonPropertyName("updateStatus")]
    public string UpdateStatus { get; set; } = "";
}

/// <summary>Download / bandwidth settings (mirrors the speed limiter in other launchers).</summary>
public class DownloadSettings
{
    [JsonPropertyName("limitEnabled")]
    public bool LimitEnabled { get; set; } = false;

    /// <summary>Capped download speed in MB/s (used when LimitEnabled is true).</summary>
    [JsonPropertyName("maxSpeedMbps")]
    public double MaxSpeedMbps { get; set; } = 50;
}

/// <summary>Root of config.json.</summary>
public class AppConfig
{
    [JsonPropertyName("games")]
    public List<GameDefinition> Games { get; set; } = new();

    [JsonPropertyName("user")]
    public Dictionary<string, GameUserSetting> User { get; set; } = new();

    [JsonPropertyName("download")]
    public DownloadSettings Download { get; set; } = new();

    /// <summary>When true, only auto-detected (installed) games are shown in the library.</summary>
    [JsonPropertyName("installedOnly")]
    public bool InstalledOnly { get; set; } = false;

    /// <summary>Persistent inbox state; feed refreshes never erase these IDs.</summary>
    [JsonPropertyName("readNewsIds")]
    public HashSet<string> ReadNewsIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("notifiedNewsIds")]
    public HashSet<string> NotifiedNewsIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}