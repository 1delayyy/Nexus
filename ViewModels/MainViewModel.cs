using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Threading;
using Nexus.Models;
using Nexus.Services;

namespace Nexus.ViewModels;

public class MainViewModel : ViewModelBase
{
    private readonly ConfigService _config;
    private readonly LaunchService _launch;
    private readonly LaunchDiagnosticsService _diagnostics;
    private readonly DispatcherTimer _pollTimer;
    private readonly DispatcherTimer _notificationTimer;

    public MainViewModel(ConfigService config, LaunchService launch, LaunchDiagnosticsService? diagnostics = null)
    {
        _config = config;
        _launch = launch;
        _diagnostics = diagnostics ?? new LaunchDiagnosticsService();
        _notificationTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _notificationTimer.Tick += (_, _) => { HasNotification = false; _notificationTimer.Stop(); };

        _config.Load();
        // Auto-detect installed gacha launchers (and harvest their icons/art)
        // so new installs appear without hand-editing config.json.
        var (found, _) = _config.DiscoverAndMerge();
        _scanStatus = $"Last scan: {found} gacha launcher(s) found on this PC.";

        Games = new ObservableCollection<GameCardViewModel>();
        RebuildCards();
        if (Games.Count > 0) SelectGame(Games[0]);

        News = new NewsCenterViewModel(config, ShowNewsNotification);
        Updates = new UpdateCenterViewModel(config, launch);
        Library = new LibraryViewModel(config, SelectGameById);
        Diagnostics = new DiagnosticsViewModel(config, _diagnostics, RetryGameAsync);
        News.Rebuild();
        Updates.Refresh();
        Diagnostics.Refresh();
        _ = Library.RefreshAsync();

        NavigateCommand = new RelayCommand<string>(Navigate);
        RefreshWorkspaceCommand = new RelayCommand(async () => await RefreshWorkspaceAsync());
        OpenNotificationCommand = new RelayCommand(OpenNewsNotification);
        CloseNotificationCommand = new RelayCommand(() => HasNotification = false);

        OpenConfigCommand = new RelayCommand(OpenConfigFolder);
        RefreshCommand = new RelayCommand(RefreshAll);
        RescanCommand = new RelayCommand(Rescan);
        OpenTopUpCommand = new RelayCommand<object>(OpenTopUp);
        CloseTopUpCommand = new RelayCommand(() => IsTopUpOpen = false);
        TopUpPickerCommand = new RelayCommand(() => IsTopUpPickerOpen = !IsTopUpPickerOpen);
        OpenTopUpInBrowserCommand = new RelayCommand(OpenTopUpInBrowser);
        SettingsCommand = new RelayCommand(() => IsSettingsOpen = !IsSettingsOpen);
        CloseSettingsCommand = new RelayCommand(() => IsSettingsOpen = false);
        CheckForUpdatesCommand = new RelayCommand(async () => await CheckForUpdatesAsync());

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _pollTimer.Tick += (_, _) => RefreshAll();
        _pollTimer.Start();

        // Pull the latest official announcements (Steam feed) in the
        // background so pages track new patches without blocking startup.
        RefreshNewsInBackground();
    }

    private bool _newsRefreshRunning;
    private void RefreshNewsInBackground()
    {
        if (_newsRefreshRunning) return; // startup + rescan must not overlap
        _newsRefreshRunning = true;
        // Start on the WPF dispatcher and await the HTTP work there. The feed
        // service mutates the shared config, and NewsCenterViewModel owns
        // ObservableCollections; neither may be touched from a thread-pool
        // continuation. Async HTTP still keeps the UI responsive.
        _ = RefreshNewsInBackgroundCoreAsync();
    }

    private async Task RefreshNewsInBackgroundCoreAsync()
    {
        try
        {
            int updated = await News.RefreshFeedsAsync();
            ApplyNewsRefresh(updated);
        }
        catch { /* feed is best-effort; curated news stays */ }
        finally { _newsRefreshRunning = false; }
    }

    private void ApplyNewsRefresh(int updated)
    {
        if (updated > 0)
        {
            foreach (var card in Games) card.RefreshNewsContent();
        }
        News.Rebuild();
        Updates.Refresh();
    }

