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
    private readonly DispatcherTimer _pollTimer;

    public MainViewModel(ConfigService config, LaunchService launch)
    {
        _config = config;
        _launch = launch;

        _config.Load();
        // Auto-detect installed gacha launchers (and harvest their icons/art)
        // so new installs appear without hand-editing config.json.
        var (found, _) = _config.DiscoverAndMerge();
        _scanStatus = $"Last scan: {found} gacha launcher(s) found on this PC.";

        Games = new ObservableCollection<GameCardViewModel>();
        RebuildCards();
        if (Games.Count > 0) SelectGame(Games[0]);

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
        _ = Task.Run(async () =>
        {
            try
            {
                int updated = await NewsFeedService.RefreshAsync(_config);
                if (updated > 0)
                {
                    var dispatcher = System.Windows.Application.Current?.Dispatcher;
                    dispatcher?.BeginInvoke(() =>
                    {
                        RebuildCards();
                        if (Games.Count > 0) SelectGame(Games[0]);
                    });
                }
            }
            catch { /* feed is best-effort; curated news stays */ }
            finally { _newsRefreshRunning = false; }
        });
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
            string? selectedId = SelectedGame?.Id;
            RebuildCards();
            var keep = Games.FirstOrDefault(g => g.Id == selectedId);
            if (keep is not null) SelectGame(keep);
            else if (Games.Count > 0) SelectGame(Games[0]);
            else SelectedGame = null;
        }
    }

    private void RebuildCards()
    {
        // Rebuilding replaces live cards: an in-flight launch (IsBusy) would
        // lose its state and could be launched twice. Defer until it settles.
        if (Games.Any(g => g.IsBusy)) return;
        string? selectedId = SelectedGame?.Id;
        Games.Clear();
        foreach (var game in _config.Config.Games)
        {
            if (InstalledOnly && !game.Detected) continue;
            var setting = _config.GetSetting(game);
            var card = new GameCardViewModel(game, setting, _config, _launch);
            card.SelectHandler = () => SelectGame(card);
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
            if (changed)
            {
                RebuildCards();
                if (Games.Count > 0) SelectGame(Games[0]);
            }
            RefreshAll();
            RefreshNewsInBackground();
        }
        finally { IsScanning = false; }
    }

    public void RefreshAll()
    {
        foreach (var card in Games) card.RefreshRunning();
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