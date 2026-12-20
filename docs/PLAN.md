# Nexus — unified gacha launcher: plan & status

## The idea

One launcher that detects the gacha launchers already installed on the PC
(Genshin, NTE, Silver Palace, Wuthering Waves, …), pulls each game's
displayed icon and splash art from its own install, and presents them as
pages inside Nexus. Pick a game, click, done — no hunting through folders.
The official launcher still does login/patching (hidden in the background
by default), so Nexus stays compatible where direct launch fails.

## Reality check (verified on this PC, 2026-12-20)

The official launchers are **Electron / CEF web apps** (HoYo `HYLauncher`,
NTE CEF cache, Wuthering `KRWebViewRuntime`, Netmarble Electron). Their
promo art is therefore **not loose files** on disk — it is streamed from
publisher CDNs at runtime or packed inside bundles (`.asar`, `.pak`,
`KRLauncher*.SkinRes.dll`). Consequences:

| Asset | Source of truth | How Nexus gets it |
|---|---|---|
| Sidebar icon | Icon embedded in the launcher/game `.exe` | Extracted with `ExtractIconEx` → `%AppData%\Nexus\cache\icons\<id>.png` |
| Splash art | Launcher runtime cache, when present | Largest image (≥80 KB) in `cache/`-like folders of the install, copied to `cache\art\` |
| Splash art (Steam games) | Steam public CDN | `cdn.cloudflare.steamstatic.com/steam/apps/<id>/library_hero.jpg` → `header.jpg` → `capsule_616x353.jpg` |
| Fallback art | Bundled with Nexus | `Assets\art\*.jpg` (curated screenshots) — used when nothing above applies |
| Version | `config.ini` `game_version=` (HoYo) | Read when no curated version title exists |
| News / events / live video | Publisher APIs / in-launcher web views | **Not scraped.** Curated `Home` content in config; live login/patching stays in the official launcher |

So "their launcher inside ours" is a faithful *front end* (their icon, their
art, their version), not an embedded live launcher — embedding the real
Electron/CEF launcher inside a WPF window would require hosting its web
view and re-implementing its update/auth flow, and would break whenever a
publisher ships a launcher update.

## Implemented (phase 1)

- `Services/GameSignatures.cs` — catalogue of 12 known gacha titles:
  name/publisher keywords, Steam app ids, launcher/game exe names,
  bundled fallbacks. Unknown games are never guessed (a Steam library of
  non-gacha games must not flood the sidebar).
- `Services/DetectionService.cs` — three sources:
  1. Uninstall registry (HKLM/HKCU, incl. WOW6432) by name/publisher →
     `InstallLocation`.
  2. Steam `libraryfolders.vdf` + `appmanifest_*.acf`, matched by app id.
  3. Known game-hub roots (`D:\games`, `D:\Epic Games`,
     `C:\Program Files\Netmarble`, Steam `common` dirs, `D:\` top level),
     shallow scan requiring *distinctive* evidence — a bare
     `launcher.exe` alone never matches (War Thunder / Wallpaper Engine
     trap). Subfolders of a matched install are not double-counted.
  - De-dupe by Steam app id, install folder, or shared game/launcher exe,
    so registry + Steam + folder hits merge into one entry with multiple
    launch options (e.g. NTE: Standalone + Steam + Steam install).
- `Services/AssetHarvester.cs` — icon extraction, local-cache art,
  Steam CDN art, HoYo version parsing. User-set absolute art/logo paths
  are never overwritten; bundled/auto art is refreshed on rescan.
- `ConfigService.DiscoverAndMerge()` — runs at startup and from
  Settings → Library → Rescan. Adds new games, adds missing options to
  known games, preserves selected option / launch strategy / custom art.
- Launcher page (WPF): the splash is now an overlay of live controls —
  version banner, headline, tabbed news (click a row for its detail),
  expandable event card, social rail, install/strategy pills, download
  bar, and a real Start button — instead of a click-anywhere picture.
  The bundled `Assets\art` for Genshin/Silver Palace are still full
  launcher screenshots, so their baked-in UI shows underneath the live
  controls; harvested/Steam art is clean key art and does not duplicate.
- Headless verification: `Nexus --scan` writes
  `%AppData%\Nexus\scan-report.json` (found games, options, exe existence,
  art/logo existence) without opening the GUI.

### Verified result on this PC

```
found=5 changed=True   (second run: changed=False — idempotent)
Genshin Impact        options=2  (Standalone, Epic Games)   art=bundled
Neverness to Everness options=3  (Standalone, Steam, Steam install)  art=local-cache
Silver Palace         options=1                            art=bundled
Seven Deadly Sins    options=3  (Netmarble, Steam, Steam install)    art=steam-cdn
Wuthering Waves      options=2  (Steam install, Steam)     art=steam-cdn   ← new, auto-detected
```

## Web version

`Nexus.Web` is a localhost web front end (ASP.NET Core Minimal API +
vanilla JS, no build step) over the same `Nexus.Core` detection / harvest /
launch code as the WPF app. The browser only renders; the native server
process does the PC scanning and `.exe` launching a browser cannot do.

```powershell
dotnet publish Nexus.Web\Nexus.Web.csproj -c Release -o publish-web
.\Launch Nexus Web.cmd          # starts the server, opens http://localhost:5099
```

Endpoints: `GET /api/games`, `GET /art/{id}/{kind}`, `POST /api/games/{id}/launch`,
`POST /api/games/{id}/option|strategy`, `POST /api/rescan`,
`POST /api/settings/download`. Verified from the published folder:
5 games, art/logo bytes, rescan, and option switching all work.

What the web UI buys over WPF: animated hero art, easy carousel/promo
layouts, and a natural home for future (opt-in) news feeds. What it does
**not** buy: embedding a native Electron/CEF launcher inside a page —
impossible in any browser, same limit as before. A future desktop shell
(WebView2 or Tauri) would reuse `Nexus.Core` the same way.

## Phase 2 (not done, in priority order)

1. **Background scan** — detection currently runs synchronously at startup
   (~2 s). Move `DiscoverAndMerge` to a background task with a "scanning…"
   state; rebuild cards when it lands.
2. **Add-game UI** — manual "Add launcher…" (pick an exe/folder) for
   titles not in the signature catalogue, plus hide/remove for detected
   games the user doesn't want.
3. **Local art review** — when `local-cache` art is a screenshot rather
   than promo key art, let the user pick among candidates instead of
   "largest wins".
4. **Opt-in news feeds** — only behind an explicit setting, only from
   documented/public endpoints; default stays curated `Home` content.
5. **Start Menu shortcut source** — resolve `.lnk` targets as a fourth
   detection source for launchers with no registry/Steam footprint.
6. **Tests** — extract `DetectionService` parsing (VDF/ACF/registry rows)
   into pure functions with fixtures, so signature changes don't need a
   live PC to verify.

## Launching

Unchanged from before: click the splash (or a sidebar logo to select),
Nexus tries direct launch first, falls back to the official launcher
hidden in the background, or goes through Steam for Steam options.
