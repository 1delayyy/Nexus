using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Nexus.Models;
using Nexus.Services;

namespace Nexus.ViewModels;

/// <summary>Provides the rows used by the game update centre.</summary>
public class UpdateCenterViewModel : ViewModelBase
{
    private readonly ConfigService _config;
    private readonly LaunchService _launch;

    public UpdateCenterViewModel(ConfigService config, LaunchService launch)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _launch = launch ?? throw new ArgumentNullException(nameof(launch));
        Games = new ObservableCollection<UpdateGameViewModel>();
        Refresh();
    }

    public ObservableCollection<UpdateGameViewModel> Games { get; }

    /// <summary>Refreshes the rows from the current configuration.</summary>
    public void Refresh()
    {
        // The workspace can refresh on a timer. Do not replace a row while its
        // official-updater handoff is still in flight.
        if (Games.Any(g => g.IsBusy)) return;

        var games = (_config.Config.Games ?? new List<GameDefinition>())
            .Where(game => game is not null)
            .ToList();

        // Reuse rows when the catalogue is unchanged. Replacing them every poll
        // would erase transient “Opening…” / install-routing status messages.
        bool sameCatalogue = Games.Count == games.Count;
        if (sameCatalogue)
        {
            for (int i = 0; i < games.Count; i++)
            {
                if (!string.Equals(Games[i].Id, games[i].Id, StringComparison.OrdinalIgnoreCase))
                {
                    sameCatalogue = false;
                    break;
                }
            }
        }

        if (sameCatalogue)
        {
            foreach (var row in Games) row.RefreshFromConfig();
            return;
        }

        Games.Clear();
        foreach (var game in games)
        {
            var setting = _config.GetSetting(game);
            Games.Add(new UpdateGameViewModel(game, setting, _config, _launch));
        }
    }
}

/// <summary>Bindable update-centre row for one configured game.</summary>
public class UpdateGameViewModel : ViewModelBase
{
    private readonly GameDefinition _game;
    private readonly GameUserSetting _setting;
    private readonly ConfigService _config;
    private readonly LaunchService _launch;
    private readonly Dispatcher _dispatcher;

    public UpdateGameViewModel(
        GameDefinition game,
        GameUserSetting setting,
        ConfigService config,
        LaunchService launch)
    {
        _game = game ?? throw new ArgumentNullException(nameof(game));
        _setting = setting ?? throw new ArgumentNullException(nameof(setting));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _launch = launch ?? throw new ArgumentNullException(nameof(launch));
        _dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

        Status = _setting.UpdateStatus ?? "";
        CheckCommand = new RelayCommand(async () => await CheckForUpdatesAsync(), () => !IsBusy);
        OpenOfficialCommand = new RelayCommand(OpenOfficial);
        InstallCommand = new RelayCommand(Install);
    }

    public string Id => _game.Id;
    public string Name => _game.Name;

    public bool IsInstalled => LaunchService.IsInstalled(_game);

    private LaunchOption? SelectedOption => _game.GetOption(_setting.SelectedOption);

    public string OptionLabel => SelectedOption?.Label ?? "Not installed";

    /// <summary>
    /// Shows the detected local version when available. A curated version title
    /// is only a display fallback; it is not treated as evidence of an update.
    /// </summary>
    public string Version
    {
        get
        {
            if (!IsInstalled) return "Not installed";
            var option = SelectedOption;
            string? installedVersion = option is null ? null : LaunchService.TryReadInstalledVersion(option);
            if (!string.IsNullOrWhiteSpace(installedVersion)) return installedVersion;
            if (!string.IsNullOrWhiteSpace(_game.Home.VersionTitle)) return _game.Home.VersionTitle;
            return "Unknown";
        }
    }

    private string _status = "";
    public string Status
    {
        get => _status;
        private set => SetField(ref _status, value);
    }

    public string LastCheckedText => _setting.LastUpdateCheckUtc is { } lastChecked
        ? $"Last checked: {lastChecked.ToLocalTime():g}"
        : "Never checked";

