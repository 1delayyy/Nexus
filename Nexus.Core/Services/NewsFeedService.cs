using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Nexus.Models;

namespace Nexus.Services;

/// <summary>
/// Refreshes a game's news from the publisher's public feed, so the page
/// stays current with each patch instead of relying on hand-curated data.
/// Feeds: Steam's ISteamNews API (filtered to the game's own "Community
/// Announcements") and HoYoverse's content API for Genshin Impact
/// (Events / Updates / Info channels, matching the launcher's tabs).
/// Games without a feed keep their curated news. A failed or empty fetch
/// never wipes existing content.
/// </summary>
public static class NewsFeedService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };

    /// <summary>String value of a JSON element, or null when it isn't a JSON
    /// string — GetString() throws on numbers/nulls and would discard the
    /// whole feed over one malformed field.</summary>
    private static string? TryGetString(JsonElement el)
        => el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    /// <summary>Refresh news for every game with a known feed. Returns games updated.</summary>
    public static async Task<int> RefreshAsync(ConfigService config, CancellationToken ct = default,
        IList<string>? failures = null)
    {
        int updated = 0;
        foreach (var game in config.Config.Games)
        {
            if (game?.Home is null) continue;
            try
            {
                var previousNews = game.Home.News;
                if (string.Equals(game.Id, "genshin", StringComparison.OrdinalIgnoreCase))
                {
                    var news = await FetchGenshinNewsAsync(ct);
                    if (news.Count == 0) continue;
                    game.Home.News = news;
                    if (!game.Home.Tabs.Any(t => string.Equals(t, "Events", StringComparison.OrdinalIgnoreCase)))
                        game.Home.Tabs.Insert(0, "Events");
                    NormalizeNews(game.Id, game.Home.News, previousNews);
                    updated++;
                    continue;
                }
                if (string.Equals(game.Id, "silverpalace", StringComparison.OrdinalIgnoreCase))
                {
                    var news = await FetchSilverPalaceNewsAsync(ct);
                    if (news.Count == 0) continue;
                    game.Home.News = news;
                    game.Home.Tabs = new List<string> { "Events", "Bulletins" };
                    NormalizeNews(game.Id, game.Home.News, previousNews);
                    updated++;
                    continue;
                }
                if (string.Equals(game.Id, "nte", StringComparison.OrdinalIgnoreCase))
                {
                    var news = await FetchNteNewsAsync(ct);
                    if (news.Count == 0) continue;
                    game.Home.News = news;
                    game.Home.Tabs = new List<string> { "News", "Notices", "Events" };
                    NormalizeNews(game.Id, game.Home.News, previousNews);
                    updated++;
                    continue;
                }
                if (string.Equals(game.Id, "hsr", StringComparison.OrdinalIgnoreCase))
                {
                    var news = await FetchHsrNewsAsync(ct);
                    if (news.Count == 0) continue;
                    game.Home.News = news;
                    game.Home.Tabs = new List<string> { "News", "Notices", "Events" };
                    NormalizeNews(game.Id, game.Home.News, previousNews);
                    updated++;
                    continue;
                }
                var appId = game.Options.FirstOrDefault(o => o.SteamAppId.HasValue)?.SteamAppId ?? game.SteamAppId;
                if (!appId.HasValue) continue;
                var steamNews = await FetchSteamNewsAsync(appId.Value, ct);
                if (steamNews.Count == 0) continue;
                game.Home.News = steamNews;
                game.Home.Tabs = new List<string> { "News", "Notices", "Events" };
                NormalizeNews(game.Id, game.Home.News, previousNews);
                updated++;
            }
            catch (Exception ex)
            {
                // Offline / API down — keep curated news, but let the UI say
                // that cached posts are being shown rather than implying success.
                failures?.Add($"{game.Name}: {ex.Message}");
            }
        }
        EnsureNewsIds(config.Config);
        if (updated > 0) config.Save();
        return updated;
    }

    /// <summary>Assign deterministic IDs to curated and newly fetched posts.</summary>
    public static void EnsureNewsIds(AppConfig config)
    {
        if (config?.Games is null) return;
        foreach (var game in config.Games)
        {
            if (game?.Home is null) continue;
            NormalizeNews(game.Id, game.Home.News);
        }
    }

    public static void NormalizeNews(string gameId, IEnumerable<NewsItem>? items,
        IEnumerable<NewsItem>? previousItems = null)
    {
        if (items is null) return;
        var materialized = items.ToList();
        var idByUrl = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Reuse an earlier stable ID when the publisher keeps the same URL but
        // changes mutable display metadata (title/date/tab). This keeps read
        // state and notification history attached to the same post.
        foreach (var item in previousItems ?? Enumerable.Empty<NewsItem>())
        {
            if (item is null || string.IsNullOrWhiteSpace(item.Id)) continue;
            string? urlKey = NormalizeNewsUrl(item.Url);
            if (urlKey is not null) idByUrl[urlKey] = item.Id;
        }
        foreach (var item in materialized)
        {
            if (item is null || !string.IsNullOrWhiteSpace(item.Id)) continue;
            string? urlKey = NormalizeNewsUrl(item.Url);
            if (urlKey is not null && idByUrl.TryGetValue(urlKey, out string? reusedId))
            {
                item.Id = reusedId;
                continue;
            }

            string identity = urlKey is not null && !idByUrl.ContainsKey(urlKey)
                ? $"{gameId}|{urlKey}"
                : $"{gameId}|{item.Url}|{item.Text}|{item.Date}|{item.Tab}";
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(identity));
            item.Id = Convert.ToHexString(hash)[..16].ToLowerInvariant();
            if (urlKey is not null) idByUrl[urlKey] = item.Id;
        }
    }

    private static string? NormalizeNewsUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return url.Trim();
        return $"{uri.Scheme.ToLowerInvariant()}://{uri.Host.ToLowerInvariant()}" +
               $"{uri.AbsolutePath.TrimEnd('/')}{uri.Query}";
    }

    /// <summary>
    /// Silver Palace's official news API (the site's /home/news_list).
    /// type=events → Events tab, type=announcements → Bulletins tab.
    /// </summary>
    private static async Task<List<NewsItem>> FetchSilverPalaceNewsAsync(CancellationToken ct)
    {
        var result = new List<NewsItem>();
        foreach (var (type, tab) in new[] { ("events", "Events"), ("announcements", "Bulletins") })
        {
            using var doc = await Http.GetFromJsonAsync<JsonDocument>(
                "https://silverpalace.elementagames.com/server/index.php/home/news_list" +
                $"?lang=en-us&type={type}&page=1&size=5", ct)
                ?? throw new InvalidOperationException("Empty Silver Palace news response");
            if (!doc.RootElement.TryGetProperty("data", out var data) ||
                !data.TryGetProperty("list", out var items))
                continue;
            foreach (var item in items.EnumerateArray())
            {
                if (!item.TryGetProperty("title", out var titleEl) ||
                    !item.TryGetProperty("id", out var idEl))
                    continue;
                string title = TryGetString(titleEl) ?? "";
                if (string.IsNullOrWhiteSpace(title)) continue;
                string date = "";
                if (item.TryGetProperty("publish_date", out var dateEl) &&
                    DateTime.TryParse(TryGetString(dateEl), CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeLocal, out var when))
                    date = when.ToString("MM/dd", CultureInfo.InvariantCulture);
                result.Add(new NewsItem
                {
                    Text = title,
                    Date = date,
                    Tab = tab,
                    Url = $"https://silverpalace.elementagames.com/en-us/newsDetail?id={TryGetString(idEl)}",
                });
            }
        }
        return result;
    }

    /// <summary>
    /// NTE's official news index is server-rendered HTML (index.html,
    /// index1.html, …), 3 items per page, each with title/date/type.
    /// Returns the 9 newest items, all under the single "News" tab.
    /// </summary>
    private static async Task<List<NewsItem>> FetchNteNewsAsync(CancellationToken ct)
    {
        var pattern = new Regex(
            "<a[^>]+href=\"(/en/article/news/gamenews/[^\"]+)\"[^>]*>.*?" +
            "<h2 class=\"title\">(.*?)</h2>.*?<p class=\"date\">([^<]+)</p><p class=\"type\">([^<]+)</p>",
            RegexOptions.Singleline);
        var result = new List<NewsItem>();
        for (int page = 0; page < 3 && result.Count < 9; page++)
        {
            string file = page == 0 ? "index.html" : $"index{page}.html";
            string html = await Http.GetStringAsync(
                $"https://nte.perfectworld.com/en/article/news/gamenews/{file}", ct);
            foreach (Match m in pattern.Matches(html))
            {
                string date = "";
                if (DateTime.TryParse(m.Groups[3].Value.Trim(), CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeLocal, out var when))
                    date = when.ToString("MM/dd", CultureInfo.InvariantCulture);
                string title = WebUtility.HtmlDecode(m.Groups[2].Value.Trim());
                // The site lists one unified feed; split it the way the
                // launcher's tabs do: maintenance/notice posts and events.
                string tab = title.Contains("Maintenance", StringComparison.OrdinalIgnoreCase) ||
                             title.Contains("Notice", StringComparison.OrdinalIgnoreCase)
                    ? "Notices"
                    : title.Contains("Event", StringComparison.OrdinalIgnoreCase) ? "Events" : "News";
                result.Add(new NewsItem
                {
                    Text = title,
                    Date = date,
                    Tab = tab,
                    Url = "https://nte.perfectworld.com" + m.Groups[1].Value,
                });
                if (result.Count >= 9) break;
            }
        }
        return result;
    }

    /// <summary>
    /// Genshin's official news API (the same getContentList endpoint the
    /// website uses). Channels: 398 Events, 397 Updates (Notices),
    /// 396 Info (News). Returns 5 items per tab, newest first.
    /// </summary>
    private static async Task<List<NewsItem>> FetchGenshinNewsAsync(CancellationToken ct)
    {
        var result = new List<NewsItem>();
        foreach (var (chanId, tab) in new[] { (398, "Events"), (397, "Notices"), (396, "News") })
        {
            using var doc = await Http.GetFromJsonAsync<JsonDocument>(
                "https://sg-public-api-static.hoyoverse.com/content_v2_user/app/a1b1f9d3315447cc/" +
                $"getContentList?iAppId=32&iChanId={chanId}&iPageSize=5&iPage=1&sLangKey=en-us", ct)
                ?? throw new InvalidOperationException("Empty Genshin news response");
            if (!doc.RootElement.TryGetProperty("data", out var data) ||
                !data.TryGetProperty("list", out var items))
                continue;
            foreach (var item in items.EnumerateArray())
            {
                if (!item.TryGetProperty("sTitle", out var titleEl) ||
                    !item.TryGetProperty("iInfoId", out var idEl) || !idEl.TryGetInt64(out var id))
                    continue;
                string title = TryGetString(titleEl) ?? "";
                if (string.IsNullOrWhiteSpace(title)) continue;
                string date = "";
                if (item.TryGetProperty("dtStartTime", out var dateEl) &&
                    DateTime.TryParse(TryGetString(dateEl), CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeLocal, out var when))
                    date = when.ToString("MM/dd", CultureInfo.InvariantCulture);
                result.Add(new NewsItem
                {
                    Text = title,
                    Date = date,
                    Tab = tab,
                    Url = $"https://genshin.hoyoverse.com/en/news/detail/{id}",
                });
            }
        }
        return result;
    }

    /// <summary>
    /// Honkai: Star Rail's official news API (same content_v2_user endpoint
    /// as Genshin, different app token). Channels: 249 News, 250 Notices,
    /// 251 Events. Returns 5 items per tab, newest first.
    /// </summary>
    private static async Task<List<NewsItem>> FetchHsrNewsAsync(CancellationToken ct)
    {
        var result = new List<NewsItem>();
        foreach (var (chanId, tab) in new[] { (249, "News"), (250, "Notices"), (251, "Events") })
        {
            using var doc = await Http.GetFromJsonAsync<JsonDocument>(
                "https://sg-public-api-static.hoyoverse.com/content_v2_user/app/113fe6d3b4514cdd/" +
                $"getContentList?iPage=1&iPageSize=5&sLangKey=en-us&isPreview=0&iChanId={chanId}", ct)
                ?? throw new InvalidOperationException("Empty Star Rail news response");
            if (!doc.RootElement.TryGetProperty("data", out var data) ||
                !data.TryGetProperty("list", out var items))
                continue;
            foreach (var item in items.EnumerateArray())
            {
                if (!item.TryGetProperty("sTitle", out var titleEl) ||
                    !item.TryGetProperty("iInfoId", out var idEl) || !idEl.TryGetInt64(out var id))
                    continue;
                string title = TryGetString(titleEl) ?? "";
                if (string.IsNullOrWhiteSpace(title)) continue;
                string date = "";
                if (item.TryGetProperty("dtStartTime", out var dateEl) &&
                    DateTime.TryParse(TryGetString(dateEl), CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeLocal, out var when))
                    date = when.ToString("MM/dd", CultureInfo.InvariantCulture);
                result.Add(new NewsItem
                {
                    Text = title,
                    Date = date,
                    Tab = tab,
                    Url = $"https://hsr.hoyoverse.com/en-us/news/detail/{id}",
                });
            }
        }
        return result;
    }

    private static async Task<List<NewsItem>> FetchSteamNewsAsync(int appId, CancellationToken ct)
    {
        using var doc = await Http.GetFromJsonAsync<JsonDocument>(
            $"https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/?appid={appId}&count=20&format=json", ct)
            ?? throw new InvalidOperationException("Empty Steam news response");
        if (!doc.RootElement.TryGetProperty("appnews", out var app) ||
            !app.TryGetProperty("newsitems", out var items))
            return new();

        var result = new List<NewsItem>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.TryGetProperty("feedlabel", out var feed) &&
                !string.Equals(TryGetString(feed), "Community Announcements", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!item.TryGetProperty("title", out var titleEl) || !item.TryGetProperty("url", out var urlEl))
                continue;
            string title = TryGetString(titleEl) ?? "";
            string url = TryGetString(urlEl) ?? "";
            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(url)) continue;
            string date = "";
            if (item.TryGetProperty("date", out var dateEl) && dateEl.TryGetInt64(out var unix))
                date = DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime()
                    .ToString("MM/dd", CultureInfo.InvariantCulture);
            // Split the single Steam feed the way launcher tabs do:
            // maintenance/patch posts are Notices, event posts are Events.
            string tab = title.Contains("Maintenance", StringComparison.OrdinalIgnoreCase) ||
                         title.Contains("Patch", StringComparison.OrdinalIgnoreCase) ||
                         title.Contains("Update", StringComparison.OrdinalIgnoreCase)
                ? "Notices"
                : title.Contains("Event", StringComparison.OrdinalIgnoreCase) ? "Events" : "News";
            result.Add(new NewsItem { Text = title, Date = date, Tab = tab, Url = url });
            if (result.Count >= 8) break;
        }
        return result;
    }
}
