using System.Collections.ObjectModel;
using System.Diagnostics;
using Nexus.Models;
using Nexus.Services;

namespace Nexus.ViewModels;

/// <summary>
/// A unified, filterable inbox for the news entries on every game's home page.
/// </summary>
public class NewsCenterViewModel : ViewModelBase
{
    private readonly ConfigService _config;
    private readonly Action<NewsCenterItem>? _notify;
    private readonly Func<ConfigService, IList<string>, Task<int>> _refreshFeeds;
    private readonly List<NewsCenterItem> _allItems = new();

    private string _selectedCategory = "All";
    private string _selectedGameId = "";
    private string _searchText = "";

    private bool _watchOnly;
    private bool _isRefreshing;
    private bool _rebuildingFilters;
    private string _status = "";
    private int _unreadCount;
    private bool _hasItems;

    public NewsCenterViewModel(
        ConfigService config,
        Action<NewsCenterItem>? notify = null,
        Func<ConfigService, IList<string>, Task<int>>? refreshFeeds = null)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _notify = notify;
        // The production path always uses the publisher feeds. The optional
        // delegate keeps the view-model arrival/notification logic testable
        // without replacing any persisted state or official actions.
        _refreshFeeds = refreshFeeds ?? ((cfg, failures) => NewsFeedService.RefreshAsync(cfg, failures: failures));

        RefreshCommand = new RelayCommand(
            async () => await RefreshFeedsAsync(),
            () => !IsRefreshing);
        MarkAllReadCommand = new RelayCommand(MarkAllRead);
        ClearFiltersCommand = new RelayCommand(ClearFilters);

