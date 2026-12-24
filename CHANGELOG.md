# Changelog

All notable changes to Nexus are documented in this file.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.3.0] — 2026-12-24

### Added

- **Persisted play-session history** for each game, recorded alongside the
  existing lifetime play-time aggregates.
- **Rolling last-7-days play-time total** in the Library, derived from the
  recorded play sessions.
- **Most-played and recent sessions** shown in the Library, based on the
  persisted play-session history.

### Changed

- Play-session history is capped at the **200 most recent sessions per game**;
  older sessions are pruned on save. Lifetime aggregates
  (`totalPlayMilliseconds` and last-played timestamps) remain authoritative
  and are unaffected by that pruning.

## [1.2.0] — 2026-12-22

### Added

- **Library insights dashboard** with installed/catalogue counts, installed
  storage, total play time, last-played timestamps, and per-game details.
- **Game update centre** with installed version/option details and buttons for
  each publisher's official updater, store, or download page. Nexus does not
  claim an update is available without evidence from the official flow.
- **Unified news and events inbox** with game/category/search/watch filters,
  persistent read state, and notifications for newly arrived posts from watched
  games. The notification banner opens the inbox.
- **Named per-game launch profiles** for install/HDR option, launch strategy,
  focus behavior, window treatment, window dimensions, and custom direct-launch
  arguments. Profiles are saved in the existing atomic `config.json`.
- **Structured launch diagnostics and recovery**: JSONL launch history under
  `%APPDATA%\Nexus\diagnostics`, phase/error/process details, log-folder access,
  and one-click retry through the official launcher.

### Fixed

- Silver Palace now uses its official launcher for Auto launches, including
  seeded installs; direct launches still watch for early exit and fall back when
  permitted (commit `b035168`).
- News refreshes update cards in place and preserve the selected game, running
  state, and play-time session instead of resetting them.
- Diagnostics initialization and launch logging are best-effort and cannot
  prevent Nexus from starting or launching a game.
- Diagnostics retries preserve the recorded install option, respect the normal
  running/HDR launch preflight, and report official-launcher handoffs accurately.
- Play-time sessions are process-ID aware, survive install-option switches, and
  are finalized when Nexus closes.
- News IDs stay stable when a publisher changes mutable post metadata; feed
  failures are reported separately instead of being shown as a successful refresh.
- Replacement HDR INI backups are keyed to the exact target file, and explicit
  fullscreen window profiles stay on the game's current monitor.
- Empty or stale selected install options are repaired during configuration
  migration and detection instead of silently launching another route.

## [1.1.0] — 2026-12-20

### Added

- All 12 catalogue games are now shown in the sidebar, not just the ones
  installed on this PC: Zenless Zone Zero, Honkai: Star Rail, Tower of
  Fantasy, Blue Archive, Arknights, Punishing: Gray Raven, and Uma
  Musume, each with splash art, sidebar logo, social rail, and live
  news (Steam announcements, the HoYoverse content API, or curated
  official-site rows for Arknights). Not-installed games show **Install**
  instead of Play, routed Steam → Epic → official download page.
- **Native HDR options** for three games: Genshin Impact (hidden
  registry switch, as in the standalone HDR shortcut), Wuthering Waves
  (`bUseHDRDisplayOutput` in `GameUserSettings.ini`), and Neverness to
  Everness (Unreal HDR settings in `Engine.ini`, original backed up).
  HDR state is cleared when a plain install option is chosen. See
  `docs/HDR.md`.
- **"Only show installed games"** setting in Settings → Library, hiding
  catalogue games that aren't installed on this PC.
- **Nexus self-updater**: Settings → Library → *Check for updates*
  queries GitHub Releases, downloads the installer, verifies its
  `.sha256` checksum when published, and installs it silently.

### Fixed

- Direct launches of elevation-required executables (e.g. Genshin's)
  no longer fail with "requires elevation"; Windows shows the UAC
  prompt instead.
- Detection failures (denied registry keys, unreadable Steam files)
  no longer abort startup; config saves are atomic and null-tolerant;
  rebuilds no longer reset your selected game or interrupt an
  in-flight launch.
- News feeds no longer discard a whole game's posts over one malformed
  field; the Options menu is capped at a normal width instead of
  stretching across the window.
- Tower of Fantasy's Top Up entry, empty news tabs, and dead
  Folder/Install controls for not-installed games.

## [1.0.0] — 2026-12-20

First public release.

### Added

- Unified launcher for installed gacha games, with auto-detection of
  launchers via the uninstall registry, Steam manifests, and known
  game-hub roots (12-title catalogue).
- Icon and splash-art harvesting from the game installs themselves,
  with Steam CDN and bundled art as fallbacks.
- Launcher-style pages for every game: vertical social rail, event banner
  carousel, News / Notices / Events tabs, and live news lists.
- Live news feeds from HoYoverse (Genshin Impact), the official site
  (Neverness to Everness), the official news API (Silver Palace), and
  Steam announcements (Wuthering Waves, The Seven Deadly Sins: Origin).
- One-click **Play**, with Smart (auto), Direct only, and Hide launcher
  launch modes, multiple installs per game, and Steam launches.
- **Check for updates** via the official launcher, with a live status that
  follows the launcher's activity and clears when it goes idle or exits.
- **Download / Install** routing: Steam store page first, then Epic Games
  Store, then the publisher's official launcher download page.
- In-app **Top Up** panel (WebView2) with each game's official top-up
  centre and a Japan-VPN checkout tip.
- Settings with per-game install and launch-mode dropdowns, a
  focus-when-running toggle, library rescan, and config-folder access.
- Windows installer (`NexusSetup-1.0.0.exe`): per-user install, Start Menu
  entry, optional desktop shortcut, and uninstaller that preserves user
  settings.

### Notes

- The installer is self-contained; no .NET runtime install is required.
- The installer is not code-signed, so Windows SmartScreen may show a
  warning on first run. Choose **More info → Run anyway**.
- User settings live in `%APPDATA%\Nexus\config.json` and are preserved
  when Nexus is uninstalled.
