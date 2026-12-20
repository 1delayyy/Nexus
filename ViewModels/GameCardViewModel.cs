using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using Nexus.Models;
using Nexus.Services;

namespace Nexus.ViewModels;

public class GameCardViewModel : ViewModelBase
{
    private static readonly LaunchStrategy[] StrategyOrder =
        { LaunchStrategy.Auto, LaunchStrategy.Direct, LaunchStrategy.Hidden };

    private readonly GameDefinition _game;
    private readonly GameUserSetting _setting;
    private readonly ConfigService _config;
    private readonly LaunchService _launch;

    public GameCardViewModel(GameDefinition game, GameUserSetting setting, ConfigService config, LaunchService launch)
    {
        _game = game;
 _setting = setting;
        _config = config;
        _launch = launch;

        LaunchCommand = new RelayCommand(async () => await LaunchAsync(), () => !IsBusy);
        PrimaryActionCommand = new RelayCommand(async () => await PrimaryActionAsync(), () => !IsBusy);
        OpenFolderCommand = new RelayCommand(OpenFolder);
        CycleOptionCommand = new RelayCommand(CycleOption);
        CycleStrategyCommand = new RelayCommand(CycleStrategy);
        SelectOptionCommand = new RelayCommand<string>(SelectOption);
        SetStrategyCommand = new RelayCommand<LaunchStrategy>(s => SelectedStrategy = s);
        InstallCommand = new RelayCommand(Install);
        OpenSteamStoreCommand = new RelayCommand(OpenSteamStore);
        OpenEpicStoreCommand = new RelayCommand(OpenEpicStore);
        OpenOfficialDownloadCommand = new RelayCommand(OpenOfficialDownload);
        CheckUpdatesCommand = new RelayCommand(async () => await CheckUpdatesAsync());
        SelectCommand = new RelayCommand(() => SelectHandler?.Invoke());
        HighlightCommand = new RelayCommand(() => OpenUrl(Home.HighlightUrl, "Highlight"));
        OpenEventCommand = new RelayCommand(OpenEvent);
        SelectNewsCommand = new RelayCommand<NewsItem>(SelectNews);
        SocialCommand = new RelayCommand<SocialItemViewModel>(OpenSocial);

        // Launcher-page tabs + news filtering.
        foreach (var tabName in Home.Tabs)
            Tabs.Add(new TabViewModel(tabName, () => SelectTab(tabName)));
        if (Tabs.Count > 0) Tabs[0].IsSelected = true;
        RefreshNews();

        if (Home.SocialLinks.Count > 0)
        {
            foreach (var link in Home.SocialLinks) SocialItems.Add(new SocialItemViewModel(link, _config));
        }
        else
        {
            foreach (var icon in Home.Social)
                SocialItems.Add(new SocialItemViewModel(new SocialLink { Icon = icon }, _config));
        }

        for (int i = 0; i < EventBanners.Count; i++)
        {
            int index = i;
            BannerDots.Add(new BannerDot(index, new RelayCommand(() => SelectedBannerIndex = index))
            {
                IsSelected = index == 0,
            });
        }
    }

