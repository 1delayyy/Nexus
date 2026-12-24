using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Nexus.Models;
using Nexus.Services;

namespace Nexus.ViewModels;

/// <summary>Library summary and rows backed by the current Nexus configuration.</summary>
public class LibraryViewModel : ViewModelBase
{
    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;

    private readonly ConfigService _config;
    private readonly Action<string> _openGame;

    public LibraryViewModel(ConfigService config, Action<string> openGame)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _openGame = openGame ?? throw new ArgumentNullException(nameof(openGame));

        RefreshCommand = new RelayCommand(() => { _ = RefreshAsync(); }, () => !IsBusy);
        RebuildRows();
    }

    public ObservableCollection<LibraryGameItem> Games { get; } = new();
    public ObservableCollection<LibraryGameItem> MostPlayedGames { get; } = new();
    public ObservableCollection<LibrarySessionItem> RecentSessions { get; } = new();
    public RelayCommand RefreshCommand { get; }

    private string _installedCountText = "0";
    public string InstalledCountText
    {
        get => _installedCountText;
        private set => SetField(ref _installedCountText, value);
    }

    private string _catalogueCountText = "0";
    public string CatalogueCountText
    {
        get => _catalogueCountText;
        private set => SetField(ref _catalogueCountText, value);
    }

    private string _totalSizeText = "0 B";
    public string TotalSizeText
    {
        get => _totalSizeText;
        private set => SetField(ref _totalSizeText, value);
    }

    private string _totalPlayTimeText = "0m";
    public string TotalPlayTimeText
    {
        get => _totalPlayTimeText;
        private set => SetField(ref _totalPlayTimeText, value);
    }

    private string _lastPlayedText = "Never played";
    public string LastPlayedText
    {
        get => _lastPlayedText;
        private set => SetField(ref _lastPlayedText, value);
    }

    private string _last7DaysText = "0m";
    public string Last7DaysText
    {
        get => _last7DaysText;
        private set => SetField(ref _last7DaysText, value);
    }

    private int _last7DaysSessionCount;
    public int Last7DaysSessionCount
    {
        get => _last7DaysSessionCount;
        private set => SetField(ref _last7DaysSessionCount, value);
    }

    private bool _hasPlayHistory;
    public bool HasPlayHistory
    {
        get => _hasPlayHistory;
        private set => SetField(ref _hasPlayHistory, value);
    }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        private set => SetField(ref _isBusy, value);
    }

    private string _status = "";
    public string Status
    {
        get => _status;
        private set => SetField(ref _status, value);
    }

    /// <summary>
    /// Rebuilds the rows and refreshes install sizes away from the UI thread.
    /// Existing cached sizes are retained when a folder cannot be read.
    /// </summary>
    public async Task RefreshAsync()
    {
        if (IsBusy) return;

        IsBusy = true;
        Status = "Refreshing library…";
        try
        {
            var rows = RebuildRows();
            var directories = rows.ToDictionary(row => row, row => GetInstallDirectories(row.Game));
            var measurable = rows
                .Where(row => row.IsInstalled && directories[row].Count > 0)
                .ToList();

            // Calculate each distinct folder once. The second, normalized set
            // also removes folders nested in another install from the total.
            var measurableDirectories = measurable
                .SelectMany(row => directories[row])
                .ToList();
            var totalDirectories = NormalizeDirectories(measurableDirectories);
            var paths = new HashSet<string>(
                measurableDirectories.Concat(totalDirectories), PathComparer).ToList();

            Dictionary<string, DirectorySizeResult> results;
            if (paths.Count == 0)
            {
                results = new Dictionary<string, DirectorySizeResult>(PathComparer);
            }
            else
            {
                results = await Task.Run(() => CalculateDirectorySizes(paths));
            }

            bool incomplete = false;
            DateTime calculatedAt = DateTime.UtcNow;
            foreach (var row in measurable)
            {
                long size = 0;
                bool complete = true;
                foreach (string directory in directories[row])
                {
                    if (!results.TryGetValue(directory, out var result))
                    {
                        complete = false;
                        continue;
                    }

                    size = AddSize(size, result.Bytes);
                    complete &= result.Complete;
                }

                if (complete)
                {
                    row.Setting.InstallSizeBytes = size;
                    row.Setting.InstallSizeCalculatedUtc = calculatedAt;
                }
                else
                {
                    incomplete = true;
                }
            }

            // A Steam-only option has no local path in LaunchOption. Its last
            // persisted size is therefore the best available fallback.
            long totalSize = 0;
            bool totalComplete = true;
            foreach (string directory in totalDirectories)
            {
                if (!results.TryGetValue(directory, out var result))
                {
                    totalComplete = false;
                    continue;
                }

                totalSize = AddSize(totalSize, result.Bytes);
                totalComplete &= result.Complete;
            }

            foreach (var row in rows.Where(row => row.IsInstalled && directories[row].Count == 0))
                totalSize = AddSize(totalSize, row.Setting.InstallSizeBytes);

            foreach (var row in rows)
                row.Refresh();

            _config.Save();
            UpdateSummary(rows, totalSize);
            Status = incomplete || !totalComplete
                ? "Library refreshed; some install folders could not be read."
                : $"Library refreshed ({rows.Count} game(s)).";
        }
        catch (Exception ex)
        {
            Status = $"Refresh failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Cheap play-activity refresh: rebuild rows (and summary) only,
    /// without a directory-size scan or <see cref="RefreshAsync"/>.</summary>
    public void RefreshPlayActivity()
    {
        RebuildRows();
    }

    private List<LibraryGameItem> RebuildRows()
    {
        var rows = new List<LibraryGameItem>();
        Games.Clear();

        var games = _config.Config.Games ?? new List<GameDefinition>();
        foreach (var game in games)
        {
            if (game is null) continue;
            var row = new LibraryGameItem(game, _config.GetSetting(game), _openGame);
            rows.Add(row);
            Games.Add(row);
        }

        UpdateSummary(rows, CachedTotalSize(rows));
        return rows;
    }

    private void UpdateSummary(IReadOnlyList<LibraryGameItem> rows, long? totalSize = null)
    {
        int installed = rows.Count(row => row.IsInstalled);
        InstalledCountText = installed.ToString(CultureInfo.CurrentCulture);
        CatalogueCountText = rows.Count.ToString(CultureInfo.CurrentCulture);

        long playMilliseconds = 0;
        DateTime? lastPlayed = null;
        foreach (var row in rows)
        {
            if (row.Setting.TotalPlayMilliseconds > 0)
                playMilliseconds = AddSize(playMilliseconds, row.Setting.TotalPlayMilliseconds);

            if (row.Setting.LastPlayedUtc is { } played &&
                (!lastPlayed.HasValue || played > lastPlayed.Value))
            {
                lastPlayed = played;
            }
        }

        TotalPlayTimeText = LibraryGameItem.FormatPlayTime(playMilliseconds);
        LastPlayedText = LibraryGameItem.FormatLastPlayed(lastPlayed);
        TotalSizeText = LibraryGameItem.FormatBytes(totalSize ?? CachedTotalSize(rows));

        // Play history across all settings. PlaySessions can be null on a
        // setting deserialized from an older config, so guard each row.
        IEnumerable<PlaySession> allSessions = rows.SelectMany(row =>
            row.Setting.PlaySessions ?? Enumerable.Empty<PlaySession>());

        var last7Days = PlaySessionStats.GetLast7Days(allSessions, DateTime.UtcNow);
        Last7DaysText = LibraryGameItem.FormatPlayTime(last7Days.Last7DaysMilliseconds);
        Last7DaysSessionCount = Math.Max(0, last7Days.Last7DaysSessionCount);

        HasPlayHistory = playMilliseconds > 0 || rows.Any(row =>
            row.Setting.PlaySessions is { } sessions && sessions.Any(session => session is not null));

        MostPlayedGames.Clear();
        foreach (var row in rows
                     .Where(row => row.Setting.TotalPlayMilliseconds > 0)
                     .OrderByDescending(row => row.Setting.TotalPlayMilliseconds)
                     .ThenByDescending(row => row.Setting.LastPlayedUtc)
                     .ThenBy(row => row.Id, StringComparer.Ordinal)
                     .Take(3))
        {
            MostPlayedGames.Add(row);
        }

        RecentSessions.Clear();
        foreach (var session in PlaySessionStats.GetRecentSessions(allSessions, 5))
        {
            if (session is null) continue;
            var row = rows.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, session.GameId, StringComparison.OrdinalIgnoreCase));
            string gameName = row?.Name ?? (string.IsNullOrWhiteSpace(session.GameId) ? "" : session.GameId);
            RecentSessions.Add(new LibrarySessionItem(session, gameName));
        }
    }

    private static long CachedTotalSize(IEnumerable<LibraryGameItem> rows)
    {
        long total = 0;
        foreach (var row in rows.Where(row => row.IsInstalled))
            total = AddSize(total, row.Setting.InstallSizeBytes);
        return total;
    }

    private static List<string> GetInstallDirectories(GameDefinition game)
    {
        var candidates = new List<string>();
        var options = game.Options ?? new List<LaunchOption>();
        foreach (var option in options)
        {
            if (option is null) continue;

            string? directory = null;
            if (IsExistingDirectory(option.WorkingDir))
            {
                directory = option.WorkingDir;
            }
            else if (IsExistingFile(option.GameExe))
            {
                directory = SafeGetDirectoryName(option.GameExe);
            }
            else if (IsExistingFile(option.LauncherExe))
            {
                directory = SafeGetDirectoryName(option.LauncherExe);
            }

            if (!string.IsNullOrWhiteSpace(directory) && IsExistingDirectory(directory))
                candidates.Add(directory!);
        }

        return NormalizeDirectories(candidates);
    }

    private static bool IsExistingDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try { return Directory.Exists(path); }
        catch { return false; }
    }

    private static bool IsExistingFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try { return File.Exists(path); }
        catch { return false; }
    }

    private static string? SafeGetDirectoryName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try { return Path.GetDirectoryName(path); }
        catch { return null; }
    }

    /// <summary>Normalizes paths and removes exact duplicates and nested folders.</summary>
    private static List<string> NormalizeDirectories(IEnumerable<string> directories)
    {
        var unique = new HashSet<string>(PathComparer);
        foreach (string directory in directories)
        {
            if (string.IsNullOrWhiteSpace(directory)) continue;
            try
            {
                string full = Path.GetFullPath(directory);
                if (Path.DirectorySeparatorChar != Path.AltDirectorySeparatorChar)
                    full = full.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
                full = Path.TrimEndingDirectorySeparator(full);
                if (!string.IsNullOrWhiteSpace(full)) unique.Add(full);
            }
            catch
            {
                // Invalid or inaccessible configured paths are simply skipped.
            }
        }

        var roots = new List<string>();
        foreach (string directory in unique.OrderBy(path => path.Length))
        {
            if (!roots.Any(root => IsSameOrChild(directory, root))) roots.Add(directory);
        }
        return roots;
    }

    private static bool IsSameOrChild(string candidate, string root)
    {
        if (string.Equals(candidate, root, StringComparison.OrdinalIgnoreCase)) return true;

        string withSeparator = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        if (candidate.StartsWith(withSeparator, StringComparison.OrdinalIgnoreCase)) return true;

        string alternateSeparator = root.EndsWith(Path.AltDirectorySeparatorChar)
            ? root
            : root + Path.AltDirectorySeparatorChar;
        return candidate.StartsWith(alternateSeparator, StringComparison.OrdinalIgnoreCase);
    }

    private static Dictionary<string, DirectorySizeResult> CalculateDirectorySizes(
        IEnumerable<string> directories)
    {
        var results = new Dictionary<string, DirectorySizeResult>(PathComparer);
        foreach (string directory in directories)
            results[directory] = CalculateDirectorySize(directory);
        return results;
    }

    private static DirectorySizeResult CalculateDirectorySize(string root)
    {
        long bytes = 0;
        bool complete = true;
        var pending = new Stack<string>();
        var visited = new HashSet<string>(PathComparer);
        pending.Push(root);

        while (pending.Count > 0)
        {
            string directory = pending.Pop();
            if (!visited.Add(directory))
            {
                complete = false;
                continue;
            }

            try
            {
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                {
                    // Do not follow junctions/symlinks: they can cycle and can
                    // make the same physical files appear in several totals.
                    complete = false;
                    continue;
                }
            }
            catch
            {
                complete = false;
                continue;
            }

            string[] files;
            try { files = Directory.GetFiles(directory); }
            catch
            {
                complete = false;
                files = Array.Empty<string>();
            }

            foreach (string file in files)
            {
                try { bytes = AddSize(bytes, new FileInfo(file).Length); }
                catch { complete = false; }
            }

            string[] children;
            try { children = Directory.GetDirectories(directory); }
            catch
            {
                complete = false;
                children = Array.Empty<string>();
            }

            foreach (string child in children)
            {
                try
                {
                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) continue;
                    pending.Push(child);
                }
                catch { complete = false; }
            }
        }

        return new DirectorySizeResult(bytes, complete);
    }

    private static long AddSize(long current, long value)
    {
        if (value <= 0) return current;
        return current > long.MaxValue - value ? long.MaxValue : current + value;
    }

    private readonly record struct DirectorySizeResult(long Bytes, bool Complete);
}