        Rebuild();
    }

    /// <summary>The items visible after applying the current filters.</summary>
    public ObservableCollection<NewsCenterItem> Items { get; } = new();

    /// <summary>Game choices used by the news-center game filter.</summary>
    public ObservableCollection<NewsGameFilter> GameFilters { get; } = new();

    public IReadOnlyList<string> Categories { get; } = Array.AsReadOnly(new[]
    {
        "All", "News", "Notices", "Events", "Updates",
    });

    public string SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            string category = string.IsNullOrWhiteSpace(value) ? "All" : value;
            if (SetField(ref _selectedCategory, category)) Rebuild();
        }
    }

    /// <summary>
    /// The selected game ID. An empty value (or "All") means all games.
    /// </summary>
    public string SelectedGameId
    {
        get => _selectedGameId;
        set
        {
            string gameId = IsAllGames(value) ? "" : value ?? "";
            // A bound ComboBox can write an empty value back while its source
            // collection is being rebuilt. Accept that transient write without
            // re-entering Rebuild(); the rebuild restores the intended choice.
            if (_rebuildingFilters)
            {
                _selectedGameId = gameId;
                return;
            }
            if (SetField(ref _selectedGameId, gameId)) Rebuild();
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetField(ref _searchText, value ?? "")) Rebuild();
        }
    }

    public bool WatchOnly
    {
        get => _watchOnly;
        set
        {
            if (SetField(ref _watchOnly, value)) Rebuild();
        }
    }

    public bool IsRefreshing
    {
        get => _isRefreshing;
        private set => SetField(ref _isRefreshing, value);
    }

    public string Status
    {
        get => _status;
        set => SetField(ref _status, value ?? "");
    }

    /// <summary>Number of unread items in the current filtered view.</summary>
    public int UnreadCount
    {
        get => _unreadCount;
        private set => SetField(ref _unreadCount, value);
    }

    public bool HasItems
    {
        get => _hasItems;
        private set => SetField(ref _hasItems, value);
    }

    public RelayCommand RefreshCommand { get; }
    public RelayCommand MarkAllReadCommand { get; }
    public RelayCommand ClearFiltersCommand { get; }

    /// <summary>
    /// Re-reads the configured games and rebuilds the visible item collection.
    /// Read and watch state is always resolved from the persisted config.
    /// </summary>
    public void Rebuild()
    {
        EnsureConfigState();
        NewsFeedService.EnsureNewsIds(_config.Config);

        _allItems.Clear();
        foreach (var game in _config.Config.Games)
        {
            foreach (var news in game.Home.News)
            {
                if (news is not null)
                    _allItems.Add(new NewsCenterItem(this, game, news));
            }
        }

        RebuildGameFilters();
        ApplyFilters();
    }

    /// <summary>
    /// Refreshes publisher feeds and returns the number of feeds updated by
    /// <see cref="NewsFeedService.RefreshAsync"/>. Only posts whose IDs were
    /// absent from the pre-refresh snapshot can produce a notification.
    /// </summary>
    public Task<int> RefreshFeedsAsync()
    {
        // The feed service updates the shared configuration as well as this
        // view model. marshal the whole operation, not just collection updates,
        // when a caller arrives from a thread-pool thread.
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
            return dispatcher.InvokeAsync(() => RefreshFeedsCoreAsync()).Task.Unwrap();
        return RefreshFeedsCoreAsync();
    }

    private async Task<int> RefreshFeedsCoreAsync()
    {
        if (IsRefreshing) return 0;

        bool started = false;
        int updated = 0;
        try
        {
            RunOnUiThread(() =>
            {
                if (IsRefreshing) return;
                IsRefreshing = true;
                Status = "Refreshing news feeds…";
                started = true;
            });
            if (!started) return 0;

            EnsureConfigState();
            // IDs must exist before taking the baseline, otherwise the first
            // normalization would make every curated post look new.
            NewsFeedService.EnsureNewsIds(_config.Config);
            var oldIds = SnapshotNewsIds();

            var feedFailures = new List<string>();
            updated = await _refreshFeeds(_config, feedFailures);

            EnsureConfigState();
            NewsFeedService.EnsureNewsIds(_config.Config);
            var arrivals = FindArrivals(oldIds);
            var pendingNotifications = new List<(GameDefinition Game, NewsItem News)>();
            bool notificationStateChanged = false;

            foreach (var arrival in arrivals)
            {
                if (!IsWatched(arrival.Game)) continue;
                if (ContainsId(_config.Config.NotifiedNewsIds, arrival.News.Id)) continue;

                // Record before invoking client code so a re-entrant refresh or
                // callback cannot notify for the same ID twice.
                _config.Config.NotifiedNewsIds.Add(arrival.News.Id);
                notificationStateChanged = true;
                pendingNotifications.Add(arrival);
            }

            if (notificationStateChanged) _config.Save();

            RunOnUiThread(() =>
            {
                // Rebuild before notifying so the callback receives an item with
                // the same state and commands as the visible inbox items.
                Rebuild();

                if (_notify is not null)
                {
                    foreach (var arrival in pendingNotifications)
                    {
                        var item = _allItems.FirstOrDefault(candidate =>
                            string.Equals(candidate.GameId, arrival.Game.Id, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(candidate.Id, arrival.News.Id, StringComparison.OrdinalIgnoreCase));
                        item ??= new NewsCenterItem(this, arrival.Game, arrival.News);
                        try { _notify(item); }
                        catch { /* a notification consumer must not break a feed refresh */ }
                    }
                }

                string refreshStatus = updated > 0
                    ? $"Refreshed {updated} feed(s); {arrivals.Count} new post(s)."
                    : arrivals.Count > 0
                        ? $"{arrivals.Count} new post(s) found."
                        : "Feeds are up to date.";
                Status = feedFailures.Count > 0
                    ? $"{refreshStatus} {feedFailures.Count} feed(s) could not be reached — cached posts are still shown."
                    : refreshStatus;
            });
            return updated;
        }
        catch (Exception ex)
        {
            RunOnUiThread(() => Status = $"News refresh failed: {ex.Message}");
            return updated;
        }
        finally
        {
            if (started) RunOnUiThread(() => IsRefreshing = false);
        }
    }

    private static void RunOnUiThread(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) action();
        else dispatcher.Invoke(action);
    }

    private void RebuildGameFilters()
    {
        var games = _config.Config.Games;
        string selectedBefore = _selectedGameId;
        _rebuildingFilters = true;
        try
        {
            int expectedCount = games.Count + 1; // All games + one choice per game.
            bool rebuild = GameFilters.Count != expectedCount;
            if (!rebuild && (GameFilters.Count == 0 || !GameFilters[0].IsAll)) rebuild = true;
            if (!rebuild)
            {
                for (int i = 0; i < games.Count; i++)
                {
                    var filter = GameFilters[i + 1];
                    if (!string.Equals(filter.GameId, games[i].Id, StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(filter.GameName, games[i].Name, StringComparison.Ordinal))
                    {
                        rebuild = true;
                        break;
                    }
                }
            }

            if (rebuild)
            {
                GameFilters.Clear();
                GameFilters.Add(new NewsGameFilter("", "All games", SelectGame));
                foreach (var game in games)
                    GameFilters.Add(new NewsGameFilter(game.Id, game.Name, SelectGame));
            }

            // Clearing a bound collection can write an empty selection back.
            // Restore the filter that was selected before the rebuild.
            _selectedGameId = IsAllGames(selectedBefore) ? "" : selectedBefore;
        }
        finally
        {
            _rebuildingFilters = false;
        }

        foreach (var filter in GameFilters)
        {
            bool selected = filter.IsAll
                ? IsAllGames(SelectedGameId)
                : !IsAllGames(SelectedGameId) &&
                  string.Equals(filter.GameId, SelectedGameId, StringComparison.OrdinalIgnoreCase);
            filter.SetSelectedSilently(selected);
        }
    }

    private void SelectGame(string gameId) => SelectedGameId = gameId;

    private void ApplyFilters()
    {
        Items.Clear();
        foreach (var item in _allItems)
            if (MatchesFilters(item)) Items.Add(item);
        RefreshSummary();
    }

    private bool MatchesFilters(NewsCenterItem item)
    {
        if (!IsAllGames(SelectedGameId) &&
            !string.Equals(item.GameId, SelectedGameId, StringComparison.OrdinalIgnoreCase))
            return false;

        if (!MatchesCategory(item.Category, SelectedCategory)) return false;
        if (WatchOnly && !item.IsWatched) return false;

        string search = SearchText.Trim();
        if (search.Length == 0) return true;

        return ContainsSearch(item.Title, search) ||
               ContainsSearch(item.GameName, search) ||
               ContainsSearch(item.Category, search) ||
               ContainsSearch(item.Detail, search) ||
               ContainsSearch(item.Url, search) ||
               ContainsSearch(item.Date, search);
    }

    private static bool MatchesCategory(string category, string selected)
    {
        if (string.Equals(selected, "All", StringComparison.OrdinalIgnoreCase)) return true;
        // NewsItem defines an empty Tab as visible under every launcher tab.
        if (string.IsNullOrWhiteSpace(category)) return true;
        if (string.Equals(category, selected, StringComparison.OrdinalIgnoreCase)) return true;

        // Silver Palace calls its notice tab "Bulletins", and update posts are
        // filed as Notices. Expose both through the unified category filters
        // without changing the publisher's source tab.
        bool noticesFilter = string.Equals(selected, "Notices", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(selected, "Updates", StringComparison.OrdinalIgnoreCase);
        return noticesFilter &&
               (string.Equals(category, "Bulletins", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(category, "Bulletin", StringComparison.OrdinalIgnoreCase));
    }

    private static bool ContainsSearch(string value, string search)
        => !string.IsNullOrEmpty(value) && value.Contains(search, StringComparison.OrdinalIgnoreCase);

    private static bool IsAllGames(string? gameId)
        => string.IsNullOrWhiteSpace(gameId) ||
           string.Equals(gameId, "All", StringComparison.OrdinalIgnoreCase) ||
           gameId == "*";

    private void RefreshSummary()
    {
        UnreadCount = Items.Count(item => !item.IsRead);
        HasItems = Items.Count > 0;
    }

    private void MarkAllRead()
    {
        EnsureConfigState();
        bool changed = false;
        foreach (var item in _allItems)
        {
            if (string.IsNullOrWhiteSpace(item.Id)) continue;
            if (!ContainsId(_config.Config.ReadNewsIds, item.Id))
            {
                _config.Config.ReadNewsIds.Add(item.Id);
                changed = true;
            }
            item.UpdateReadState(true);
        }

        if (changed) _config.Save();
        RefreshSummary();
        Status = "All news marked as read.";
    }

    private void ClearFilters()
    {
        SetField(ref _selectedCategory, "All", nameof(SelectedCategory));
        SetField(ref _selectedGameId, "", nameof(SelectedGameId));
        SetField(ref _searchText, "", nameof(SearchText));
        SetField(ref _watchOnly, false, nameof(WatchOnly));
        Rebuild();
        Status = "Filters cleared.";
    }

    internal bool IsRead(string id) => ContainsId(_config.Config.ReadNewsIds, id);

    internal bool IsWatched(GameDefinition game) => _config.GetSetting(game).WatchNews;

    internal void SetRead(NewsCenterItem item, bool value)
    {
        EnsureConfigState();
        bool changed = false;
        if (!string.IsNullOrWhiteSpace(item.Id))
        {
            if (value)
            {
                if (!ContainsId(_config.Config.ReadNewsIds, item.Id))
                {
                    _config.Config.ReadNewsIds.Add(item.Id);
                    changed = true;
                }
            }
            else
            {
                changed = _config.Config.ReadNewsIds.RemoveWhere(id =>
                    string.Equals(id, item.Id, StringComparison.OrdinalIgnoreCase)) > 0;
            }
        }

        if (changed) _config.Save();
        item.UpdateReadState(value);
        if (!string.IsNullOrWhiteSpace(item.Id))
        {
            foreach (var candidate in _allItems)
                if (string.Equals(candidate.Id, item.Id, StringComparison.OrdinalIgnoreCase))
                    candidate.UpdateReadState(value);
        }
        RefreshSummary();
    }

    internal void SetWatch(NewsCenterItem item, bool value)
    {
        EnsureConfigState();
        var game = _config.Config.Games.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, item.GameId, StringComparison.OrdinalIgnoreCase));
        if (game is null)
        {
            item.UpdateWatchState(value);
            return;
        }

        var setting = _config.GetSetting(game);
        if (setting.WatchNews != value)
        {
            setting.WatchNews = value;
            _config.Save();
        }

        item.UpdateWatchState(value);
        foreach (var candidate in _allItems)
            if (string.Equals(candidate.GameId, item.GameId, StringComparison.OrdinalIgnoreCase))
                candidate.UpdateWatchState(value);

        if (WatchOnly) ApplyFilters();
        else RefreshSummary();
    }

    internal void Open(NewsCenterItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Url))
        {
            Status = "This news post does not have a link.";
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(item.Url) { UseShellExecute = true });
            Status = $"Opened {item.GameName} news.";
        }
        catch (Exception ex)
        {
            Status = $"Could not open the news article: {ex.Message}";
        }
    }

    private Dictionary<string, HashSet<string>> SnapshotNewsIds()
    {
        var snapshot = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var game in _config.Config.Games)
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var news in game.Home.News)
                if (!string.IsNullOrWhiteSpace(news.Id)) ids.Add(news.Id);
            snapshot[game.Id] = ids;
        }
        return snapshot;
    }

    private List<(GameDefinition Game, NewsItem News)> FindArrivals(
        Dictionary<string, HashSet<string>> oldIds)
    {
        var arrivals = new List<(GameDefinition Game, NewsItem News)>();
        foreach (var game in _config.Config.Games)
        {
            // A game first seen during a refresh is an initial snapshot too;
            // do not notify for all of its pre-existing posts.
            if (!oldIds.TryGetValue(game.Id, out var before)) continue;
            foreach (var news in game.Home.News)
            {
                if (news is null || string.IsNullOrWhiteSpace(news.Id)) continue;
                if (!before.Contains(news.Id)) arrivals.Add((game, news));
            }
        }
        return arrivals;
    }

    private void EnsureConfigState()
    {
        var config = _config.Config;
        config.Games ??= new List<GameDefinition>();
        config.User ??= new Dictionary<string, GameUserSetting>();
        config.ReadNewsIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        config.NotifiedNewsIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var game in config.Games)
        {
            game.Home ??= new LauncherHome();
            game.Home.News ??= new List<NewsItem>();
        }
    }

    private static bool ContainsId(HashSet<string> ids, string id)
        => !string.IsNullOrWhiteSpace(id) && ids.Any(candidate =>
            string.Equals(candidate, id, StringComparison.OrdinalIgnoreCase));
}

