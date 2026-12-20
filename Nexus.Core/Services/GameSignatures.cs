using Nexus.Models;

namespace Nexus.Services;

/// <summary>
/// One known gacha title, described purely by what it looks like on disk.
/// Detection matches installs against these signatures; unknown games are
/// never guessed at (a Steam library full of non-gacha games would flood it).
/// </summary>
public sealed class GameSignature
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Tagline { get; init; } = "";
    public string Accent { get; init; } = "#5ad1ff";

    /// <summary>Substrings (case-insensitive) looked for in registry DisplayName / folder names.</summary>
    public string[] NameKeywords { get; init; } = Array.Empty<string>();

    /// <summary>Publisher strings from the registry uninstall entries.</summary>
    public string[] Publishers { get; init; } = Array.Empty<string>();

    /// <summary>Steam app ids. Verified on this PC: 3513350, 4508340, 3679080.</summary>
    public int[] SteamAppIds { get; init; } = Array.Empty<int>();

    /// <summary>File names (case-insensitive) of the game's own launcher executables.</summary>
    public string[] LauncherExeNames { get; init; } = Array.Empty<string>();

    /// <summary>File names (case-insensitive) of the game executables.</summary>
    public string[] GameExeNames { get; init; } = Array.Empty<string>();

    /// <summary>Bundled fallback art/logo shipped with Nexus (relative to the app folder).</summary>
    public string? BundledArt { get; init; }
    public string? BundledLogo { get; init; }

    /// <summary>Fallback headline for a freshly detected game (no curated Home content yet).</summary>
    public string HomeHeadline { get; init; } = "";

    /// <summary>Extra launch arguments for the launcher of this title (e.g. Netmarble product code).</summary>
    public string? LauncherArgs { get; init; }

    /// <summary>Verified official social links (icon emoji, display name, URL).</summary>
    public SocialLink[] SocialLinks { get; init; } = Array.Empty<SocialLink>();

    /// <summary>Official download page for the Install button (verified HTTP 200).</summary>
    public string? DownloadUrl { get; init; }

    /// <summary>Steam store app id, when the game is on Steam (verified store page).</summary>
    public int? SteamAppId { get; init; }

    /// <summary>Epic Games Store product page, when the game is on Epic.</summary>
    public string? EpicStoreUrl { get; init; }

    /// <summary>Official web top-up centre (verified HTTP 200); null = no web top-up.</summary>
    public string? TopUpUrl { get; init; }

    /// <summary>Short qualifier for the Top Up menu (e.g. "In-game shop only").</summary>
    public string? TopUpNote { get; init; }

    /// <summary>The game exe needs its launcher's session/monitor handshake and
    /// exits shortly after a direct launch — Auto launches must use the launcher.</summary>
    public bool RequiresLauncher { get; init; }
}