/// <summary>One bindable library row.</summary>
public class LibraryGameItem : ViewModelBase
{
    private readonly GameDefinition _game;
    private readonly Action<string> _openGame;

    public LibraryGameItem(GameDefinition game, GameUserSetting setting, Action<string> openGame)
    {
        _game = game ?? throw new ArgumentNullException(nameof(game));
        Setting = setting ?? throw new ArgumentNullException(nameof(setting));
        _openGame = openGame ?? throw new ArgumentNullException(nameof(openGame));

        Id = game.Id ?? "";
        Name = game.Name ?? "";
        OpenCommand = new RelayCommand(() => _openGame(Id));
        Refresh();
    }

    internal GameDefinition Game => _game;
    internal GameUserSetting Setting { get; }

    public string Id { get; }
    public string Name { get; }

    private bool _isInstalled;
    public bool IsInstalled
    {
        get => _isInstalled;
        private set => SetField(ref _isInstalled, value);
    }

    private string _version = "—";
    public string Version
    {
        get => _version;
        private set => SetField(ref _version, value);
    }

    private string _sizeText = "0 B";
    public string SizeText
    {
        get => _sizeText;
        private set => SetField(ref _sizeText, value);
    }

    private string _playTimeText = "0m";
    public string PlayTimeText
    {
        get => _playTimeText;
        private set => SetField(ref _playTimeText, value);
    }