    internal void RefreshFromConfig()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(IsInstalled));
        OnPropertyChanged(nameof(OptionLabel));
        OnPropertyChanged(nameof(Version));
        OnPropertyChanged(nameof(LastCheckedText));
    }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        private set => SetField(ref _isBusy, value);
    }

    public RelayCommand CheckCommand { get; }
    public RelayCommand OpenOfficialCommand { get; }
    public RelayCommand InstallCommand { get; }

    private void RunOnDispatcher(Action action)
    {
        if (_dispatcher.CheckAccess()) action();
        else _dispatcher.Invoke(action);
    }

    private void SetStatus(string value) => RunOnDispatcher(() => Status = value);

    private async Task CheckForUpdatesAsync()
    {
        if (IsBusy) return;

        bool started = false;
        RunOnDispatcher(() =>
        {
            if (IsBusy) return;
            IsBusy = true;
            started = true;
            Status = "Checking for updates…";
        });
        if (!started) return;

        string? lastReport = null;
        void Report(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            lastReport = message;
            SetStatus(message);
        }

        LaunchResult result = LaunchResult.Failed;
        Exception? error = null;
        try
        {
            // This opens the official launcher/Steam flow. It does not itself
            // establish that a remote update exists.
            result = await _launch.CheckForUpdatesAsync(_game, _setting, Report);
        }
        catch (Exception ex)
        {
            error = ex;
        }

        RunOnDispatcher(() =>
        {
            try
            {
                if (error is not null)
                    Status = $"Update check failed: {error.Message}";
                else if (!string.IsNullOrWhiteSpace(lastReport))
                    Status = lastReport;
                else if (result == LaunchResult.Started)
                    Status = "Official launcher opened; use it to check for updates.";
                else
                    Status = "Update check could not be started.";

                _setting.LastUpdateCheckUtc = DateTime.UtcNow;
                _setting.UpdateStatus = Status;
                _config.Save();
                OnPropertyChanged(nameof(LastCheckedText));
            }
            finally
            {
                IsBusy = false;
            }
        });
    }

    private static string SteamStoreUrl(int appId)
        => $"https://store.steampowered.com/app/{appId}";

    /// <summary>Opens the selected install's real store/official page.</summary>
    private void OpenOfficial()
    {
        var option = SelectedOption;
        string? url = null;
        string destination = "official page";

        if (option?.IsSteam == true && option.SteamAppId.HasValue)
        {
            url = SteamStoreUrl(option.SteamAppId.Value);
            destination = "Steam store page";
        }
        else if (!string.IsNullOrWhiteSpace(_game.DownloadUrl))
        {
            url = _game.DownloadUrl;
            destination = "official download page";
        }
        else if (_game.SteamAppId.HasValue)
        {
            url = SteamStoreUrl(_game.SteamAppId.Value);
            destination = "Steam store page";
        }
        else if (!string.IsNullOrWhiteSpace(_game.EpicStoreUrl))
        {
            url = _game.EpicStoreUrl;
            destination = "Epic Games Store page";
        }

        OpenUrl(url, destination);
    }

    /// <summary>Steam first, then Epic, then the official download page.</summary>
    private void Install()
    {
        if (_game.SteamAppId.HasValue)
            OpenUrl(SteamStoreUrl(_game.SteamAppId.Value), "Steam store page");
        else if (!string.IsNullOrWhiteSpace(_game.EpicStoreUrl))
            OpenUrl(_game.EpicStoreUrl, "Epic Games Store page");
        else if (!string.IsNullOrWhiteSpace(_game.DownloadUrl))
            OpenUrl(_game.DownloadUrl, "official download page");
        else
            SetStatus($"No download page is linked for {Name} yet.");
    }

    private void OpenUrl(string? url, string destination)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            SetStatus($"No {destination} is linked for {Name} yet.");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            SetStatus($"Opening {destination} for {Name}…");
        }
        catch (Exception ex)
        {
            SetStatus($"Could not open the {destination}: {ex.Message}");
        }
    }
}