/// <summary>One game's entry in the news-center filter list.</summary>
public class NewsGameFilter : ViewModelBase
{
    private readonly Action<string>? _select;
    private bool _isSelected;

    public NewsGameFilter(string gameId, string gameName, Action<string>? select = null)
    {
        GameId = gameId ?? "";
        GameName = gameName ?? "";
        _select = select;
        SelectCommand = new RelayCommand(() => _select?.Invoke(GameId));
    }

    public string GameId { get; }
    public string Id => GameId;
    public string GameName { get; }
    public bool IsAll => string.IsNullOrEmpty(GameId);
    public string Name => IsAll ? "All games" : GameName;
    public string DisplayName => Name;
    public RelayCommand SelectCommand { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetField(ref _isSelected, value))
                _select?.Invoke(value ? GameId : "");
        }
    }

    internal void SetSelectedSilently(bool value) => SetField(ref _isSelected, value, nameof(IsSelected));

    public override string ToString() => Name;
}

/// <summary>A single row in the unified news center.</summary>
public class NewsCenterItem : ViewModelBase
{
    private readonly NewsCenterViewModel _owner;
    private bool _isRead;
    private bool _isWatched;

    internal NewsCenterItem(NewsCenterViewModel owner, GameDefinition game, NewsItem news)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        Id = news.Id ?? "";
        GameId = game.Id ?? "";
        GameName = game.Name ?? "";
        Title = news.Text ?? "";
        Date = news.Date ?? "";
        Category = news.Tab ?? "";
        Url = news.Url ?? "";
        Detail = news.Detail ?? "";
        _isRead = owner.IsRead(Id);
        _isWatched = owner.IsWatched(game);

