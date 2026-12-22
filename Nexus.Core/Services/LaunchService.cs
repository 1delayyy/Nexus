using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Nexus.Models;

namespace Nexus.Services;

public enum LaunchResult
{
    Started,
    AlreadyRunning,
    Failed,
}

/// <summary>Orchestrates launching a game: direct, hidden-launcher fallback, or via Steam.</summary>
public class LaunchService
{
    private const int SettleMs = 12000;        // wait for a direct launch to prove itself
    private const int StabilityMs = 10000;     // keep watching after first sight: games that die shortly after start must fall back
    private const int PollStepMs = 500;
    private const int LauncherWindowWaitMs = 12000;
    private const int BackgroundWatchMs = 10 * 60 * 1000; // give up waiting for the game to appear after 10 min

    private readonly LaunchDiagnosticsService _diagnostics;

    public LaunchService() : this(new LaunchDiagnosticsService()) { }

    public LaunchService(LaunchDiagnosticsService diagnostics)
    {
        _diagnostics = diagnostics ?? new LaunchDiagnosticsService();
    }

    private void Diagnostic(GameDefinition game, LaunchOption? option, string stage, string message,
        bool? success = null, Exception? exception = null, int? processId = null)
        => _diagnostics.Record(game.Id, game.Name, option?.Id, stage, message, success, exception, processId);