    private string _lastPlayedText = "Never played";
    public string LastPlayedText
    {
        get => _lastPlayedText;
        private set => SetField(ref _lastPlayedText, value);
    }

    public RelayCommand OpenCommand { get; }

    internal void Refresh()
    {
        IsInstalled = CalculateInstalled(_game);
        Version = ReadVersion(_game, Setting);
        SizeText = FormatBytes(Setting.InstallSizeBytes);
        PlayTimeText = FormatPlayTime(Setting.TotalPlayMilliseconds);
        LastPlayedText = FormatLastPlayed(Setting.LastPlayedUtc);
    }

    private static bool CalculateInstalled(GameDefinition game)
        => LaunchService.IsInstalled(game);

    private static bool HasFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try { return File.Exists(path); }
        catch { return false; }
    }

    private static bool HasDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try { return Directory.Exists(path); }
        catch { return false; }
    }

    private static string ReadVersion(GameDefinition game, GameUserSetting setting)
    {
        var options = game.Options ?? new List<LaunchOption>();
        var selected = options.FirstOrDefault(option => option is not null &&
            string.Equals(option.Id, setting.SelectedOption, StringComparison.OrdinalIgnoreCase))
            ?? options.FirstOrDefault(option => option is not null &&
                string.Equals(option.Id, game.DefaultOption, StringComparison.OrdinalIgnoreCase))
            ?? options.FirstOrDefault(option => option is not null);

        if (!CalculateInstalled(game)) return "Not installed";
        if (selected is not null)
        {
            string? version = LaunchService.TryReadInstalledVersion(selected);
            if (!string.IsNullOrWhiteSpace(version)) return version;
        }

        foreach (var option in options)
        {
            if (option is null || ReferenceEquals(option, selected)) continue;
            string? version = LaunchService.TryReadInstalledVersion(option);
            if (!string.IsNullOrWhiteSpace(version)) return version;
        }

        if (!string.IsNullOrWhiteSpace(game.Home?.VersionTitle))
            return game.Home.VersionTitle;
        return CalculateInstalled(game) ? "Unknown" : "Not installed";
    }

    internal static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";
        string[] units = { "B", "KB", "MB", "GB", "TB", "PB" };
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return string.Format(CultureInfo.CurrentCulture, "{0:0.##} {1}", value, units[unit]);
    }

    internal static string FormatPlayTime(long milliseconds)
    {
        if (milliseconds <= 0) return "0m";

        long totalMinutes = milliseconds / 60000;
        if (totalMinutes < 1)
            return $"{Math.Max(1, milliseconds / 1000).ToString(CultureInfo.CurrentCulture)}s";
        if (totalMinutes < 60)
            return $"{totalMinutes.ToString(CultureInfo.CurrentCulture)}m";

        long totalHours = totalMinutes / 60;
        if (totalHours < 24)
            return $"{totalHours.ToString(CultureInfo.CurrentCulture)}h " +
                   $"{(totalMinutes % 60).ToString(CultureInfo.CurrentCulture)}m";

        long days = totalHours / 24;
        return $"{days.ToString(CultureInfo.CurrentCulture)}d " +
               $"{(totalHours % 24).ToString(CultureInfo.CurrentCulture)}h";
    }

    internal static string FormatLastPlayed(DateTime? value)
    {
        if (!value.HasValue) return "Never played";
        try { return value.Value.ToLocalTime().ToString("g", CultureInfo.CurrentCulture); }
        catch { return value.Value.ToString("g", CultureInfo.InvariantCulture); }
    }
}