        OpenCommand = new RelayCommand(Open);
        ToggleWatchCommand = new RelayCommand(() => IsWatched = !IsWatched);
        MarkReadCommand = new RelayCommand(() => _owner.SetRead(this, true));
    }

    public string Id { get; }
    public string GameId { get; }
    public string GameName { get; }
    public string Title { get; }
    public string Date { get; }
    public string Category { get; }
    public string Url { get; }
    public string Detail { get; }

    public bool IsRead
    {
        get => _isRead;
        set
        {
            if (_isRead != value) _owner.SetRead(this, value);
        }
    }

    public bool IsWatched
    {
        get => _isWatched;
        set
        {
            if (_isWatched != value) _owner.SetWatch(this, value);
        }
    }

    public bool IsNew => !IsRead;

    public RelayCommand OpenCommand { get; }
    public RelayCommand ToggleWatchCommand { get; }
    public RelayCommand MarkReadCommand { get; }

    internal void UpdateReadState(bool value)
    {
        if (SetField(ref _isRead, value, nameof(IsRead))) OnPropertyChanged(nameof(IsNew));
    }

    internal void UpdateWatchState(bool value) => SetField(ref _isWatched, value, nameof(IsWatched));

    private void Open()
    {
        // Opening a post consumes its unread state even when its URL is empty
        // or the shell cannot launch it.
        _owner.SetRead(this, true);
        _owner.Open(this);
    }
}