    /// <summary>Is any of the option's watched game processes currently running?</summary>
    public static bool IsRunning(LaunchOption option, out int pid)
    {
        pid = 0;
        foreach (var name in option.WatchProcesses)
        {
            Process[] procs;
            try { procs = Process.GetProcessesByName(name); } catch { continue; }
            if (procs.Length > 0)
            {
                pid = procs[0].Id;
                foreach (var p in procs) p.Dispose();
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Returns whether this game has concrete install evidence. A configured
    /// Steam option is only a launch route, not proof that the game is installed;
    /// Discovery sets Detected when it finds the corresponding Steam manifest.
    /// </summary>
    public static bool IsInstalled(GameDefinition game)
    {
        if (game is null) return false;
        if (game.Detected) return true;
        if (game.Options is null) return false;

        foreach (var option in game.Options)
        {
            if (option is null || option.IsSteam) continue;
            if (HasExistingFile(option.GameExe) || HasExistingFile(option.LauncherExe)) return true;
        }
        return false;
    }

    private static bool HasExistingFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try { return File.Exists(path); }
        catch { return false; }
    }

    /// <summary>All process names the launcher may run under (exe name plus configured aliases).</summary>
    private static IEnumerable<string> LauncherProcessNames(LaunchOption option)
    {
        if (!string.IsNullOrWhiteSpace(option.LauncherExe))
            yield return Path.GetFileNameWithoutExtension(option.LauncherExe);
        foreach (var n in option.LauncherProcessNames)
            if (!string.IsNullOrWhiteSpace(n)) yield return n;
    }

    /// <summary>Is the option's official launcher process currently running?</summary>
    public static bool IsLauncherRunning(LaunchOption option)
    {
        try
        {
            foreach (var name in LauncherProcessNames(option))
            {
                var procs = Process.GetProcessesByName(name);
                if (procs.Length > 0)
                {
                    foreach (var p in procs) p.Dispose();
                    return true;
                }
            }
            return false;
        }
        catch { return false; }
    }

    /// <summary>Combined CPU time of all running launcher processes, or null if none are running.</summary>
    public static TimeSpan? TryGetLauncherCpu(LaunchOption option)
    {
        try
        {
            TimeSpan total = TimeSpan.Zero;
            bool any = false;
            foreach (var name in LauncherProcessNames(option))
            {
                var procs = Process.GetProcessesByName(name);
                if (procs.Length == 0) continue;
                any = true;
                foreach (var p in procs)
                {
                    try { total += p.TotalProcessorTime; } catch { }
                    p.Dispose();
                }
            }
            return any ? total : null;
        }
        catch { return null; }
    }

    /// <summary>Installed version string from config.ini game_version= next to the game exe, if present.</summary>
    public static string? TryReadInstalledVersion(LaunchOption option)
    {
        try
        {
            string? dir = !string.IsNullOrWhiteSpace(option.WorkingDir) && Directory.Exists(option.WorkingDir)
                ? option.WorkingDir
                : option.GameExe is not null ? Path.GetDirectoryName(option.GameExe) : null;
            var ini = dir is not null ? Path.Combine(dir, "config.ini") : null;
            if (ini is null || !File.Exists(ini)) return null;
            foreach (var line in File.ReadLines(ini))
            {
                if (line.TrimStart().StartsWith("game_version=", StringComparison.OrdinalIgnoreCase))
                    return line.Split('=', 2)[1].Trim();
            }
        }
        catch { /* no version info */ }
        return null;
    }

    /// <summary>
    /// Open the official launcher (visible) so the user can see patch
    /// downloads/checks in it, or the Steam page for Steam installs.
    /// </summary>
    public Task<LaunchResult> CheckForUpdatesAsync(
        GameDefinition game, GameUserSetting setting, Action<string> report, CancellationToken ct = default)
    {
        var option = game.GetOption(setting.SelectedOption);
        if (option is null)
        {
            report($"{game.Name} isn't installed yet — use Download / Install game instead.");
            Diagnostic(game, null, "update-validation", "No installed option is available for an update check.", false);
            return Task.FromResult(LaunchResult.Failed);
        }
        Diagnostic(game, option, "update-check", $"Official update flow requested for {option.Label}.");
        if (option.IsSteam)
        {
            try
            {
                report($"Opening {game.Name} in Steam — use its Library to check for updates…");
                Process.Start(new ProcessStartInfo($"steam://store/{option.SteamAppId}") { UseShellExecute = true })?.Dispose();
                Diagnostic(game, option, "update-check", "Steam update page opened.", true);
                return Task.FromResult(LaunchResult.Started);
            }
            catch (Exception ex)
            {
                report($"Could not open Steam: {ex.Message}");
                Diagnostic(game, option, "update-check", $"Could not open Steam: {ex.Message}", false, ex);
                return Task.FromResult(LaunchResult.Failed);
            }
        }
        if (!option.HasLauncher)
        {
            report($"{game.Name} has no official launcher configured — use the Install button instead.");
            Diagnostic(game, option, "update-validation", "No official launcher is configured for this install.", false);
            return Task.FromResult(LaunchResult.Failed);
        }
        if (!File.Exists(option.LauncherExe))
        {
            report($"The {game.Name} launcher was not found at {option.LauncherExe} — use the Install button instead.");
            Diagnostic(game, option, "update-validation", $"Launcher not found: {option.LauncherExe}", false);
            return Task.FromResult(LaunchResult.Failed);
        }
        try
        {
            report($"Opening the official {game.Name} launcher — watch for update downloads there…");
            // UseShellExecute=true so Windows shows the UAC prompt for
            // launchers that require elevation (e.g. Netmarble) instead of
            // Process.Start throwing Win32Exception 740.
            var psi = new ProcessStartInfo(option.LauncherExe!)
            {
                WorkingDirectory = Path.GetDirectoryName(option.LauncherExe)!,
                UseShellExecute = true,
            };
            if (!string.IsNullOrWhiteSpace(option.LauncherArgs)) psi.Arguments = option.LauncherArgs;
            Process.Start(psi)?.Dispose();
            Diagnostic(game, option, "update-check", "Official launcher opened for update checks/downloads.", true);
            return Task.FromResult(LaunchResult.Started);
        }
        catch (Exception ex)
        {
            report($"Could not start the {game.Name} launcher: {ex.Message}");
            Diagnostic(game, option, "update-check", $"Could not start the {game.Name} launcher: {ex.Message}", false, ex);
            return Task.FromResult(LaunchResult.Failed);
        }
    }

    /// <summary>Bring the running game's window to the foreground.</summary>
    public static void FocusGame(LaunchOption option)
    {
        foreach (var name in option.WatchProcesses)
        {
            Process[] procs;
            try { procs = Process.GetProcessesByName(name); } catch { continue; }
            foreach (var p in procs)
            {
                using (p)
                {
                    var hwnd = NativeMethods.GetMainWindowProcess((uint)p.Id);
                    if (hwnd != IntPtr.Zero)
                    {
                        NativeMethods.FocusWindow(hwnd);
                        return;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Apply an HDR option's pre-launch switch: a hidden registry key
    /// (Genshin) or ini entries (Wuthering Waves, NTE). Failure is
    /// non-fatal: the game still launches, just without the HDR flag.
    /// </summary>
    private static void EnableHdr(GameDefinition game, LaunchOption option, Action<string> report)
    {
        if (!string.IsNullOrWhiteSpace(option.HdrRegistryKey) && !string.IsNullOrWhiteSpace(option.HdrRegistryValue))
            EnableHdrRegistry(option, report);
        else if (!string.IsNullOrWhiteSpace(option.HdrIniPath) && option.HdrIniEntries.Count > 0)
            EnableHdrIni(game, option, report);
    }

    private static void EnableHdrRegistry(LaunchOption option, Action<string> report)
        => SetHdrRegistry(option, 1, "Native HDR enabled (registry key set) — launching with HDR…", report);

    private static void SetHdrRegistry(LaunchOption option, int value, string successMessage, Action<string> report)
    {
        try
        {
            var psi = new ProcessStartInfo("reg", $"add \"HKCU\\{option.HdrRegistryKey}\" /v {option.HdrRegistryValue} /t REG_DWORD /d {value} /f")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var proc = Process.Start(psi);
            if (proc is null) return;
            if (!proc.WaitForExit(10000))
            {
                try { proc.Kill(); } catch { }
                report($"Could not set the HDR registry key (reg.exe timed out); launching anyway…");
                return;
            }
            if (proc.ExitCode == 0)
            {
                if (!string.IsNullOrEmpty(successMessage)) report(successMessage);
            }
            else
                report($"Could not set the HDR registry key (reg.exe exit {proc.ExitCode}); launching anyway…");
        }
        catch (Exception ex)
        {
            report($"Could not set the HDR registry key: {ex.Message}");
        }
    }

    /// <summary>
    /// Undo a previous HDR launch when a plain (non-HDR) option is chosen,
    /// so HDR doesn't silently stick on from a shared registry/ini location.
    /// Best-effort only.
    /// </summary>
    private static void DisableHdr(GameDefinition game, Action<string> report)
    {
        try
        {
            foreach (var hdr in game.Options.Where(o => o.HdrEnabled))
            {
                if (!string.IsNullOrWhiteSpace(hdr.HdrRegistryKey) && !string.IsNullOrWhiteSpace(hdr.HdrRegistryValue))
                {
                    SetHdrRegistry(hdr, 0, "", report);
                    continue;
                }
                if (string.IsNullOrWhiteSpace(hdr.HdrIniPath) || hdr.HdrIniEntries.Count == 0) continue;
                string path = hdr.HdrIniPath.Replace("{LocalAppData}", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
                if (!File.Exists(path)) continue;
                File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
                if (hdr.HdrIniReplace)
                {
                    // Restore the original file backed up for this exact target
                    // path. A game-level "first backup with this file name"
                    // could otherwise restore the wrong install's Engine.ini.
                    string? backup = FindHdrBackup(game, path);
                    if (backup is not null)
                        File.Copy(backup, path, overwrite: true);
                }
                else
                {
                    string text = File.ReadAllText(path);
                    foreach (var entry in hdr.HdrIniEntries)
                    {
                        var parts = entry.Split('|', 2);
                        if (parts.Length == 2 && parts[1].EndsWith("=True", StringComparison.OrdinalIgnoreCase))
                            text = UpsertIniEntry(text, parts[0], parts[1][..^4] + "False");
                    }
                    File.WriteAllText(path, text);
                }
            }
        }
        catch { /* clearing HDR is best-effort; the launch proceeds regardless */ }
    }

    private static void EnableHdrIni(GameDefinition game, LaunchOption option, Action<string> report)
    {
        string path = option.HdrIniPath!.Replace("{LocalAppData}", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(path)) File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
            if (option.HdrIniReplace)
            {
                // Original content is encoded (NTE's Engine.ini); back it up
                // once, before the first plaintext rewrite. Re-apply when
                // any entry is missing — the game may have rewritten the
                // file and reset HDR even though the section header remains.
                string existing = File.Exists(path) ? File.ReadAllText(path) : "";
                bool allPresent = option.HdrIniEntries.All(e =>
                {
                    var parts = e.Split('|', 2);
                    return parts.Length == 2 && existing.Contains(parts[1], StringComparison.Ordinal);
                });
                if (!allPresent)
                {
                    // Preserve the pre-HDR file before the first plaintext
                    // rewrite, even when its section header already exists.
                    EnsureHdrBackup(game, path);
                    var sb = new StringBuilder();
                    foreach (var group in option.HdrIniEntries.GroupBy(e => e.Split('|', 2)[0]))
                    {
                        sb.AppendLine(group.Key);
                        foreach (var entry in group) sb.AppendLine(entry.Split('|', 2)[1]);
                        sb.AppendLine();
                    }
                    File.WriteAllText(path, sb.ToString());
                    report($"Native HDR enabled (Engine.ini written, original backed up) — launching with HDR…");
                }
            }
            else
            {
                string text = File.Exists(path) ? File.ReadAllText(path) : "";
                foreach (var entry in option.HdrIniEntries)
                {
                    var parts = entry.Split('|', 2);
                    if (parts.Length == 2) text = UpsertIniEntry(text, parts[0], parts[1]);
                }
                File.WriteAllText(path, text);
                report($"Native HDR enabled ({Path.GetFileName(path)} updated) — launching with HDR…");
            }
            if (option.HdrIniReadOnly) File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
        }
        catch (Exception ex)
        {
            report($"Could not apply the HDR ini setting: {ex.Message}");
        }
    }

    private static string HdrBackupDirectory(GameDefinition game, string path)
    {
        string fullPath = Path.GetFullPath(path);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(fullPath));
        string identity = Convert.ToHexString(hash).ToLowerInvariant()[..16];
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Nexus", "hdr-backups", game.Id ?? string.Empty, identity);
    }

    private static string? FindHdrBackup(GameDefinition game, string path)
    {
        string directory = HdrBackupDirectory(game, path);
        if (!Directory.Exists(directory)) return null;
        return Directory.GetFiles(directory).FirstOrDefault();
    }

    private static void EnsureHdrBackup(GameDefinition game, string path)
    {
        if (!File.Exists(path)) return;
        string directory = HdrBackupDirectory(game, path);
        string backup = Path.Combine(directory, Path.GetFileName(path));
        if (File.Exists(backup)) return;
        Directory.CreateDirectory(directory);
        File.Copy(path, backup, overwrite: false);
    }

    /// <summary>Set "key=value" inside "[section]" of an ini text, preserving all other lines.</summary>
    private static string UpsertIniEntry(string text, string section, string keyValue)
    {
        string key = keyValue.Split('=')[0].Trim();
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        int sectionIdx = lines.FindIndex(l => string.Equals(l.Trim(), section, StringComparison.OrdinalIgnoreCase));
        if (sectionIdx < 0)
        {
            lines.Add(section);
            lines.Add(keyValue);
            return string.Join("\r\n", lines);
        }
        for (int i = sectionIdx + 1; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.StartsWith('[')) break;
            if (trimmed.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
            {
                lines[i] = keyValue;
                return string.Join("\r\n", lines);
            }
        }
        lines.Insert(sectionIdx + 1, keyValue);
        return string.Join("\r\n", lines);
    }

    public async Task<LaunchResult> LaunchAsync(
        GameDefinition game,
        GameUserSetting setting,
        Action<string> report,
        CancellationToken ct = default)
    {
        var option = game.GetOption(setting.SelectedOption);
        if (option is null)
        {
            report(string.IsNullOrWhiteSpace(setting.SelectedOption)
                ? $"No launch option is configured for {game.Name}."
                : $"The selected {game.Name} install option '{setting.SelectedOption}' no longer exists. Choose another install or rescan.");
            Diagnostic(game, null, "validation",
                string.IsNullOrWhiteSpace(setting.SelectedOption)
                    ? "No launch option is configured."
                    : $"Selected option '{setting.SelectedOption}' no longer exists.", false);
            return LaunchResult.Failed;
        }

        Diagnostic(game, option, "request", $"Launch requested; strategy={setting.Strategy}, profile={setting.ActiveProfileId ?? "none"}.");
        if (IsRunning(option, out int existingPid))
        {
            report($"{game.Name} is already running.");
            if (setting.FocusWhenRunning) FocusGame(option);
            Diagnostic(game, option, "already-running", $"Game is already running (pid {existingPid}).", true, processId: existingPid);
            return LaunchResult.AlreadyRunning;
        }

        try
        {
            // HDR option: apply its pre-launch switch (registry key or ini
            // edit), then launch through the normal path below — direct,
            // hidden launcher, or Steam, exactly as the base option does.
            // Plain option: clear any HDR state a previous HDR launch left.
            if (option.HdrEnabled)
                EnableHdr(game, option, report);
            else if (game.Options.Any(o => o.HdrEnabled))
                DisableHdr(game, report);

            if (option.IsSteam)
                return await LaunchSteamAsync(option, game, setting, report, ct);

            var strategy = setting.Strategy;
            Diagnostic(game, option, "strategy", $"Selected strategy {strategy}; direct={option.HasDirectExe}, launcher={option.HasLauncher}.");

            // No direct exe available -> must use the launcher.
            if (!option.HasDirectExe)
                return await LaunchHiddenAsync(option, game, setting, report, ct);

            if (strategy == LaunchStrategy.Hidden)
                return await LaunchHiddenAsync(option, game, setting, report, ct);

            // The exe needs the launcher's session/monitor handshake and
            // exits shortly after a direct start (e.g. Silver Palace).
            if (strategy == LaunchStrategy.Auto && option.PreferLauncher && option.HasLauncher)
                return await LaunchHiddenAsync(option, game, setting, report, ct);

            if (strategy == LaunchStrategy.Direct)
                return await LaunchDirectAsync(option, game, setting, report, ct, allowFallback: false);

            // Auto: try direct, fall back to the hidden launcher.
            return await LaunchDirectAsync(option, game, setting, report, ct, allowFallback: option.HasLauncher);
        }
        catch (OperationCanceledException ex)
        {
            report("Launch cancelled.");
            Diagnostic(game, option, "cancelled", "Launch cancelled.", false, ex);
            return LaunchResult.Failed;
        }
        catch (Exception ex)
        {
            report($"Launch failed: {ex.Message}");
            Diagnostic(game, option, "error", $"Launch failed: {ex.Message}", false, ex);
            return LaunchResult.Failed;
        }
    }

    /// <summary>Recovery path used by the diagnostics page: official launcher first.</summary>
    public Task<LaunchResult> LaunchWithOfficialLauncherAsync(
        GameDefinition game, GameUserSetting setting, Action<string> report, CancellationToken ct = default)
        => LaunchWithOfficialLauncherAsync(game, game.GetOption(setting.SelectedOption), setting, report, ct);

    /// <summary>Recovery for a specific historical diagnostic option, when known.</summary>
    public async Task<LaunchResult> LaunchWithOfficialLauncherAsync(
        GameDefinition game, LaunchOption? option, GameUserSetting setting,
        Action<string> report, CancellationToken ct = default)
    {
        if (option is null)
        {
            report(string.IsNullOrWhiteSpace(setting.SelectedOption)
                ? $"No launch option is configured for {game.Name}."
                : $"The selected {game.Name} install option '{setting.SelectedOption}' no longer exists. Choose another install or rescan.");
            Diagnostic(game, null, "recovery-validation",
                string.IsNullOrWhiteSpace(setting.SelectedOption)
                    ? "No launch option is configured for recovery."
                    : $"Selected option '{setting.SelectedOption}' no longer exists.", false);
            return LaunchResult.Failed;
        }

        Diagnostic(game, option, "recovery-request", "Retry requested through the official launch route.");
        if (IsRunning(option, out int existingPid))
        {
            report($"{game.Name} is already running.");
            if (setting.FocusWhenRunning) FocusGame(option);
            Diagnostic(game, option, "recovery-already-running",
                $"Game is already running (pid {existingPid}); no second launcher was started.",
                true, processId: existingPid);
            return LaunchResult.AlreadyRunning;
        }

        try
        {
            // Recovery uses the official route, but it must not bypass the same
            // HDR preflight/cleanup as a normal launch.
            if (option.HdrEnabled)
                EnableHdr(game, option, report);
            else if (game.Options.Any(o => o.HdrEnabled))
                DisableHdr(game, report);

            if (option.IsSteam)
                return await LaunchSteamAsync(option, game, setting, report, ct);
            return await LaunchHiddenAsync(option, game, setting, report, ct);
        }
        catch (OperationCanceledException ex)
        {
            report("Recovery cancelled.");
            Diagnostic(game, option, "recovery-cancelled", "Recovery cancelled.", false, ex);
            return LaunchResult.Failed;
        }
        catch (Exception ex)
        {
            report($"Recovery failed: {ex.Message}");
            Diagnostic(game, option, "recovery-error", $"Recovery failed: {ex.Message}", false, ex);
            return LaunchResult.Failed;
        }
    }

    private async Task<LaunchResult> LaunchDirectAsync(
        LaunchOption option, GameDefinition game, GameUserSetting setting, Action<string> report, CancellationToken ct, bool allowFallback)
    {
        report($"Starting {game.Name} directly…");
        Diagnostic(game, option, "direct-start", $"Starting {option.GameExe} directly.");
        // UseShellExecute=true so elevation-required exes (e.g. Genshin's)
        // get a UAC prompt instead of Process.Start throwing 740.
        var psi = new ProcessStartInfo(option.GameExe!)
        {
            WorkingDirectory = ResolveWorkDir(option),
            UseShellExecute = true,
        };
        psi.Arguments = JoinArguments(option.GameArgs, setting.CustomArguments);

        try
        {
            using var started = Process.Start(psi);
            Diagnostic(game, option, "process-started", $"Direct process started (pid {started?.Id.ToString() ?? "unknown"}).", true, processId: started?.Id);
        }
        catch (Exception ex)
        {
            report($"Could not start the game executable: {ex.Message}");
            Diagnostic(game, option, "direct-start", $"Could not start the game executable: {ex.Message}", false, ex);
            if (allowFallback)
            {
                Diagnostic(game, option, "fallback", "Direct start failed; trying the official launcher.", false, ex);
                return await LaunchHiddenAsync(option, game, setting, report, ct);
            }
            return LaunchResult.Failed;
        }

        int pid = await WaitForGameAsync(option, SettleMs, ct);
        if (pid != 0)
        {
            Diagnostic(game, option, "process-seen", $"Game process appeared (pid {pid}).", true, processId: pid);
            // Watch it for a while: some games start, then exit once they
            // realise they were launched without the official launcher.
            // Only count it as started if it survives the whole window.
            bool survived = true;
            int watched = 0;
            while (watched < StabilityMs && !ct.IsCancellationRequested)
            {
                await Task.Delay(PollStepMs, ct);
                watched += PollStepMs;
                if (!IsRunning(option, out _)) { survived = false; break; }
            }
            if (survived)
            {
                await ApplyWindowProfileAsync(option, pid, setting);
                report($"{game.Name} is running.");
                Diagnostic(game, option, "stable", $"Game remained running through the stability window (pid {pid}).", true, processId: pid);
                return LaunchResult.Started;
            }
            report($"{game.Name} closed unexpectedly during start-up.");
            Diagnostic(game, option, "early-exit", $"Game closed during start-up (pid {pid}); recovery is available.", false, processId: pid);
        }
        else
        {
            report("Direct launch did not start the game.");
            Diagnostic(game, option, "no-process", "Direct launch did not start a watched game process.", false);
        }

        if (allowFallback)
        {
            Diagnostic(game, option, "fallback", "Direct launch did not remain stable; trying the official launcher.", false);
            return await LaunchHiddenAsync(option, game, setting, report, ct);
        }
        Diagnostic(game, option, "failed", "Direct-only launch failed; official-launcher fallback is disabled.", false);
        return LaunchResult.Failed;
    }

    private Task<LaunchResult> LaunchHiddenAsync(
        LaunchOption option, GameDefinition game, GameUserSetting setting, Action<string> report, CancellationToken ct)
    {
        if (!option.HasLauncher)
        {
            report("No official launcher is configured for this install, and the direct launch failed.");
            Diagnostic(game, option, "launcher-missing", "No official launcher is configured for this install.", false);
            return Task.FromResult(LaunchResult.Failed);
        }

        report($"Starting the official {game.Name} launcher in the background…");
        Diagnostic(game, option, "launcher-start", $"Starting official launcher {option.LauncherExe}.");
        // UseShellExecute=true so elevation-required launchers (e.g. Netmarble)
        // get a UAC prompt instead of Process.Start throwing 740.
        var psi = new ProcessStartInfo(option.LauncherExe!)
        {
            WorkingDirectory = Path.GetDirectoryName(option.LauncherExe)!,
            UseShellExecute = true,
        };
        if (!string.IsNullOrWhiteSpace(option.LauncherArgs)) psi.Arguments = option.LauncherArgs;

        Process? launcher;
        try { launcher = Process.Start(psi); }
        catch (Exception ex)
        {
            report($"Could not start the launcher: {ex.Message}");
            Diagnostic(game, option, "launcher-start", $"Could not start the launcher: {ex.Message}", false, ex);
            return Task.FromResult(LaunchResult.Failed);
        }
        if (launcher is null)
        {
            report("Could not start the launcher.");
            Diagnostic(game, option, "launcher-start", "Could not start the launcher.", false);
            return Task.FromResult(LaunchResult.Failed);
        }
        int launcherPid = launcher.Id;
        Diagnostic(game, option, "launcher-started", $"Official launcher started (pid {launcherPid}).", true, processId: launcherPid);

        // Wait for the launcher to create its main window, then get it out of the way.
        _ = Task.Run(async () =>
        {
            try
            {
                int waited = 0;
                IntPtr hwnd = IntPtr.Zero;
                while (waited < LauncherWindowWaitMs)
                {
                    try { launcher.Refresh(); } catch { }
                    hwnd = NativeMethods.GetMainWindowProcess((uint)launcherPid);
                    if (hwnd != IntPtr.Zero) break;
                    await Task.Delay(PollStepMs);
                    waited += PollStepMs;
                }
                if (hwnd != IntPtr.Zero)
                    NativeMethods.MinimizeProcessWindows((uint)launcherPid);
            }
            catch { /* best effort */ }
        }, ct);

        // Kick off a background watcher so the UI can flip to "running" when the game appears.
        _ = Task.Run(async () =>
        {
            try
            {
                int pid = await WaitForGameAsync(option, BackgroundWatchMs, ct);
                if (pid != 0)
                {
                    await ApplyWindowProfileAsync(option, pid, setting);
                    report($"{game.Name} is running.");
                    Diagnostic(game, option, "game-running", $"Game appeared through the official launcher (pid {pid}).", true, processId: pid);
                }
                else
                {
                    Diagnostic(game, option, "watch-timeout", "The game did not appear within the launcher watch window.", false);
                }
            }
            catch (Exception ex)
            {
                Diagnostic(game, option, "watch-error", $"Launcher watch failed: {ex.Message}", false, ex);
            }
        }, ct);

        report($"{game.Name} launcher is running in the background — the game will open once it's ready.");
        return Task.FromResult(LaunchResult.Started);
    }

    private Task<LaunchResult> LaunchSteamAsync(
        LaunchOption option, GameDefinition game, GameUserSetting setting, Action<string> report, CancellationToken ct)
    {
        if (!option.SteamAppId.HasValue)
        {
            report("This option has no Steam app id configured.");
            Diagnostic(game, option, "steam-error", "This option has no Steam app id configured.", false);
            return Task.FromResult(LaunchResult.Failed);
        }

        report($"Launching {game.Name} through Steam…");
        Diagnostic(game, option, "steam-start", $"Requesting Steam app {option.SteamAppId.Value}.");
        try
        {
            Process.Start(new ProcessStartInfo($"steam://rungameid/{option.SteamAppId.Value}")
            {
                UseShellExecute = true,
            })?.Dispose();
        }
        catch (Exception ex)
        {
            report($"Could not reach Steam: {ex.Message}");
            Diagnostic(game, option, "steam-start", $"Could not reach Steam: {ex.Message}", false, ex);
            return Task.FromResult(LaunchResult.Failed);
        }

        _ = Task.Run(async () =>
        {
            try
            {
                int pid = await WaitForGameAsync(option, BackgroundWatchMs, ct);
                if (pid != 0)
                {
                    await ApplyWindowProfileAsync(option, pid, setting);
                    report($"{game.Name} is running.");
                    Diagnostic(game, option, "game-running", $"Game appeared through Steam (pid {pid}).", true, processId: pid);
                }
                else
                {
                    Diagnostic(game, option, "watch-timeout", "The game did not appear within the Steam watch window.", false);
                }
            }
            catch (Exception ex)
            {
                Diagnostic(game, option, "watch-error", $"Steam watch failed: {ex.Message}", false, ex);
            }
        }, ct);

        Diagnostic(game, option, "steam-started", "Steam launch requested; watching for the game process.", true);
        return Task.FromResult(LaunchResult.Started);
    }

    private static async Task<int> WaitForGameAsync(LaunchOption option, int timeoutMs, CancellationToken ct)
    {
        int elapsed = 0;
        while (elapsed < timeoutMs && !ct.IsCancellationRequested)
        {
            foreach (var name in option.WatchProcesses)
            {
                Process[] procs;
                try { procs = Process.GetProcessesByName(name); } catch { continue; }
                if (procs.Length > 0)
                {
                    int pid = procs[0].Id;
                    foreach (var p in procs) p.Dispose();
                    return pid;
                }
            }
            await Task.Delay(PollStepMs, ct);
            elapsed += PollStepMs;
        }
        return 0;
    }

    private static string JoinArguments(string? configured, string? profile)
    {
        if (string.IsNullOrWhiteSpace(configured)) return profile?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(profile)) return configured;
        return $"{configured} {profile.Trim()}";
    }

    private static Task ApplyWindowProfileAsync(LaunchOption option, int pid, GameUserSetting setting)
    {
        if (setting.WindowMode == LaunchWindowMode.Default) return Task.CompletedTask;

        // Run the bounded window-handle wait and Win32 treatment off the WPF
        // thread. A process can appear before its main window, but window
        // treatment is best-effort and must never block Play.
        return Task.Run(() =>
        {
            try
            {
                IntPtr hwnd = IntPtr.Zero;
                for (int i = 0; i < 8 && hwnd == IntPtr.Zero; i++)
                {
                    hwnd = NativeMethods.GetMainWindowProcess((uint)pid);
                    if (hwnd == IntPtr.Zero) Thread.Sleep(250);
                }
                if (hwnd != IntPtr.Zero)
                    NativeMethods.ApplyWindowProfile(hwnd, setting.WindowMode, setting.Width, setting.Height);
            }
            catch { /* window treatment is best-effort and never blocks Play */ }
        });
    }

    private static string ResolveWorkDir(LaunchOption option)
    {
        if (!string.IsNullOrWhiteSpace(option.WorkingDir) && Directory.Exists(option.WorkingDir))
            return option.WorkingDir!;
        if (!string.IsNullOrWhiteSpace(option.GameExe))
            return Path.GetDirectoryName(option.GameExe!) ?? Environment.CurrentDirectory;
        return Environment.CurrentDirectory;
    }
}