    private bool _isSettingsOpen;
    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        set => SetField(ref _isSettingsOpen, value);
    }

    public RelayCommand SettingsCommand { get; }
    public RelayCommand CloseSettingsCommand { get; }

    public ObservableCollection<GameCardViewModel> Games { get; }

    private GameCardViewModel? _selectedGame;
    public GameCardViewModel? SelectedGame
    {
        get => _selectedGame;
        set => SetField(ref _selectedGame, value);
    }

    public void SelectGame(GameCardViewModel card)
    {
        foreach (var g in Games) g.IsSelected = ReferenceEquals(g, card);
        SelectedGame = card;
    }

    public void SelectGameById(string? gameId)
    {
        var card = Games.FirstOrDefault(g =>
            string.Equals(g.Id, gameId, StringComparison.OrdinalIgnoreCase));
        if (card is null && InstalledOnly)
        {
            // Opening a catalogue row from the dashboard should not be a dead
            // end when the sidebar is filtered to installed games only. Use
            // the property so the settings checkbox stays in sync.
            InstalledOnly = false;
            card = Games.FirstOrDefault(g =>
                string.Equals(g.Id, gameId, StringComparison.OrdinalIgnoreCase));
        }
        if (card is null)
        {
            if (_rebuildCardsPending && !string.IsNullOrWhiteSpace(gameId))
            {
                // The filtered collection is still being replaced because a
                // launch is in flight. Resume this navigation after the rebuild.
                _pendingRebuildGameId = gameId;
                _pendingRebuildNavigateToGame = true;
                StatusMessage = $"Opening {gameId}…";
                return;
            }
            StatusMessage = "This game is not available in the current library view.";
            return;
        }
        SelectGame(card);
        Navigate("game");
    }

    // ----- global workspace: Library / Updates / News / Diagnostics -----
    public LibraryViewModel Library { get; }
    public UpdateCenterViewModel Updates { get; }
    public NewsCenterViewModel News { get; }
    public DiagnosticsViewModel Diagnostics { get; }

    public RelayCommand<string> NavigateCommand { get; }
    public RelayCommand RefreshWorkspaceCommand { get; }
    public RelayCommand OpenNotificationCommand { get; }
    public RelayCommand CloseNotificationCommand { get; }

    private string _activePage = "game";
    public string ActivePage
    {
        get => _activePage;
        private set
        {
            if (!SetField(ref _activePage, value)) return;
            OnPropertyChanged(nameof(IsWorkspaceOpen));
            OnPropertyChanged(nameof(IsGamePageVisible));
            OnPropertyChanged(nameof(IsLibraryPage));
            OnPropertyChanged(nameof(IsUpdatesPage));
            OnPropertyChanged(nameof(IsNewsPage));
            OnPropertyChanged(nameof(IsDiagnosticsPage));
            OnPropertyChanged(nameof(WorkspaceTitle));
        }
    }

    public bool IsWorkspaceOpen => ActivePage != "game";
    public bool IsGamePageVisible => ActivePage == "game";
    public bool IsLibraryPage => ActivePage == "library";
    public bool IsUpdatesPage => ActivePage == "updates";
    public bool IsNewsPage => ActivePage == "news";
    public bool IsDiagnosticsPage => ActivePage == "diagnostics";
    public string WorkspaceTitle => ActivePage switch
    {
        "library" => "LIBRARY INSIGHTS",
        "updates" => "GAME UPDATES",
        "news" => "NEWS & EVENTS",
        "diagnostics" => "LAUNCH DIAGNOSTICS",
        _ => "NEXUS",
    };

    private void Navigate(string? page)
    {
        ActivePage = string.IsNullOrWhiteSpace(page) ? "game" : page;
        _ = RefreshWorkspaceAsync();
    }

    private async Task RefreshWorkspaceAsync()
    {
        try
        {
            switch (ActivePage)
            {
                case "library": await Library.RefreshAsync(); break;
                case "updates": Updates.Refresh(); break;
                case "news":
                    int newsUpdated = await News.RefreshFeedsAsync();
                    ApplyNewsRefresh(newsUpdated);
                    break;
                case "diagnostics": Diagnostics.Refresh(); break;
            }
        }
        catch (Exception ex) { StatusMessage = $"Workspace refresh failed: {ex.Message}"; }
    }

    private async Task<bool> RetryGameAsync(DiagnosticRetryRequest request)
    {
        string gameId = request.GameId;
        var card = Games.FirstOrDefault(g =>
            string.Equals(g.Id, gameId, StringComparison.OrdinalIgnoreCase));
        bool started = false;
        if (card is not null)
        {
            if (card.IsBusy)
            {
                StatusMessage = $"{card.Name} is already busy.";
                return false;
            }
            await card.RetryWithLauncherAsync(request.OptionId);
            StatusMessage = card.StatusText;
            started = !card.LastLaunchFailed;
        }
        else
        {
            var game = _config.Config.Games.FirstOrDefault(g =>
                string.Equals(g.Id, gameId, StringComparison.OrdinalIgnoreCase));
            if (game is null)
            {
                StatusMessage = "This game is no longer in the catalogue.";
                return false;
            }
            var setting = _config.GetSetting(game);
            LaunchOption? option = null;
            if (!string.IsNullOrWhiteSpace(request.OptionId))
            {
                option = game.GetOption(request.OptionId);
                if (option is null)
                {
                    StatusMessage = $"The recorded install option '{request.OptionId}' no longer exists for {game.Name}.";
                    Diagnostics.Refresh();
                    return false;
                }
            }
            var result = await _launch.LaunchWithOfficialLauncherAsync(
                game, option, setting, message => StatusMessage = message);
            started = result != LaunchResult.Failed;
            if (!started && string.IsNullOrWhiteSpace(StatusMessage))
                StatusMessage = $"The official launch route could not be started for {game.Name}.";
        }
        Diagnostics.Refresh();
        return started;
    }

    private void OpenNewsNotification()
    {
        HasNotification = false;
        _notificationTimer.Stop();
        Navigate("news");
    }

    private void ShowNewsNotification(NewsCenterItem item)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(() => ShowNewsNotification(item));
            return;
        }
        if (HasNotification)
        {
            // Aggregate a burst of watched-game arrivals instead of letting the
            // last callback overwrite the earlier banner content.
            if (!NotificationTitle.Contains(item.GameName, StringComparison.OrdinalIgnoreCase))
                NotificationTitle = string.IsNullOrWhiteSpace(NotificationTitle)
                    ? item.GameName
                    : $"{NotificationTitle}, {item.GameName}";
            NotificationMessage = string.IsNullOrWhiteSpace(NotificationMessage)
                ? item.Title
                : $"{NotificationMessage}{Environment.NewLine}{item.Title}";
        }
        else
        {
            NotificationTitle = item.GameName;
            NotificationMessage = item.Title;
        }
        HasNotification = true;
        _notificationTimer.Stop();
        _notificationTimer.Start();
    }

    private string _notificationTitle = "";
    public string NotificationTitle { get => _notificationTitle; private set => SetField(ref _notificationTitle, value); }
    private string _notificationMessage = "";
    public string NotificationMessage { get => _notificationMessage; private set => SetField(ref _notificationMessage, value); }
    private bool _hasNotification;
    public bool HasNotification { get => _hasNotification; set => SetField(ref _hasNotification, value); }

    public string Title => "NEXUS";
    public string Subtitle => "Your gacha library, one click away.";

    /// <summary>This build's version (e.g. "1.0.0"). The informational
    /// version carries a "+<commit>" suffix in git builds — strip it.</summary>
    public string CurrentVersion
    {
        get
        {
            string info = Assembly.GetExecutingAssembly()
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "1.0.0";
            int cut = info.IndexOfAny(new[] { '+', '-' });
            return cut > 0 ? info[..cut] : info;
        }
    }

    // ----- Nexus self-updater -----
    public RelayCommand CheckForUpdatesCommand { get; }

    private bool _isCheckingForUpdates;
    public bool IsCheckingForUpdates
    {
        get => _isCheckingForUpdates;
        set { if (SetField(ref _isCheckingForUpdates, value)) OnPropertyChanged(nameof(CanCheckForUpdates)); }
    }
    public bool CanCheckForUpdates => !IsCheckingForUpdates;

    private string _updateStatus = "";
    public string UpdateStatus
    {
        get => _updateStatus;
        set => SetField(ref _updateStatus, value);
    }

    private async Task CheckForUpdatesAsync()
    {
        if (IsCheckingForUpdates) return;
        IsCheckingForUpdates = true;
        UpdateStatus = "Checking for updates…";
        try
        {
            var info = await UpdateService.CheckAsync(CurrentVersion);
            if (info is null)
            {
                UpdateStatus = $"You're on the latest version (v{CurrentVersion}).";
                return;
            }
            UpdateStatus = $"Nexus v{info.Version} is available — downloading…";
            var progress = new Progress<double>(pct => UpdateStatus = $"Downloading Nexus v{info.Version}… {pct:0}%");
            string installer = await UpdateService.DownloadAsync(info, progress);
            UpdateStatus = $"Installing Nexus v{info.Version}…";
            UpdateService.Install(installer);
        }
        catch (Exception ex)
        {
            UpdateStatus = $"Update check failed: {ex.Message}";
        }
        finally { IsCheckingForUpdates = false; }
    }

    private string _statusMessage = "";
    public string StatusMessage
    {
        get => _statusMessage;
        set => SetField(ref _statusMessage, value);
    }

    public RelayCommand OpenConfigCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand RescanCommand { get; }

    // ----- embedded top-up view -----
    /// <summary>Raised so the window can navigate its WebView2 to the chosen top-up site.</summary>
    public event Action<string, string>? TopUpRequested;

    private bool _isTopUpOpen;
    public bool IsTopUpOpen { get => _isTopUpOpen; set => SetField(ref _isTopUpOpen, value); }

    /// <summary>Game-picker panel (in-app overlay, not a Popup window).</summary>
    private bool _isTopUpPickerOpen;
    public bool IsTopUpPickerOpen { get => _isTopUpPickerOpen; set => SetField(ref _isTopUpPickerOpen, value); }

    public RelayCommand TopUpPickerCommand { get; }

    private string _topUpGameName = "";
    public string TopUpGameName { get => _topUpGameName; set => SetField(ref _topUpGameName, value); }

    private string _topUpUrl = "";
    public string TopUpUrl { get => _topUpUrl; set => SetField(ref _topUpUrl, value); }

    private bool _isTopUpLoading;
    public bool IsTopUpLoading { get => _isTopUpLoading; set => SetField(ref _isTopUpLoading, value); }

    public RelayCommand<object> OpenTopUpCommand { get; }
    public RelayCommand CloseTopUpCommand { get; }
    public RelayCommand OpenTopUpInBrowserCommand { get; }

    private void OpenTopUp(object? parameter)
    {
        if (parameter is not GameCardViewModel card || string.IsNullOrWhiteSpace(card.TopUpUrl)) return;
        TopUpGameName = card.Name;
        TopUpUrl = card.TopUpUrl;
        IsTopUpPickerOpen = false;
        IsTopUpOpen = true;
        TopUpRequested?.Invoke(card.Name, card.TopUpUrl);
    }

    private void OpenTopUpInBrowser()
    {
        if (string.IsNullOrWhiteSpace(TopUpUrl)) return;
        try { Process.Start(new ProcessStartInfo(TopUpUrl) { UseShellExecute = true }); }
        catch { /* user can copy the URL from the header */ }
    }

    private string _scanStatus = "";
    public string ScanStatus
    {
        get => _scanStatus;
        set => SetField(ref _scanStatus, value);
    }

    /// <summary>Show only auto-detected (installed) games in the library, hiding catalogue entries that aren't on this PC.</summary>
    public bool InstalledOnly
    {
        get => _config.Config.InstalledOnly;
        set
        {
            if (_config.Config.InstalledOnly == value) return;
            _config.Config.InstalledOnly = value;
            _config.Save();
            OnPropertyChanged();
            string? selectedId = SelectedGame?.Id;
            RebuildCards();
            var keep = Games.FirstOrDefault(g => g.Id == selectedId);
            if (keep is not null) SelectGame(keep);
            else if (Games.Count > 0) SelectGame(Games[0]);
            else SelectedGame = null;
        }
    }

    private bool _rebuildCardsPending;
    private string? _pendingRebuildGameId;
    private bool _pendingRebuildNavigateToGame;

    private void RebuildCards()
    {
        // Rebuilding replaces live cards: an in-flight launch (IsBusy) would
        // lose its state and could be launched twice. Defer until it settles;
        // the 3-second poll retries the pending rebuild.
        if (Games.Any(g => g.IsBusy))
        {
            _rebuildCardsPending = true;
            return;
        }
        _rebuildCardsPending = false;
        string? selectedId = SelectedGame?.Id;
        var previousCards = Games.ToDictionary(g => g.Id);
        Games.Clear();
        foreach (var game in _config.Config.Games)
        {
            if (InstalledOnly && !LaunchService.IsInstalled(game)) continue;
            var setting = _config.GetSetting(game);
            var card = new GameCardViewModel(game, setting, _config, _launch);
            if (previousCards.TryGetValue(game.Id, out var previous)) card.CopyRuntimeSessionFrom(previous);
            card.SelectHandler = () => { SelectGame(card); Navigate("game"); };
            Games.Add(card);
        }
        // Keep the user on the game they were viewing when possible.
        var keep = Games.FirstOrDefault(g => g.Id == selectedId);
        if (keep is not null) SelectGame(keep);
        else if (Games.Count > 0) SelectGame(Games[0]);
        else SelectedGame = null;
    }

    private bool _isScanning;
    public bool IsScanning
    {
        get => _isScanning;
        private set { if (SetField(ref _isScanning, value)) OnPropertyChanged(nameof(CanRescan)); }
    }
    public bool CanRescan => !_isScanning;

    /// <summary>Re-run detection (new installs, harvested art) and rebuild the sidebar.</summary>
    public void Rescan()
    {
        if (IsScanning) return; // DiscoverAndMerge is synchronous; ignore double-clicks
        IsScanning = true;
        try
        {
            var (found, changed) = _config.DiscoverAndMerge();
            ScanStatus = changed
                ? $"Rescan complete: {found} gacha launcher(s) found, library updated."
                : $"Rescan complete: {found} gacha launcher(s) found, no changes.";
            if (changed) RebuildCards();
            News.Rebuild();
            Updates.Refresh();
            Diagnostics.Refresh();
            _ = Library.RefreshAsync();
            RefreshAll();
            RefreshNewsInBackground();
        }
        finally { IsScanning = false; }
    }

    public void RefreshAll()
    {
        foreach (var card in Games) card.RefreshRunning();
        if (_rebuildCardsPending && !Games.Any(g => g.IsBusy)) RebuildCards();
        if (_pendingRebuildGameId is { } pendingGameId)
        {
            var pendingCard = Games.FirstOrDefault(g =>
                string.Equals(g.Id, pendingGameId, StringComparison.OrdinalIgnoreCase));
            bool navigateToGame = _pendingRebuildNavigateToGame;
            _pendingRebuildGameId = null;
            _pendingRebuildNavigateToGame = false;
            if (pendingCard is not null)
            {
                SelectGame(pendingCard);
                if (navigateToGame) Navigate("game");
            }
        }
        if (IsUpdatesPage) Updates.Refresh();
        if (IsDiagnosticsPage) Diagnostics.Refresh();
        if (IsLibraryPage) Library.RefreshPlayActivity();
    }

    internal void FinalizeRuntimeSessions()
    {
        foreach (var card in Games) card.FinalizePlaySession();
    }

    private void OpenConfigFolder()
    {
        try
        {
            if (!Directory.Exists(_config.ConfigDir)) Directory.CreateDirectory(_config.ConfigDir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_config.ConfigDir}\"") { UseShellExecute = true });
        }
        catch { /* ignore */ }
    }
}