/// <summary>Display-only recent play session for the library summary.</summary>
public class LibrarySessionItem
{
    public LibrarySessionItem(PlaySession session, string gameName)
        : this(
            session?.GameId ?? "",
            gameName ?? "",
            session?.StartedUtc ?? default,
            session?.EndedUtc ?? default,
            session?.DurationMilliseconds ?? 0)
    {
    }

    public LibrarySessionItem(
        string gameId,
        string gameName,
        DateTime startedUtc,
        DateTime endedUtc,
        long durationMilliseconds)
    {
        GameId = gameId ?? "";
        GameName = gameName ?? "";
        StartedUtc = startedUtc;
        EndedUtc = endedUtc;
        // Prefer the recorded duration; fall back to the elapsed span for
        // sessions persisted before a duration was stored.
        DurationMilliseconds = durationMilliseconds > 0
            ? durationMilliseconds
            : endedUtc > startedUtc
                ? (long)(endedUtc - startedUtc).TotalMilliseconds
                : 0;
        StartedText = StartedUtc == default ? "" : LibraryGameItem.FormatLastPlayed(StartedUtc);
        DurationText = LibraryGameItem.FormatPlayTime(DurationMilliseconds);
    }

    public string GameId { get; }
    public string GameName { get; }
    public DateTime StartedUtc { get; }
    public DateTime EndedUtc { get; }
    public long DurationMilliseconds { get; }
    public string StartedText { get; }
    public string DurationText { get; }
}

