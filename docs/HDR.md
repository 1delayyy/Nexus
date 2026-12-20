# Native HDR

Nexus can turn on native HDR for the games that expose a switch Nexus can
set safely. Each appears as an **HDR (native)** install option (Options ▾ →
INSTALL, or the install dropdown in Settings → Games). Nexus applies the
switch on every launch, so a game resetting it on exit doesn't matter.

| Game | How Nexus enables HDR |
| --- | --- |
| Genshin Impact | Registry key `WINDOWS_HDR_ON_h3132281285 = 1` (see below) |
| Wuthering Waves | `bUseHDRDisplayOutput=True` in `GameUserSettings.ini` |
| Neverness to Everness | HDR `RendererSettings` written into `Engine.ini` (read-only, original backed up) |

## Requirements (all games)

- An HDR-capable monitor (e.g. the ASUS XG27ACDMS) connected over DisplayPort
  or HDMI 2.1.
- Windows HDR turned **on**: Settings → System → Display → **Use HDR**,
  with a supported HDR format (e.g. HDR10) selected.
- Play in fullscreen.

## Genshin Impact

Genshin Impact hides a native HDR switch behind a registry value. Nexus can
turn it on for you with the **HDR (native)** install option.

## Requirements

- An HDR-capable monitor (e.g. the ASUS XG27ACDMS) connected over DisplayPort
  or HDMI 2.1.
- Windows HDR turned **on**: Settings → System → Display → **Use HDR**,
  with a supported HDR format (e.g. HDR10) selected.
- The standalone Genshin install at
  `D:\games\Genshin Impact game\GenshinImpact.exe` (the HDR option launches
  this build directly — it does not go through the Epic Games launcher).

## How to use it

1. In Nexus, select **Genshin Impact**.
2. Open **Options ▾** and pick **HDR (native)** under INSTALL
   (or change the install dropdown in Settings → Games).
3. Press **Play**.

Nexus sets the registry key first, then starts the game directly:

```
HKCU\SOFTWARE\miHoYo\Genshin Impact
    WINDOWS_HDR_ON_h3132281285  (REG_DWORD) = 1
```

The status line will say “Native HDR enabled (registry key set) — launching
with HDR…”. If the game ever resets the key between sessions, just launch
via the HDR option again — Nexus sets it on every launch.

## Verify it took effect

```powershell
reg query "HKCU\SOFTWARE\miHoYo\Genshin Impact" /v WINDOWS_HDR_ON_h3132281285
```

The value should be `0x1`. The monitor should switch into HDR mode and the
game should render with HDR.

## Troubleshooting

- **Key is set but no HDR:** confirm Windows HDR is on and the display is
  using an HDR-capable input/format. HDR only applies in fullscreen.
- **Key keeps resetting:** the game can clear it on exit. Relaunch via the
  HDR option, or use the standalone shortcut
  `Genshin Impact (HDR).lnk` / `Launch Genshin - native HDR.bat`, which sets
  the same key before starting the game.
- **Wrong install:** the HDR option always uses the standalone exe above.
  If you move the game, update the `hdr` option's `gameExe` / `workingDir`
  in `%APPDATA%\Nexus\config.json`.

## Wuthering Waves

Nexus sets `bUseHDRDisplayOutput=True` in

```
{install}\Client\Saved\Config\WindowsNoEditor\GameUserSettings.ini
```

before launching through the detected Steam install. The game may write
`False` back on exit — Nexus re-applies it on every HDR launch.

Expect a washed-out UI and brightness capped at ~140 nits (the engine's
HDR output for this build); the cleaner route is the RenoDX mod, which
Nexus does not install.

## Neverness to Everness

Nexus writes Unreal HDR output settings into `Engine.ini` under
`%LOCALAPPDATA%\HT\Saved_Global\Config\Windows\` (standalone) or
`Saved_GlobalSteam\` (Steam install), marks it read-only so the game keeps
it, and launches normally:

```ini
[/Script/Engine.RendererSettings]
r.HDR.EnableHDROutput=1
r.HDR.UI.Level=1.0
r.HDR.Display.MaxLuminance=1000
r.HDR.Display.MidLuminance=18
```

The game's original (encoded) `Engine.ini` is backed up once to
`%APPDATA%\Nexus\hdr-backups\nte\<timestamp>\` before the first rewrite.
Verify with the NVIDIA DLSS HUD: it should show `DX12` and
`HDR Mode: Custom`.

## Why not the other games?

- **Honkai: Star Rail / Zenless Zone Zero** — no `WINDOWS_HDR_ON` registry
  switch in their builds (HDR is only available via the RenoDX mod).
- **Tower of Fantasy, The Seven Deadly Sins: Origin, Silver Palace** —
  Unreal Engine games, but no game-specific forced-HDR method is tested
  for them; the generic Engine.ini forcing is untested and (for SDS)
  would touch a game with anti-cheat. Not added blind.
- **Blue Archive, Arknights, Uma Musume** — Unity builds with HDR output
  disabled; no pre-launch switch exists.
- **Punishing: Gray Raven** — already has an in-game HDR ON/OFF toggle in
  its graphics settings, so no launcher option is needed.
