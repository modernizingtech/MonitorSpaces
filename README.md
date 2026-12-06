# MonitorSpaces

MonitorSpaces gives each physical monitor its own workspaces on Windows 11 x64. Switch workspaces on one display without changing the others or modifying Windows' built-in virtual desktops. Windows 10 compatibility has not been validated.

- Switch from the tray, the live Overview, or configurable keyboard shortcuts.
- Name workspaces per monitor and optionally show a switch indicator.
- Recover windows hidden by MonitorSpaces from the tray. Settings closes independently of the lightweight background app.

## Download and run

1. Download `MonitorSpaces-1.0.0-win-x64.zip` and its SHA-256 checksum from this repository's **Releases** tab.
2. Extract the entire ZIP, keeping the `Settings` folder beside `MonitorSpaces.exe`.
3. Run `MonitorSpaces.exe`. Click its notification-area icon to open Overview, or right-click for Settings, recovery, and Exit.

After download, standalone use requires no installation, account, activation, internet connection, Microsoft Store services, or separately installed .NET runtime. Bundled runtime notices are in the ZIP's `NOTICES` folder.

## Default shortcuts

| Shortcut | Action |
| --- | --- |
| `Ctrl+Alt+Left` / `Ctrl+Alt+Right` | Previous / next workspace on the monitor under the pointer |
| `Ctrl+Alt+1` through `Ctrl+Alt+4` | Select workspace 1–4 on the monitor under the pointer |
| `Ctrl+Alt+Shift+Left` / `Ctrl+Alt+Shift+Right` | Move the foreground window to the previous / next workspace on its current monitor |

## Build and package

Use the .NET SDK pinned in `global.json`. Run `dotnet build .\MonitorSpaces.sln -c Release` or `dotnet test .\MonitorSpaces.sln -c Release`. To build the standalone ZIP, run `.\tools\Build-MonitorSpacesStandalone.ps1` with the Desktop development with C++ workload installed. Optional MSIX packaging remains available via `.\tools\Build-MonitorSpacesMsix.ps1`; Store submission requires the real Partner Center identity.

[Support and privacy](https://modernizingtech.com/monitorspaces/support/) · [Architecture](ARCHITECTURE.md) · [Recovery](RECOVERY.md) · [Testing](TESTING.md) · [Performance](PERFORMANCE.md)