/// <summary>One diagnostics-row retry request, preserving the original option identity.</summary>
public sealed record DiagnosticRetryRequest(string GameId, string? OptionId = null);

/// <summary>Diagnostics page backed by the launch diagnostic service.</summary>
public class DiagnosticsViewModel : ViewModelBase
{
    private readonly ConfigService _config;
    private readonly LaunchDiagnosticsService _diagnostics;
    private readonly Func<DiagnosticRetryRequest, Task<bool>> _retryGame;
    private bool _rebuildingFilters;
    private bool _actionInProgress;

    public DiagnosticsViewModel(
        ConfigService config,
        LaunchDiagnosticsService diagnostics,
        Func<DiagnosticRetryRequest, Task<bool>> retryGame)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
        _retryGame = retryGame ?? throw new ArgumentNullException(nameof(retryGame));

        ClearCommand = new RelayCommand(Clear);
        OpenLogFolderCommand = new RelayCommand(OpenLogFolder);
        RetryCommand = new RelayCommand<LaunchDiagnosticEntry>(
            entry =>
            {
                if (entry is null) return;
                _ = RetryAsync(new DiagnosticRetryRequest(entry.GameId, entry.OptionId));
            },
            entry => !string.IsNullOrWhiteSpace(entry?.GameId));
        RetryGameCommand = RetryCommand;