public static class GameSignatures
{
    public static readonly IReadOnlyList<GameSignature> All = new[]
    {
        new GameSignature
        {
            Id = "genshin", Name = "Genshin Impact",
            Tagline = "An epic open-world adventure across Teyvat.", Accent = "#5ad1ff",
            NameKeywords = new[] { "Genshin", "YuanShen", "HoYo" },
            Publishers = new[] { "COGNOSPHERE", "HoYoverse", "miHoYo" },
            LauncherExeNames = new[] { "HoYoLauncher.exe", "launcher_epic.exe", "launcher.exe" },
            GameExeNames = new[] { "GenshinImpact.exe", "YuanShen.exe" },
            BundledArt = @"Assets\art\genshin.jpg", BundledLogo = @"Assets\logos\genshin.png",
            HomeHeadline = "Genshin Impact",
            DownloadUrl = "https://genshin.hoyoverse.com/en/download",
            EpicStoreUrl = "https://store.epicgames.com/en-US/p/genshin-impact",
            TopUpUrl = "https://sdk.hoyoverse.com/payment/genshin/index.html",
            SocialLinks = new[]
            {
                new SocialLink { Icon = "▶", IconPath = @"Assets\logos\social\youtube.png", Name = "YouTube", Url = "https://www.youtube.com/@GenshinImpact" },
                new SocialLink { Icon = "𝕏", IconPath = @"Assets\logos\social\x.png", Name = "X", Url = "https://x.com/GenshinImpact" },
                new SocialLink { Icon = "🎮", IconPath = @"Assets\logos\social\discord.png", Name = "Discord", Url = "https://discord.gg/genshinimpact" },
                new SocialLink { Icon = "📘", IconPath = @"Assets\logos\social\facebook.png", Name = "Facebook", Url = "https://www.facebook.com/GenshinImpact" },
                new SocialLink { Icon = "📸", IconPath = @"Assets\logos\social\instagram.png", Name = "Instagram", Url = "https://www.instagram.com/genshinimpact" },
                new SocialLink { Icon = "🎵", IconPath = @"Assets\logos\social\tiktok.png", Name = "TikTok", Url = "https://www.tiktok.com/@genshinimpact" },
                new SocialLink { Icon = "💜", IconPath = @"Assets\logos\social\twitch.png", Name = "Twitch", Url = "https://www.twitch.tv/genshinimpactofficial" },
            },
        },
        new GameSignature
        {
            Id = "nte", Name = "Neverness to Everness",
            Tagline = "Open-world urban adventure in Hethereau.", Accent = "#b78cff",
            NameKeywords = new[] { "Neverness", "NTE" },
            Publishers = new[] { "Hotta", "N2E" },
            SteamAppIds = new[] { 4508340 },
            LauncherExeNames = new[] { "NTEGlobalLauncher.exe", "NTEGlobal.exe" },
            GameExeNames = new[] { "NTEGlobalGame.exe" },
            BundledArt = @"Assets\art\nte.jpg", BundledLogo = @"Assets\logos\nte.png",
            HomeHeadline = "Neverness to Everness",
            DownloadUrl = "https://nte.perfectworld.com/en/index.html",
            SteamAppId = 4508340,
            EpicStoreUrl = "https://store.epicgames.com/en-US/p/nte-neverness-to-everness-965a32",
            TopUpUrl = "https://nte.perfectworld.com/payment/web/index.html",
            SocialLinks = new[]
            {
                new SocialLink { Icon = "▶", IconPath = @"Assets\logos\social\youtube.png", Name = "YouTube", Url = "https://www.youtube.com/@NTE_Official" },
                new SocialLink { Icon = "𝕏", IconPath = @"Assets\logos\social\x.png", Name = "X", Url = "https://x.com/NTE_GL" },
                new SocialLink { Icon = "🎮", IconPath = @"Assets\logos\social\discord.png", Name = "Discord", Url = "https://discord.gg/DfCgSpc8ez" },
                new SocialLink { Icon = "📘", IconPath = @"Assets\logos\social\facebook.png", Name = "Facebook", Url = "https://www.facebook.com/NTE.Official.EN" },
                new SocialLink { Icon = "📸", IconPath = @"Assets\logos\social\instagram.png", Name = "Instagram", Url = "https://www.instagram.com/ntegame.official" },
                new SocialLink { Icon = "🎵", IconPath = @"Assets\logos\social\tiktok.png", Name = "TikTok", Url = "https://www.tiktok.com/@ntegame.official" },
            },
        },
        new GameSignature
        {
            Id = "silverpalace", Name = "Silver Palace",
            Tagline = "A noir detective story where shadows never lie.", Accent = "#e8c77a",
            NameKeywords = new[] { "Silver Palace", "SilverPalace" },
            Publishers = new[] { "Hero Entertainment", "Pape Games" },
            LauncherExeNames = new[] { "Launcher.exe", "SilverPalaceLauncherGlobal.exe" },
            GameExeNames = new[] { "SilverPalaceClient.exe" },
            // Direct exe exits ~15s after start (launcher/monitor handshake);
            // Auto launches go through Launcher.exe instead.
            RequiresLauncher = true,
            BundledArt = @"Assets\art\silverpalace.jpg", BundledLogo = @"Assets\logos\silverpalace.png",
            HomeHeadline = "Silver Palace",
            DownloadUrl = "https://silverpalace.elementagames.com/en-us",
            EpicStoreUrl = "https://store.epicgames.com/en-US/p/silver-palace-9c18fb",
            TopUpUrl = "https://store.elementagames.com/store/silver/index",
            SocialLinks = new[]
            {
                new SocialLink { Icon = "▶", IconPath = @"Assets\logos\social\youtube.png", Name = "YouTube", Url = "https://www.youtube.com/@SilverPalace-Official" },
                new SocialLink { Icon = "𝕏", IconPath = @"Assets\logos\social\x.png", Name = "X", Url = "https://x.com/SilverPalace_EN" },
                new SocialLink { Icon = "🎮", IconPath = @"Assets\logos\social\discord.png", Name = "Discord", Url = "https://discord.gg/silverpalace" },
                new SocialLink { Icon = "📘", IconPath = @"Assets\logos\social\facebook.png", Name = "Facebook", Url = "https://www.facebook.com/SilverPalaceOfficial" },
                new SocialLink { Icon = "💜", IconPath = @"Assets\logos\social\twitch.png", Name = "Twitch", Url = "https://www.twitch.tv/silverpalaceofficial" },
            },
        },
        new GameSignature
        {
            Id = "sdsorigin", Name = "The Seven Deadly Sins: Origin",
            Tagline = "Return to Britannia in this open-world adventure.", Accent = "#ff7a6b",
            NameKeywords = new[] { "Seven Deadly Sins", "SevenDeadlySins", "nanaori" },
            Publishers = new[] { "Netmarble" },
            SteamAppIds = new[] { 3679080 },
            LauncherExeNames = new[] { "Netmarble Launcher.exe" },
            GameExeNames = new[] { "SevenDeadlySins_Origin-Win64-Shipping.exe" },
            LauncherArgs = "--productcode=/Game/nanaori --buildcode=A",
            BundledArt = @"Assets\art\sdsorigin.jpg", BundledLogo = @"Assets\logos\sdsorigin.png",
            HomeHeadline = "Return to Britannia",
            DownloadUrl = "https://7origin.netmarble.com/en",
            SteamAppId = 3679080,
            TopUpUrl = "https://7origin.netmarble.com/en",
            TopUpNote = "In-game only",
            SocialLinks = new[]
            {
                new SocialLink { Icon = "▶", IconPath = @"Assets\logos\social\youtube.png", Name = "YouTube", Url = "https://www.youtube.com/@7ds_origin_en" },
                new SocialLink { Icon = "𝕏", IconPath = @"Assets\logos\social\x.png", Name = "X", Url = "https://x.com/7DSO_EN" },
                new SocialLink { Icon = "🎮", IconPath = @"Assets\logos\social\discord.png", Name = "Discord", Url = "https://discord.gg/7dsorigin" },
                new SocialLink { Icon = "📘", IconPath = @"Assets\logos\social\facebook.png", Name = "Facebook", Url = "https://www.facebook.com/7DSO.EN" },
            },
        },
        new GameSignature
        {
            Id = "wuthering", Name = "Wuthering Waves",
            Tagline = "An open-world action RPG in the floating continent of Solaris-3.", Accent = "#7ee8c7",
            NameKeywords = new[] { "Wuthering" },
            Publishers = new[] { "KURO GAMES", "Kuro" },
            SteamAppIds = new[] { 3513350 },
            LauncherExeNames = new[] { "launcher.exe", "KRLauncher.exe" },
            GameExeNames = new[] { "KRGame.exe" },
            HomeHeadline = "Wuthering Waves",
            DownloadUrl = "https://wutheringwaves.kurogames.com/en/pc-download",
            SteamAppId = 3513350,
            EpicStoreUrl = "https://store.epicgames.com/en-US/p/wuthering-waves-76ebc5",
            TopUpUrl = "https://payment.kurogame-service.com/pay/wutheringwaves/cashier",
            SocialLinks = new[]
            {
                new SocialLink { Icon = "▶", IconPath = @"Assets\logos\social\youtube.png", Name = "YouTube", Url = "https://www.youtube.com/@WutheringWaves" },
                new SocialLink { Icon = "𝕏", IconPath = @"Assets\logos\social\x.png", Name = "X", Url = "https://x.com/WutheringWaves" },
                new SocialLink { Icon = "🎮", IconPath = @"Assets\logos\social\discord.png", Name = "Discord", Url = "https://discord.gg/wutheringwaves" },
                new SocialLink { Icon = "📘", IconPath = @"Assets\logos\social\facebook.png", Name = "Facebook", Url = "https://www.facebook.com/WutheringWaves" },
                new SocialLink { Icon = "📸", IconPath = @"Assets\logos\social\instagram.png", Name = "Instagram", Url = "https://www.instagram.com/wutheringwaves" },
                new SocialLink { Icon = "🎵", IconPath = @"Assets\logos\social\tiktok.png", Name = "TikTok", Url = "https://www.tiktok.com/@wutheringwaves" },
            },
        },
        new GameSignature
        {
            Id = "zzz", Name = "Zenless Zone Zero",
            Tagline = "An urban fantasy action RPG in New Eridu.", Accent = "#ff9ecb",
            NameKeywords = new[] { "Zenless" },
            Publishers = new[] { "COGNOSPHERE", "HoYoverse" },
            SteamAppIds = new[] { 4162040 },
            LauncherExeNames = new[] { "HoYoLauncher.exe", "launcher.exe" },
            GameExeNames = new[] { "ZenlessZoneZero.exe" },
            BundledArt = @"Assets\art\zzz.jpg", BundledLogo = @"Assets\logos\zzz.png",
            HomeHeadline = "Zenless Zone Zero",
            DownloadUrl = "https://zenless.hoyoverse.com/en/download",
            SteamAppId = 4162040,
            TopUpUrl = "https://sdk.hoyoverse.com/payment/zenless/index.html",
            SocialLinks = new[]
            {
                new SocialLink { Icon = "▶", IconPath = @"Assets\logos\social\youtube.png", Name = "YouTube", Url = "https://www.youtube.com/@ZZZ_Official" },
                new SocialLink { Icon = "𝕏", IconPath = @"Assets\logos\social\x.png", Name = "X", Url = "https://x.com/ZZZ_EN" },
                new SocialLink { Icon = "🎮", IconPath = @"Assets\logos\social\discord.png", Name = "Discord", Url = "https://discord.gg/zenlesszonezero" },
                new SocialLink { Icon = "📘", IconPath = @"Assets\logos\social\facebook.png", Name = "Facebook", Url = "https://www.facebook.com/ZZZ.Official.EN" },
                new SocialLink { Icon = "📸", IconPath = @"Assets\logos\social\instagram.png", Name = "Instagram", Url = "https://www.instagram.com/zzz.official.en/" },
                new SocialLink { Icon = "🎵", IconPath = @"Assets\logos\social\tiktok.png", Name = "TikTok", Url = "https://www.tiktok.com/@zenlesszonezero" },
            },
        },
        new GameSignature
        {
            Id = "hsr", Name = "Honkai: Star Rail",
            Tagline = "A turn-based JRPG across the stars.", Accent = "#9ecbff",
            NameKeywords = new[] { "Star Rail", "StarRail", "Honkai" },
            Publishers = new[] { "COGNOSPHERE", "HoYoverse" },
            LauncherExeNames = new[] { "HoYoLauncher.exe", "launcher.exe" },
            GameExeNames = new[] { "StarRail.exe" },
            BundledArt = @"Assets\art\hsr.jpg", BundledLogo = @"Assets\logos\hsr.png",
            HomeHeadline = "Honkai: Star Rail",
            DownloadUrl = "https://hsr.hoyoverse.com/en-us/download",
            EpicStoreUrl = "https://store.epicgames.com/en-US/p/honkai-star-rail",
            TopUpUrl = "https://sdk.hoyoverse.com/payment/hsr/index.html",
            SocialLinks = new[]
            {
                new SocialLink { Icon = "▶", IconPath = @"Assets\logos\social\youtube.png", Name = "YouTube", Url = "https://www.youtube.com/@HonkaiStarRail" },
                new SocialLink { Icon = "𝕏", IconPath = @"Assets\logos\social\x.png", Name = "X", Url = "https://x.com/honkaistarrail" },
                new SocialLink { Icon = "🎮", IconPath = @"Assets\logos\social\discord.png", Name = "Discord", Url = "https://discord.gg/honkaistarrail" },
                new SocialLink { Icon = "📘", IconPath = @"Assets\logos\social\facebook.png", Name = "Facebook", Url = "https://www.facebook.com/HonkaiStarRail" },
                new SocialLink { Icon = "📸", IconPath = @"Assets\logos\social\instagram.png", Name = "Instagram", Url = "https://www.instagram.com/honkaistarrail/" },
                new SocialLink { Icon = "🎵", IconPath = @"Assets\logos\social\tiktok.png", Name = "TikTok", Url = "https://www.tiktok.com/@honkaistarrail_official" },
            },
        },
        new GameSignature
        {
            Id = "tof", Name = "Tower of Fantasy",
            Tagline = "An open-world MMORPG in Aida.", Accent = "#c792ff",
            NameKeywords = new[] { "Tower of Fantasy", "TowerOfFantasy" },
            Publishers = new[] { "Perfect World", "Level Infinite" },
            SteamAppIds = new[] { 2064650 },
            LauncherExeNames = new[] { "launcher.exe", "TowerOfFantasyLauncher.exe" },
            GameExeNames = new[] { "TowerOfFantasyClient.exe" },
            BundledArt = @"Assets\art\tof.jpg", BundledLogo = @"Assets\logos\tof.png",
            HomeHeadline = "Tower of Fantasy",
            DownloadUrl = "https://tof.perfectworld.com/en/index.html",
            SteamAppId = 2064650,
            TopUpUrl = "https://tof.perfectworld.com/en/index.html",
            TopUpNote = "In-game only",
            SocialLinks = new[]
            {
                new SocialLink { Icon = "▶", IconPath = @"Assets\logos\social\youtube.png", Name = "YouTube", Url = "https://www.youtube.com/@TowerofFantasy" },
                new SocialLink { Icon = "𝕏", IconPath = @"Assets\logos\social\x.png", Name = "X", Url = "https://x.com/ToF_EN_Official" },
                new SocialLink { Icon = "🎮", IconPath = @"Assets\logos\social\discord.png", Name = "Discord", Url = "https://discord.gg/toweroffantasy" },
                new SocialLink { Icon = "📘", IconPath = @"Assets\logos\social\facebook.png", Name = "Facebook", Url = "https://www.facebook.com/TowerofFantasy.Official" },
                new SocialLink { Icon = "📸", IconPath = @"Assets\logos\social\instagram.png", Name = "Instagram", Url = "https://www.instagram.com/toweroffantasy_official/" },
                new SocialLink { Icon = "🎵", IconPath = @"Assets\logos\social\tiktok.png", Name = "TikTok", Url = "https://www.tiktok.com/@toweroffantasy_official" },
            },
        },
        new GameSignature
        {
            Id = "bluearchive", Name = "Blue Archive",
            Tagline = "A school-life RPG in Kivotos.", Accent = "#7ec8ff",
            NameKeywords = new[] { "Blue Archive", "BlueArchive" },
            Publishers = new[] { "Nexon", "Yostar" },
            SteamAppIds = new[] { 3557620 },
            LauncherExeNames = new[] { "launcher.exe" },
            GameExeNames = new[] { "BlueArchive.exe" },
            BundledArt = @"Assets\art\bluearchive.jpg", BundledLogo = @"Assets\logos\bluearchive.png",
            HomeHeadline = "Blue Archive",
            DownloadUrl = "https://bluearchive.nexon.com/",
            SteamAppId = 3557620,
            TopUpUrl = "https://bluearchive.nexon.com/",
            TopUpNote = "In-game only",
            SocialLinks = new[]
            {
                new SocialLink { Icon = "▶", IconPath = @"Assets\logos\social\youtube.png", Name = "YouTube", Url = "https://www.youtube.com/@bluearchive_Global" },
                new SocialLink { Icon = "𝕏", IconPath = @"Assets\logos\social\x.png", Name = "X", Url = "https://x.com/EN_BlueArchive" },
                new SocialLink { Icon = "🎮", IconPath = @"Assets\logos\social\discord.png", Name = "Discord", Url = "https://discord.com/invite/bluearchiveglobal" },
                new SocialLink { Icon = "📘", IconPath = @"Assets\logos\social\facebook.png", Name = "Facebook", Url = "https://www.facebook.com/EN.BlueArchive" },
                new SocialLink { Icon = "📸", IconPath = @"Assets\logos\social\instagram.png", Name = "Instagram", Url = "https://www.instagram.com/en.bluearchive/" },
            },
        },
        new GameSignature
        {
            Id = "arknights", Name = "Arknights",
            Tagline = "A tower-defence RPG in Rhodes Island.", Accent = "#ffd479",
            NameKeywords = new[] { "Arknights" },
            Publishers = new[] { "Hypergryph", "Yostar" },
            LauncherExeNames = new[] { "launcher.exe" },
            GameExeNames = new[] { "Arknights.exe" },
            BundledArt = @"Assets\art\arknights.jpg", BundledLogo = @"Assets\logos\arknights.png",
            HomeHeadline = "Arknights",
            DownloadUrl = "https://www.arknights.global/",
            TopUpUrl = "https://www.arknights.global/",
            TopUpNote = "In-game only",
            SocialLinks = new[]
            {
                new SocialLink { Icon = "▶", IconPath = @"Assets\logos\social\youtube.png", Name = "YouTube", Url = "https://www.youtube.com/c/ArknightsOfficialYostar" },
                new SocialLink { Icon = "𝕏", IconPath = @"Assets\logos\social\x.png", Name = "X", Url = "https://x.com/ArknightsEN" },
                new SocialLink { Icon = "🎮", IconPath = @"Assets\logos\social\discord.png", Name = "Discord", Url = "https://discord.gg/arknights" },
                new SocialLink { Icon = "📘", IconPath = @"Assets\logos\social\facebook.png", Name = "Facebook", Url = "https://www.facebook.com/ArknightsGlobal" },
                new SocialLink { Icon = "📸", IconPath = @"Assets\logos\social\instagram.png", Name = "Instagram", Url = "https://www.instagram.com/arknights_messenger_official/" },
                new SocialLink { Icon = "🎵", IconPath = @"Assets\logos\social\tiktok.png", Name = "TikTok", Url = "https://www.tiktok.com/@arknights_en" },
            },
        },
        new GameSignature
        {
            Id = "punishing", Name = "Punishing: Gray Raven",
            Tagline = "A hack-and-slash action RPG in Crotesk City.", Accent = "#ff8f8f",
            NameKeywords = new[] { "Punishing", "Gray Raven" },
            Publishers = new[] { "Kuro", "KURO GAMES" },
            SteamAppIds = new[] { 4125930 },
            LauncherExeNames = new[] { "launcher.exe" },
            GameExeNames = new[] { "PunishingGrayRaven.exe" },
            BundledArt = @"Assets\art\punishing.jpg", BundledLogo = @"Assets\logos\punishing.png",
            HomeHeadline = "Punishing: Gray Raven",
            DownloadUrl = "https://pgr.kurogame.net/",
            SteamAppId = 4125930,
            TopUpUrl = "https://payment.kurogame-service.com/pay/punishinggrayraven/cashier",
            SocialLinks = new[]
            {
                new SocialLink { Icon = "▶", IconPath = @"Assets\logos\social\youtube.png", Name = "YouTube", Url = "https://www.youtube.com/@PunishingGrayRaven" },
                new SocialLink { Icon = "𝕏", IconPath = @"Assets\logos\social\x.png", Name = "X", Url = "https://x.com/PGR_GLOBAL" },
                new SocialLink { Icon = "🎮", IconPath = @"Assets\logos\social\discord.png", Name = "Discord", Url = "https://discord.gg/pgr" },
                new SocialLink { Icon = "📘", IconPath = @"Assets\logos\social\facebook.png", Name = "Facebook", Url = "https://www.facebook.com/PGR.Global" },
            },
        },
        new GameSignature
        {
            Id = "uma", Name = "Uma Musume: Pretty Derby",
            Tagline = "Train and race your Uma Musume idols.", Accent = "#ffb3d9",
            NameKeywords = new[] { "Uma Musume", "UmaMusume" },
            Publishers = new[] { "Cygames" },
            SteamAppIds = new[] { 3224770 },
            LauncherExeNames = new[] { "launcher.exe" },
            GameExeNames = new[] { "UmaMusumePrettyDerby.exe" },
            BundledArt = @"Assets\art\uma.jpg", BundledLogo = @"Assets\logos\uma.png",
            HomeHeadline = "Uma Musume",
            DownloadUrl = "https://umamusume.com/",
            SteamAppId = 3224770,
            TopUpUrl = "https://umamusume.com/",
            TopUpNote = "In-game only",
            SocialLinks = new[]
            {
                new SocialLink { Icon = "▶", IconPath = @"Assets\logos\social\youtube.png", Name = "YouTube", Url = "https://www.youtube.com/@umamusume_eng" },
                new SocialLink { Icon = "𝕏", IconPath = @"Assets\logos\social\x.png", Name = "X", Url = "https://x.com/umamusume_eng" },
                new SocialLink { Icon = "🎮", IconPath = @"Assets\logos\social\discord.png", Name = "Discord", Url = "https://discord.gg/umamusume-eng" },
                new SocialLink { Icon = "📘", IconPath = @"Assets\logos\social\facebook.png", Name = "Facebook", Url = "https://www.facebook.com/umamusume.eng" },
            },
        },
    };
}
