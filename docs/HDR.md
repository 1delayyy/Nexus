# Native HDR for Genshin Impact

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