        LogPath = _diagnostics.LogPath;
        Refresh();
    }

    public ObservableCollection<LaunchDiagnosticEntry> Entries { get; } = new();
    public ObservableCollection<DiagnosticGameFilter> GameFilters { get; } = new();

    public RelayCommand ClearCommand { get; }
    public RelayCommand OpenLogFolderCommand { get; }
    public RelayCommand<LaunchDiagnosticEntry> RetryCommand { get; }
    public RelayCommand<LaunchDiagnosticEntry> RetryGameCommand { get; }

    private string _selectedGameId = "";
    public string SelectedGameId
    {
        get => _selectedGameId;
        set
        {
            string gameId = value ?? "";
            // Bound filter collections can write a transient empty value while
            // being rebuilt. Do not re-enter Refresh for that write.
            if (_rebuildingFilters)
            {
                _selectedGameId = gameId;
                return;
            }
            if (SetField(ref _selectedGameId, gameId)) Refresh();
        }
    }

    private string _status = "";
    public string Status
    {
        get => _status;
        private set => SetField(ref _status, value);
    }

    private string _logPath = "";
    public string LogPath
    {
        get => _logPath;
        private set => SetField(ref _logPath, value);
    }

    /// <summary>Reload entries and rebuild the game filter choices.</summary>
    public void Refresh()
    {
        try
        {
            // Keep the unfiltered snapshot so changing the selected game does
            // not discard filters for games whose entries are not visible.
            var allEntries = _diagnostics.GetEntries(maximum: 1000);
            RebuildGameFilters(allEntries);

            Entries.Clear();
            foreach (var entry in allEntries.Where(entry =>
                         IsAllGames(SelectedGameId) ||
                         string.Equals(entry.GameId, SelectedGameId, StringComparison.OrdinalIgnoreCase)))
            {
                Entries.Add(entry);
            }

            LogPath = _diagnostics.LogPath;
            // The 3-second poll must not erase retry, clear-history, or
            // open-log-folder feedback while an action owns the status line.
            if (!_actionInProgress)
            {
                Status = IsAllGames(SelectedGameId)
                    ? $"{Entries.Count} diagnostic entr{(Entries.Count == 1 ? "y" : "ies")}."
                    : $"{Entries.Count} of {allEntries.Count} diagnostic entries.";
            }
        }
        catch (Exception ex)
        {
            Status = $"Could not refresh diagnostics: {ex.Message}";
        }
    }

    /// <summary>Retry the game and, when recorded, the exact option from a diagnostic row.</summary>
    public async Task RetryAsync(DiagnosticRetryRequest? request)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.GameId))
        {
            Status = "No game was specified for retry.";
            return;
        }

        string gameId = request.GameId;
        string resultStatus;
        _actionInProgress = true;
        try
        {
            try
            {
                Status = string.IsNullOrWhiteSpace(request.OptionId)
                    ? $"Retrying {gameId}…"
                    : $"Retrying {gameId} option '{request.OptionId}'…";
                bool started = await _retryGame(request);
                resultStatus = started
                    ? $"Official launch route started for {gameId}."
                    : $"The official launch route could not be started for {gameId}.";
            }
            catch (Exception ex)
            {
                resultStatus = $"Retry failed for {gameId}: {ex.Message}";
            }

            try { Refresh(); }
            catch (Exception ex) { resultStatus = $"Retry finished, but refresh failed: {ex.Message}"; }
        }
        finally
        {
            _actionInProgress = false;
        }
        Status = resultStatus;
    }

    private void Clear()
    {
        bool cleared = _diagnostics.Clear();
        Refresh();
        Status = cleared
            ? "Diagnostics cleared."
            : "Diagnostics were cleared in memory, but the log file could not be rewritten.";
    }

    private void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(_diagnostics.LogDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_diagnostics.LogDirectory}\"")
            {
                UseShellExecute = true,
            });
            Status = "Diagnostics folder opened.";
        }
        catch (Exception ex)
        {
            Status = $"Could not open diagnostics folder: {ex.Message}";
        }
    }

    private void RebuildGameFilters(IReadOnlyList<LaunchDiagnosticEntry> entries)
    {
        string selectedBefore = _selectedGameId;
        _rebuildingFilters = true;
        try
        {
            var filters = new Dictionary<string, DiagnosticGameFilter>(StringComparer.OrdinalIgnoreCase)
            {
                [""] = new DiagnosticGameFilter("", "All games", SelectGame),
            };

            var games = _config.Config.Games ?? new List<GameDefinition>();
            foreach (var game in games)
            {
                if (game is null || string.IsNullOrWhiteSpace(game.Id) || filters.ContainsKey(game.Id)) continue;
                filters.Add(game.Id, new DiagnosticGameFilter(game.Id, game.Name, SelectGame));
            }

            foreach (var entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry.GameId) || filters.ContainsKey(entry.GameId)) continue;
                filters.Add(entry.GameId, new DiagnosticGameFilter(entry.GameId, entry.GameName, SelectGame));
            }

            var desired = filters.Values
                .OrderBy(filter => filter.IsAll ? 0 : 1)
                .ThenBy(filter => filter.GameName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            bool rebuild = GameFilters.Count != desired.Count;
            if (!rebuild)
            {
                for (int i = 0; i < desired.Count; i++)
                {
                    if (!string.Equals(GameFilters[i].Id, desired[i].Id, StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(GameFilters[i].Name, desired[i].Name, StringComparison.Ordinal))
                    {
                        rebuild = true;
                        break;
                    }
                }
            }

            if (rebuild)
            {
                GameFilters.Clear();
                foreach (var filter in desired) GameFilters.Add(filter);
            }

            // A bound ComboBox may clear SelectedValue while its items are
            // replaced. Restore the user's choice before marking the filters.
            _selectedGameId = IsAllGames(selectedBefore) ? "" : selectedBefore;

            for (int i = 0; i < GameFilters.Count; i++)
            {
                var filter = GameFilters[i];
                filter.IsSelected = IsAllGames(SelectedGameId)
                    ? filter.IsAll
                    : string.Equals(filter.GameId, SelectedGameId, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            _rebuildingFilters = false;
        }
    }

    private void SelectGame(string gameId)
    {
        if (!_rebuildingFilters) SelectedGameId = gameId;
    }

    private static bool IsAllGames(string? gameId)
        => string.IsNullOrWhiteSpace(gameId) ||
           string.Equals(gameId, "All", StringComparison.OrdinalIgnoreCase) ||
           gameId == "*";
}

/// <summary>A game choice for the diagnostics filter combo box.</summary>
public class DiagnosticGameFilter : ViewModelBase
{
    private readonly Action<string>? _select;
    private bool _isSelected;

    public DiagnosticGameFilter(string gameId, string gameName, Action<string>? select = null)
    {
        GameId = gameId ?? "";
        GameName = string.IsNullOrWhiteSpace(gameName) ? GameId : gameName;
        _select = select;
        SelectCommand = new RelayCommand(() => _select?.Invoke(GameId));
    }

    public string GameId { get; }
    public string Id => GameId;
    public string GameName { get; }
    public string Name => GameName;
    public bool IsAll => string.IsNullOrEmpty(GameId);
    public string DisplayName => IsAll ? "All games" : GameName;
    public RelayCommand SelectCommand { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetField(ref _isSelected, value) && value)
                _select?.Invoke(GameId);
        }
    }

    public override string ToString() => DisplayName;
}