    /// <summary>Set by the parent so clicking a sidebar logo selects this game.</summary>
    public Action? SelectHandler { get; set; }
    public RelayCommand SelectCommand { get; }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }

    public string Id => _game.Id;
    public bool UseRailLayout => string.Equals(_game.Layout, "rail", StringComparison.OrdinalIgnoreCase);
    public string Name => _game.Name;
    public string Tagline => _game.Tagline;
    public string AccentHex => _game.Accent;
    public IReadOnlyList<LaunchOption> Options => _game.Options;
    public bool HasOptions => _game.Options.Count > 0;
    public bool HasMultipleOptions => _game.Options.Count > 1;

    public string? LogoPath => Resolve(_game.Logo);
    public bool HasLogo => LogoPath is not null && File.Exists(LogoPath);

    // ----- launcher home content -----
    public LauncherHome Home => _game.Home;
    public bool HasVersion => !string.IsNullOrEmpty(Home.VersionTitle);
    public bool HasHeadline => !string.IsNullOrEmpty(Home.Headline);
    public bool HasSubheadline => !string.IsNullOrEmpty(Home.Subheadline);
    public bool HasHighlight => !string.IsNullOrEmpty(Home.Highlight);
    public bool HasEvent => !string.IsNullOrEmpty(Home.EventTitle) || !string.IsNullOrEmpty(Home.EventText);
    public bool HasNews => Home.News.Count > 0;
    public bool HasTabs => Home.Tabs.Count > 0;
    public bool ShowPanel => !UseRailLayout && HasTabs;
    public bool HasSocial => Home.Social.Count > 0;
    public bool HasVersionInfo => !string.IsNullOrEmpty(Home.VersionInfo);

    public Color AccentColor => ColorFromString(_game.Accent);
    public Color AccentDarkColor => Darken(AccentColor, 0.45);
    public Color AccentGlowColor => Color.FromArgb(110, AccentColor.R, AccentColor.G, AccentColor.B);
    public SolidColorBrush AccentBrush => new SolidColorBrush(AccentColor);

    // ----- launcher page: tabs, news, event, download -----
    public ObservableCollection<TabViewModel> Tabs { get; } = new();
    public ObservableCollection<NewsItem> VisibleNews { get; } = new();
    public bool HasVisibleNews => VisibleNews.Count > 0;
    public string? SelectedTab => Tabs.FirstOrDefault(t => t.IsSelected)?.Name;

    private NewsItem? _selectedNews;
    public NewsItem? SelectedNews
    {
        get => _selectedNews;
        set { if (SetField(ref _selectedNews, value)) OnPropertyChanged(nameof(SelectedNewsDetail)); }
    }
    public string SelectedNewsDetail => string.IsNullOrEmpty(SelectedNews?.Detail) ? "" : SelectedNews.Detail;
    public bool HasSelectedNewsDetail => !string.IsNullOrEmpty(SelectedNewsDetail);

    private bool _eventExpanded;
    public bool EventExpanded
    {
        get => _eventExpanded;
        set => SetField(ref _eventExpanded, value);
    }

    public RelayCommand HighlightCommand { get; }
    public RelayCommand OpenEventCommand { get; }

    // ----- rail layout: event banner carousel -----
    /// <summary>Configured banners, falling back to the game's main splash art.</summary>
    public IReadOnlyList<string> EventBanners
        => Home.EventBanners.Count > 0
            ? Home.EventBanners
            : (_game.Art is not null ? new[] { _game.Art } : Array.Empty<string>());

    public bool HasEventBanners => EventBanners.Count > 0;

    private int _selectedBannerIndex;
    public int SelectedBannerIndex
    {
        get => _selectedBannerIndex;
        set
        {
            if (SetField(ref _selectedBannerIndex, value))
            {
                foreach (var dot in BannerDots) dot.IsSelected = dot.Index == value;
                OnPropertyChanged(nameof(CurrentBannerPath));
            }
        }
    }

    public string? CurrentBannerPath
    {
        get
        {
            if (!HasEventBanners) return null;
            var path = Resolve(EventBanners[Math.Clamp(SelectedBannerIndex, 0, EventBanners.Count - 1)]);
            return path is not null && File.Exists(path) ? path : null;
        }
    }

    /// <summary>Carousel dots for the banner (first is the active slide).</summary>
    public ObservableCollection<BannerDot> BannerDots { get; } = new();

    public class BannerDot : ViewModelBase
    {
        public BannerDot(int index, RelayCommand selectCommand)
        {
            Index = index;
            SelectCommand = selectCommand;
        }

        public int Index { get; }
        public RelayCommand SelectCommand { get; }

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set => SetField(ref _isSelected, value);
        }
    }
    public RelayCommand<NewsItem> SelectNewsCommand { get; }
    public RelayCommand<SocialItemViewModel> SocialCommand { get; }

    /// <summary>Social buttons: brand logos with real URLs when known, otherwise glyph placeholders.</summary>
    public ObservableCollection<SocialItemViewModel> SocialItems { get; } = new();

    public bool HasSocialItems => SocialItems.Count > 0;

    private void OpenUrl(string? url, string what)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            StatusText = $"No {what.ToLowerInvariant()} page is linked for this game yet.";
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText = $"Could not open {what}: {ex.Message}";
        }
    }

    private void OpenEvent()
    {
        if (!string.IsNullOrWhiteSpace(Home.EventUrl)) OpenUrl(Home.EventUrl, "event page");
        else EventExpanded = !EventExpanded;
    }

    private void OpenSocial(SocialItemViewModel? link)
    {
        if (link is not null && !string.IsNullOrWhiteSpace(link.Url)) OpenUrl(link.Url, link.Name);
        else StatusText = "That social link isn't configured for this game yet.";
    }

    private void SelectTab(string name)
    {
        foreach (var t in Tabs) t.IsSelected = t.Name == name;
        SelectedNews = null;
        RefreshNews();
    }

    private void RefreshNews()
    {
        // Land on the first tab that actually has posts, so a game whose
        // feed only fills Notices/Events doesn't open on an empty News tab.
        var tab = SelectedTab;
        if (!HasNewsForTab(tab) && Tabs.Any(t => HasNewsForTab(t.Name)))
        {
            foreach (var t in Tabs) t.IsSelected = false;
            var first = Tabs.First(t => HasNewsForTab(t.Name));
            first.IsSelected = true;
            tab = first.Name;
        }
        VisibleNews.Clear();
        foreach (var item in Home.News)
            if (string.IsNullOrEmpty(tab) || string.IsNullOrEmpty(item.Tab) ||
                string.Equals(item.Tab, tab, StringComparison.OrdinalIgnoreCase))
                VisibleNews.Add(item);
        OnPropertyChanged(nameof(VisibleNews));
        OnPropertyChanged(nameof(HasVisibleNews));
    }

    private bool HasNewsForTab(string? tab) =>
        Home.News.Any(item => string.IsNullOrEmpty(item.Tab) ||
            (tab is not null && string.Equals(item.Tab, tab, StringComparison.OrdinalIgnoreCase)));

    private void SelectNews(NewsItem? item)
    {
        SelectedNews = item;
        // With a real URL, mirror the official launcher: open the article.
        // Without one, just show the detail line.
        if (item is not null && !string.IsNullOrWhiteSpace(item.Url)) OpenUrl(item.Url, "news article");
    }

    public string? ArtPath => Resolve(_game.Art);
    public bool HasArt => ArtPath is not null && File.Exists(ArtPath);
    public string? IconPath => Resolve(_game.Icon);

    private string? Resolve(string? path) => _config.ResolveAssetPath(path);

    // ----- install option -----
    // Games with no detected install have no options; fall back to a
    // synthetic "Not installed" option so polling/bindings never deref null.
    public LaunchOption SelectedOption => _game.GetOption(_setting.SelectedOption)
        ?? new LaunchOption { Id = "", Label = "Not installed", Mode = LaunchMode.Exe };
    public string OptionLabel => SelectedOption.Label;
    public bool IsHdrOption => SelectedOption.HdrEnabled;
    public string HdrNote => SelectedOption.HdrEnabled
        ? !string.IsNullOrWhiteSpace(SelectedOption.HdrDescription)
            ? SelectedOption.HdrDescription
            : "Native HDR: Nexus sets the hidden WINDOWS_HDR_ON registry key to 1 before launching, then starts the game directly. Requires an HDR-capable display with Windows HDR turned on."
        : "";

    /// <summary>Bindable install id (settings dropdown) — picking one persists it.</summary>
    public string? SelectedOptionId
    {
        get => _setting.SelectedOption;
        set => SelectOption(value);
    }

    /// <summary>Bring the game to the front when Play is pressed while it is already running.</summary>
    public bool FocusWhenRunning
    {
        get => _setting.FocusWhenRunning;
        set
        {
            if (_setting.FocusWhenRunning == value) return;
            _setting.FocusWhenRunning = value;
            _config.Save();
            OnPropertyChanged();
        }
    }
    public bool IsSteamOption => SelectedOption.IsSteam;

    public void CycleOption()
    {
        if (_game.Options.Count <= 1) return;
        int i = _game.Options.IndexOf(SelectedOption);
        var next = _game.Options[(i + 1) % _game.Options.Count];
        _setting.SelectedOption = next.Id;
        _config.Save();
        OnPropertyChanged(nameof(SelectedOption));
        OnPropertyChanged(nameof(OptionLabel));
        OnPropertyChanged(nameof(IsSteamOption));
        RefreshRunning();
    }

    // ----- launch strategy -----
    public IReadOnlyList<StrategyChoice> Strategies { get; } = new[]
    {
        new StrategyChoice(LaunchStrategy.Auto, "Smart (auto)"),
        new StrategyChoice(LaunchStrategy.Direct, "Direct only"),
        new StrategyChoice(LaunchStrategy.Hidden, "Hide launcher"),
    };

    public LaunchStrategy SelectedStrategy
    {
        get => _setting.Strategy;
        set
        {
            if (_setting.Strategy == value) return;
            _setting.Strategy = value; _config.Save(); OnPropertyChanged(); OnPropertyChanged(nameof(StrategyLabel));
        }
    }

    public string StrategyLabel => Strategies.FirstOrDefault(s => s.Value == SelectedStrategy)?.Label ?? "Smart (auto)";

    public void CycleStrategy()
    {
        int i = Array.IndexOf(StrategyOrder, SelectedStrategy);
        SelectedStrategy = StrategyOrder[(i + 1) % StrategyOrder.Length];
    }

    public record StrategyChoice(LaunchStrategy Value, string Label);

    // ----- runtime state -----
    private bool _isRunning;
    public bool IsRunning
    {
        get => _isRunning;
        set { if (SetField(ref _isRunning, value)) OnPropertyChanged(nameof(StartButtonText)); }
    }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetField(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(StartButtonText));
                OnPropertyChanged(nameof(CanLaunch));
            }
        }
    }

    /// <summary>The game's start label ("Play") with busy/running states.</summary>
    public string StartButtonText => IsBusy ? "STARTING…" : (IsRunning ? "RUNNING" : Home.StartLabel);
    public bool CanLaunch => !IsBusy;

    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name.Substring(0, 1).ToUpperInvariant();

    private string _statusText = "";
    private DateTime _statusSetUtc;
    public string StatusText
    {
        get => _statusText;
        set { if (SetField(ref _statusText, value)) { _statusSetUtc = DateTime.UtcNow; OnPropertyChanged(nameof(HasStatus)); } }
    }

    public bool HasStatus => !string.IsNullOrEmpty(StatusText);

    public RelayCommand LaunchCommand { get; }
    public RelayCommand PrimaryActionCommand { get; }
    public RelayCommand OpenFolderCommand { get; }
    public RelayCommand CycleOptionCommand { get; }
    public RelayCommand CycleStrategyCommand { get; }
    public RelayCommand<string> SelectOptionCommand { get; }
    public RelayCommand<LaunchStrategy> SetStrategyCommand { get; }
    public RelayCommand InstallCommand { get; }
    public RelayCommand OpenSteamStoreCommand { get; }
    public RelayCommand OpenEpicStoreCommand { get; }
    public RelayCommand OpenOfficialDownloadCommand { get; }
    public RelayCommand CheckUpdatesCommand { get; }

    public string? TopUpUrl => _game.TopUpUrl;
    public string? TopUpNote => _game.TopUpNote;
    public bool HasTopUpNote => !string.IsNullOrWhiteSpace(_game.TopUpNote);

    // ----- install state / live status -----
    public bool IsInstalled => _game.Options.Any(o =>
        (o.GameExe is not null && File.Exists(o.GameExe)) ||
        (o.LauncherExe is not null && File.Exists(o.LauncherExe)) ||
        o.IsSteam);

    public string PrimaryActionText => IsBusy ? "STARTING…" : (IsRunning ? "RUNNING" : (IsInstalled ? Home.StartLabel : "Install"));

    public string InstallStatusText
    {
        get
        {
            if (!IsInstalled) return "Not installed";
            var option = SelectedOption;
            string where = option.IsSteam ? "Steam"
                : !string.IsNullOrWhiteSpace(option.WorkingDir) && Directory.Exists(option.WorkingDir) ? option.WorkingDir
                : option.GameExe is not null ? Path.GetDirectoryName(option.GameExe) ?? "" : "";
            string version = LaunchService.TryReadInstalledVersion(option) is { } v ? $" · v{v}" : "";
            return $"Installed{version} · {where}".TrimEnd(' ', '·');
        }
    }

    private bool _isLauncherRunning;
    public bool IsLauncherRunning
    {
        get => _isLauncherRunning;
        set
        {
            if (SetField(ref _isLauncherRunning, value))
            {
                OnPropertyChanged(nameof(LiveStatusText));
                OnPropertyChanged(nameof(ShowUpdateBar));
            }
        }
    }

    // True while the launcher is actually doing work (recent CPU activity).
    // An idle launcher sitting on its Play screen is not "checking" anymore.
    private bool _launcherBusy;
    private DateTime _launcherSeenUtc;
    private DateTime? _launcherIdleSinceUtc;
    private TimeSpan? _lastLauncherCpu;

    public bool ShowUpdateBar => IsLauncherRunning && !IsRunning && _launcherBusy;

    public string LiveStatusText => IsRunning ? $"{Name} is running."
        : IsLauncherRunning && _launcherBusy ? "Launcher running — checking for updates / downloading patches…"
        : IsLauncherRunning ? "Launcher is open — update check appears finished. Close it when you're done."
        : IsInstalled ? "Ready." : "Not installed — use Install to get the game.";

    private async Task PrimaryActionAsync()
    {
        if (IsInstalled) await LaunchAsync();
        else Install();
    }

    private void SelectOption(string? id)
    {
        if (id is null) return;
        var next = _game.GetOption(id);
        if (next is null) return;
        if (string.Equals(_setting.SelectedOption, next.Id, StringComparison.OrdinalIgnoreCase)) return;
        _setting.SelectedOption = next.Id;
        _config.Save();
        OnPropertyChanged(nameof(SelectedOption));
        OnPropertyChanged(nameof(SelectedOptionId));
        OnPropertyChanged(nameof(OptionLabel));
        OnPropertyChanged(nameof(IsHdrOption));
        OnPropertyChanged(nameof(HdrNote));
        OnPropertyChanged(nameof(IsSteamOption));
        OnPropertyChanged(nameof(InstallStatusText));
        OnPropertyChanged(nameof(PrimaryActionText));
        RefreshRunning();
    }

    public bool HasSteamStore => _game.SteamAppId.HasValue;
    public bool HasEpicStore => !string.IsNullOrWhiteSpace(_game.EpicStoreUrl);
    public bool HasOfficialDownload => !string.IsNullOrWhiteSpace(_game.DownloadUrl);

    /// <summary>Install/download: Steam first, then Epic, then the official launcher download.</summary>
    private void Install()
    {
        if (HasSteamStore) OpenDownloadUrl($"https://store.steampowered.com/app/{_game.SteamAppId.Value}", "Steam store page");
        else if (HasEpicStore) OpenDownloadUrl(_game.EpicStoreUrl!, "Epic Games Store page");
        else if (HasOfficialDownload) OpenDownloadUrl(_game.DownloadUrl!, "official download page");
        else StatusText = $"No download page is linked for {Name} yet.";
    }

    private void OpenSteamStore() { if (HasSteamStore) OpenDownloadUrl($"https://store.steampowered.com/app/{_game.SteamAppId.Value}", "Steam store page"); }
    private void OpenEpicStore() { if (HasEpicStore) OpenDownloadUrl(_game.EpicStoreUrl!, "Epic Games Store page"); }
    private void OpenOfficialDownload() { if (HasOfficialDownload) OpenDownloadUrl(_game.DownloadUrl!, "official download page"); }

    private void OpenDownloadUrl(string url, string destination)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            StatusText = $"Opening {destination} for {Name}…";
        }
        catch (Exception ex)
        {
            StatusText = $"Could not open the {destination}: {ex.Message}";
        }
    }

    private async Task CheckUpdatesAsync()
    {
        StatusText = "";
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        void Report(string msg)
        {
            if (dispatcher is null || dispatcher.CheckAccess()) StatusText = msg;
            else dispatcher.BeginInvoke(() => StatusText = msg);
        }
        try
        {
            await _launch.CheckForUpdatesAsync(_game, _setting, Report);
        }
        catch (Exception ex)
        {
            StatusText = $"Update check failed: {ex.Message}";
        }
        RefreshRunning();
    }

    public void RefreshRunning()
    {
        bool running = LaunchService.IsRunning(SelectedOption, out _);
        if (running != IsRunning)
        {
            bool wasRunning = IsRunning;
            IsRunning = running;
            // Don't leave "X is running." on screen after the game exits.
            if (wasRunning && !running && StatusText.EndsWith("is running.", StringComparison.OrdinalIgnoreCase))
                StatusText = "";
        }

        bool launcherRunning = LaunchService.IsLauncherRunning(SelectedOption);
        if (!launcherRunning)
        {
            _launcherBusy = false;
            _lastLauncherCpu = null;
            _launcherIdleSinceUtc = null;
            // Stale "Opening the official ... launcher" notices must not
            // outlive the launcher (give it 5s to appear first).
            if (StatusText.Contains("launcher", StringComparison.OrdinalIgnoreCase)
                && DateTime.UtcNow - _statusSetUtc > TimeSpan.FromSeconds(5))
                StatusText = "";
        }
        else
        {
            if (!IsLauncherRunning)
            {
                _launcherSeenUtc = DateTime.UtcNow;
                _launcherIdleSinceUtc = null;
                _lastLauncherCpu = null;
            }
            var cpu = LaunchService.TryGetLauncherCpu(SelectedOption);
            if (cpu.HasValue)
            {
                // Real work (checking / downloading / unpacking) burns far
                // more than 100ms of CPU per 3s poll; a few ms is just the
                // launcher UI heartbeat and still counts as idle.
                if (_lastLauncherCpu.HasValue && cpu.Value - _lastLauncherCpu.Value > TimeSpan.FromMilliseconds(100))
                    _launcherIdleSinceUtc = null; // work is happening
                else if (_lastLauncherCpu.HasValue && _launcherIdleSinceUtc is null)
                    _launcherIdleSinceUtc = DateTime.UtcNow; // first idle sample
                _lastLauncherCpu = cpu;
            }
            // Grace period while the launcher starts, then: busy until it
            // has been CPU-idle for 20s (poll runs every 3s).
            _launcherBusy = DateTime.UtcNow - _launcherSeenUtc < TimeSpan.FromSeconds(20)
                || _launcherIdleSinceUtc is null
                || DateTime.UtcNow - _launcherIdleSinceUtc < TimeSpan.FromSeconds(20);
        }
        if (launcherRunning != IsLauncherRunning) IsLauncherRunning = launcherRunning;
        OnPropertyChanged(nameof(PrimaryActionText));
        OnPropertyChanged(nameof(InstallStatusText));
        OnPropertyChanged(nameof(ShowUpdateBar));
        OnPropertyChanged(nameof(LiveStatusText));
    }

    private async Task LaunchAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusText = "";
        try
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            void Report(string msg)
            {
                if (dispatcher is null || dispatcher.CheckAccess()) StatusText = msg;
                else dispatcher.BeginInvoke(() => StatusText = msg);
            }

            await _launch.LaunchAsync(_game, _setting, Report);
            RefreshRunning();
        }
        catch (Exception ex)
        {
            StatusText = $"Error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OpenFolder()
    {
        var option = SelectedOption;
        string? dir = null;
        if (!string.IsNullOrWhiteSpace(option.WorkingDir) && Directory.Exists(option.WorkingDir))
            dir = option.WorkingDir;
        else if (!string.IsNullOrWhiteSpace(option.GameExe) && File.Exists(option.GameExe))
            dir = Path.GetDirectoryName(option.GameExe);

        if (dir is null)
        {
            StatusText = $"No install folder yet for {Name} — use Download / Install game.";
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { StatusText = $"Could not open the install folder: {ex.Message}"; }
    }

    // ----- colour helpers -----
    private static Color ColorFromString(string hex)
    {
        try
        {
            hex = hex.TrimStart('#');
            return (Color)ColorConverter.ConvertFromString($"#{hex}")!;
        }
        catch { return Colors.DodgerBlue; }
    }

    private static Color Darken(Color c, double factor) => Color.FromRgb(
        (byte)(c.R * factor), (byte)(c.G * factor), (byte)(c.B * factor));
}