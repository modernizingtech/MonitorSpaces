# Recovery and hidden-window safety

The recovery journal—not current visibility—is the authority for windows hidden by MonitorSpaces.

## Before a hide

For every HWND, the application performs these steps in order:

1. verify the HWND still exists and is visible;
2. capture `WINDOWPLACEMENT` (flags, show command, minimized/maximized positions, and normal rectangle);
3. capture HWND, owning PID, monitor ID, workspace, and timestamp;
4. serialize the complete snapshot to a same-directory temporary file with `WriteThrough` and `Flush(true)`;
5. atomically replace `recovery.json`, retaining `recovery.json.bak` as the last-known-good snapshot;
6. attach the documented window property `IndependentDesktops.Hidden.v1` to the HWND;
7. call `ShowWindow(SW_HIDE)` and verify the window is no longer visible;
8. only then mark the domain window `HiddenByUs = true`.

If placement capture, durable journal write, window-property attachment, or native hiding fails, the window is left exposed. Elevated/protected windows therefore fail safe.

The HWND property is destroyed with the real window. Startup recovery requires a matching journal entry, HWND, PID, and marker, reducing the risk from HWND/PID reuse after a reboot.

## Restore

For each recorded window, the application validates survival, PID, and recovery marker, then calls `ShowWindow(SW_SHOWNA)`. Hiding did not destroy the HWND's native geometry or state, so recovery deliberately does not call `SetWindowPlacement`; this avoids overwriting Windows 11 arranged/snap state. The captured placement remains durable recovery evidence and supplies diagnostics. Only a successful show removes the journal entry and then clears the marker.

Journal removal is transactional. If atomic persistence fails, the entry is restored in memory and the HWND marker remains attached. This ordering guarantees that a disk error cannot erase both forms of evidence while a window may still be hidden.

Normal workspace switching restores only windows previously hidden by this app. It never treats all invisible windows as app-hidden.

## Clean shutdown

Shutdown first removes WinEvent hooks and hotkeys so no new visibility transitions begin. It then restores every domain window marked hidden and retries any carried recovery entries from an earlier process. Each HWND is isolated behind its own exception boundary, so one hostile or disappearing window cannot prevent the remaining windows from being exposed. The tray icon, HWND identity properties, and native resources are removed afterward.

If every entry is gone, the journal is marked clean, flushed, and both primary and backup files are deleted. If any restore fails, recovery state remains on disk for the next startup; it is not erased merely because shutdown was requested.

## Crash or forced termination

The in-progress session always has `CleanShutdown = false`. On next startup, recovery runs before current windows are adopted. Valid surviving entries are conservatively exposed. Failed entries are carried into the new session and remain available from the tray.

Atomic replacement means a crash before journal replacement leaves the prior valid file while the new window has not yet been hidden; a crash after replacement leaves the new intent recoverable. A source-generated JSON reader tries the primary snapshot and then its backup. If neither is valid, startup fails closed and does not overwrite the files.

## User recovery controls

- Tray: **Restore Windows Hidden By This App**
- Offline or live command: `MonitorSpaces.exe --restore`
- Clean remote shutdown: `MonitorSpaces.exe --exit`

Interactive recovery exposes recorded windows and moves managed ones to their monitor's current workspace so the normal correction path does not immediately hide them again.

Recovery files and logs are under `%LOCALAPPDATA%\IndependentDesktops` unless `INDEPENDENT_DESKTOPS_DATA_DIR` is set.

MonitorSpaces retains these names, the `IndependentDesktops.log` filename, and the existing Win32 recovery and single-instance identifiers so upgrades can find existing settings, recognize windows hidden by previous builds, and signal a running instance.
