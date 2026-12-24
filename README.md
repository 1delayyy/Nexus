# Nexus

Nexus is a unified desktop launcher for gacha games on Windows. It finds the
gacha launchers already installed on your PC, shows each game with its own
launcher-style page — key art, live news, event banner, social links — and
launches the game with one click. No hunting through folders or installers.

![Nexus — Genshin Impact page](docs/screenshot.png)

> **Unofficial.** Nexus is not affiliated with HoYoverse, Perfect World,
> Elementa, Netmarble, Kuro Games, or any other publisher. Game names, art,
> and logos belong to their respective owners.

## Download

Grab **`NexusSetup-1.3.0.exe`** from the
[latest release](https://github.com/1delayyy/Nexus/releases/latest) and run it.
The installer is per-user (no administrator prompt), installs to
`%LocalAppData%\Programs\Nexus`, and adds a Start Menu entry (optional desktop
shortcut). The build is self-contained — **no .NET runtime install needed** —
and uses the Microsoft Edge WebView2 runtime, which ships with Edge on
Windows 10/11 (x64).

## What it does

- **Auto-detection.** On startup, Nexus scans the uninstall registry, Steam
  manifests, and known game-hub roots for the 12 games in its catalogue
  (Genshin Impact, Neverness to Everness, Silver Palace, The Seven Deadly
  Sins: Origin, Wuthering Waves, Zenless Zone Zero, Honkai: Star Rail,
  Tower of Fantasy, Blue Archive, Arknights, Punishing: Gray Raven,
  Uma Musume). New installs appear automatically; icons and splash art are
  harvested from the installs themselves, with Steam CDN and bundled art as
  fallbacks.
- **Launcher-style pages.** Each game gets a rail layout like its official
  launcher: a vertical social rail on the right, an event banner carousel,
  News / Notices / Events tabs, and a live news list. Every button opens the
  real official page or account.
- **Live news.** Feeds refresh in the background:
  - Genshin Impact — HoYoverse's official news API
  - Neverness to Everness — the official site's news index
  - Silver Palace — the official site's news API (Events / Bulletins)
  - Wuthering Waves & The Seven Deadly Sins: Origin — official Steam announcements
- **One-click Play.** The start button is always **Play**. Behind it, Nexus
  launches via the game's direct executable, its official launcher, or Steam,
  according to the launch mode you pick.
- **Check for updates.** Opens the official launcher visibly so you can watch
  patch checks and downloads there. Nexus shows a live status while the
  launcher is working, and clears it once the launcher goes idle or exits.
- **Library, updates, news, and diagnostics workspaces.** The sidebar opens a
  Library insights dashboard, a per-game official update centre, a unified
  news/events inbox with watch/read filters and notifications, and structured
  launch diagnostics with official-launcher recovery. The Library also shows
  a rolling last-7-days play-time total, most-played games, and recent play
  sessions from the persisted play-session history.
- **Named launch profiles.** Settings → GAMES lets you save and apply reusable
  install/HDR, launch-mode, window, and custom-argument combinations. Custom
  arguments are appended to direct launches; window treatment is best-effort.
- **Download / Install.** For games that aren't installed, Nexus sends you to
  the **Steam** store page first, then **Epic Games Store**, then the
  publisher's official launcher download page. The Options menu also lists
  each store separately.
- **Top Up, in-app.** The **⬆ Top Up** button (bottom-right corner) lists each
  game's official top-up centre and opens it inside Nexus (WebView2) — no
  browser tab jumping. The panel reminds you to use a Japan VPN before
  checkout, when the official stores often bill in JPY at lower prices.
- **Settings.** Per-game install and launch mode, a “focus when already
  running” toggle, library rescan, and opening the config folder.

## Launch modes

| Mode | What it does |
|---|---|
| **Smart (auto)** *(default)* | Tries the game executable directly when supported; games with a required launcher handshake use that launcher. Falls back to the official launcher running hidden in the background. |
| **Direct only** | Starts the game executable directly, never touching the official launcher. Fastest, but may fail where a launcher login is required. |
| **Hide launcher** | Always starts the official launcher and minimises it; login and patching happen there, then the game opens. Most compatible. |

## Configuration

Everything lives in **`%APPDATA%\Nexus\config.json`** — game paths, chosen
install, launch mode, and store links. Plain JSON, safe to edit by hand.
Corrupted config is backed up to `config.json.bak` and reseeded. Launch profiles,
watch/read state, play time, and official-update metadata are stored there too.
Play-session history is persisted per game in the same `config.json` (each
session's start/end time and duration), capped at the 200 most recent sessions
per game; lifetime play-time aggregates remain authoritative when older
sessions are pruned. Structured launch history is appended to
`%APPDATA%\Nexus\diagnostics\launches.jsonl`.

Run `Nexus --scan` to write a detection report to
`%APPDATA%\Nexus\scan-report.json` without opening the GUI.

## Building from source

Requires the .NET 8 SDK on Windows. To produce the installer (self-contained
publish + Inno Setup):

```powershell
.\build-release.ps1
# -> dist\NexusSetup-1.3.0.exe
```

Or build just the app:

```powershell
dotnet publish Nexus.csproj -c Release -r win-x64 --self-contained true -o publish
```

Inno Setup 6 (`ISCC.exe`) must be on `PATH` or in its standard install
locations for the installer step.

## Project layout

```
Nexus/
  MainWindow.xaml(.cs)      UI: sidebar, rail launcher page, top-up view, settings
  App.xaml(.cs)             theme, styles, converters
  ViewModels/               MVVM bindings (MainViewModel, GameCardViewModel)
  Nexus.Core/               shared logic, no WPF references
    Models/GameDefinition.cs        game, launch-option, settings models
    Services/
      ConfigService.cs            config load/save, seeds, detection merge
      DetectionService.cs         registry + Steam + known-root detection
      GameSignatures.cs           catalogue of known gacha titles
      AssetHarvester.cs           exe icons, cache/CDN art harvesting
      LaunchService.cs            direct / hidden-launcher / Steam launching
      NewsFeedService.cs          HoYoverse, Perfect World, Elementa, Steam feeds
  Nexus.Web/                optional localhost web front end (Nexus.Core over HTTP)
  Assets/                   logos, splash art, app icon
  installer/Nexus.iss       Inno Setup script for the release installer
  docs/PLAN.md              architecture notes
```

## License

[MIT](LICENSE)
