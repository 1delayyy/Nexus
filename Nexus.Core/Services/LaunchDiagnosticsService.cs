using System.IO;
using System.Text.Json;

namespace Nexus.Services;

/// <summary>One structured launch phase, suitable for the diagnostics page and log file.</summary>
public sealed class LaunchDiagnosticEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string GameId { get; set; } = "";
    public string GameName { get; set; } = "";
    public string? OptionId { get; set; }
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string Stage { get; set; } = "";
    public string Message { get; set; } = "";
    public bool? Success { get; set; }
    public string? Exception { get; set; }
    public int? ProcessId { get; set; }
}

/// <summary>
/// Thread-safe, append-only launch diagnostics. The JSONL file is useful after
/// Nexus closes; the in-memory copy powers the WPF diagnostics page immediately.
/// </summary>
public sealed class LaunchDiagnosticsService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private readonly object _sync = new();
    private readonly List<LaunchDiagnosticEntry> _entries = new();

    public LaunchDiagnosticsService()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nexus"))
    {
    }

    public LaunchDiagnosticsService(string configDir)
    {
        ConfigDir = configDir;
        LogDirectory = Path.Combine(configDir, "diagnostics");
        LogPath = Path.Combine(LogDirectory, "launches.jsonl");
        try { Directory.CreateDirectory(LogDirectory); }
        catch { /* diagnostics are best-effort; launching must still work */ }
        Load();
    }

    public string ConfigDir { get; }
    public string LogDirectory { get; }
    public string LogPath { get; }

    public IReadOnlyList<LaunchDiagnosticEntry> GetEntries(string? gameId = null, int maximum = 250)
    {
        lock (_sync)
        {
            return _entries
                .Where(e => string.IsNullOrWhiteSpace(gameId) ||
                    string.Equals(e.GameId, gameId, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(e => e.TimestampUtc)
                .Take(Math.Max(1, maximum))
                .ToList();
        }
    }

    public void Record(
        string gameId,
        string gameName,
        string? optionId,
        string stage,
        string message,
        bool? success = null,
        Exception? exception = null,
        int? processId = null)
    {
        var entry = new LaunchDiagnosticEntry
        {
            GameId = gameId,
            GameName = gameName,
            OptionId = optionId,
            Stage = stage,
            Message = message,
            Success = success,
            Exception = exception?.ToString(),
            ProcessId = processId,
            TimestampUtc = DateTime.UtcNow,
        };

        lock (_sync)
        {
            _entries.Add(entry);
            // Keep memory bounded; the JSONL file remains the complete history.
            if (_entries.Count > 1000) _entries.RemoveRange(0, _entries.Count - 1000);
            try
            {
                Directory.CreateDirectory(LogDirectory);
                File.AppendAllText(LogPath, JsonSerializer.Serialize(entry, JsonOptions) + Environment.NewLine);
            }
            catch { /* diagnostics must never interrupt a game launch */ }
        }
    }

    public bool Clear()
    {
        lock (_sync)
        {
            _entries.Clear();
            try
            {
                File.WriteAllText(LogPath, "");
                return true;
            }
            catch { return false; }
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(LogPath)) return;
            foreach (string line in File.ReadLines(LogPath))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    var entry = JsonSerializer.Deserialize<LaunchDiagnosticEntry>(line, JsonOptions);
                    if (entry is not null && !string.IsNullOrWhiteSpace(entry.GameId)) _entries.Add(entry);
                }
                catch { /* skip one damaged line, not the whole log */ }
            }
            if (_entries.Count > 1000) _entries.RemoveRange(0, _entries.Count - 1000);
        }
        catch { /* a locked/corrupt log must not prevent startup */ }
    }
}
