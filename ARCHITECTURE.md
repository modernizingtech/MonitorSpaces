# Architecture

## Projects

- `src/MonitorSpaces.Core` — platform-neutral monitor/workspace/window state, navigation, transition planning, focus bookkeeping, and recovery matching.
- `src/MonitorSpaces.Windows` — source-generated Win32 interop, monitor discovery, window enumeration/filtering, WinEvent hooks, visibility/focus, hotkeys, message host, and tray UI.
- `src/MonitorSpaces.App` — composition, lifecycle, single instance, durable recovery journal, logging, topology reconciliation, and command-line recovery/control.
- `src/MonitorSpaces.Settings` — separate Windows 11 settings/onboarding process. It is self-contained and exits completely when its window closes, so WPF is never loaded into the resident engine.
- `tests/MonitorSpaces.Core.Tests` — domain invariants plus Windows-boundary, event-correlation, monitor-identity, and durable-journal tests.

## Product UI boundary

The tray remains the always-available, low-cost control surface. It starts the separate `MonitorSpaces.Settings.exe` process for first run or on request. Settings persist through an AOT-safe source-generated JSON model shared with the engine; engine-affecting configuration is applied at the next engine start. Per-monitor workspace preferences use the same stable `MonitorId` values as the workspace model.

Overview is a direct, event-driven control surface rather than a second workspace engine. The resident process atomically publishes an authoritative `runtime-state.json` only when topology or active workspace changes. Settings observes that file with `FileSystemWatcher`, validates the owning process and executable path, and renders monitor cards from stable identities and current bounds. A workspace click sends one validated command through a current-user-only named pipe; the resident message loop revalidates the monitor/workspace and calls the existing switch path. There is no polling and no native mutation in Settings.

The Settings HWND is marked with a cross-process Win32 property and is rejected by the centralized window filter. Opening Overview and switching the monitor that contains Settings therefore cannot hide, reassign, or strand the product UI. A second Settings launch posts a registered page-navigation message to the existing process instead of leaving another WPF process resident.

The settings process uses Windows typography, dynamic light/dark resources, DWM rounded/system backdrop attributes, keyboard-focusable native controls, and named automation properties. It contains no workspace-management authority and cannot hide or restore application windows.

The optional switch confirmation is a non-activating, DPI-aware Win32 overlay owned by the resident process. It uses the target monitor's work area, never requests foreground activation, disappears from a one-shot message-loop timer, and does not introduce polling or a UI-framework dependency.

Packaged launches query Microsoft `StoreContext` before workspace management starts. The shared `ProductLicensePolicy` maps active full trial, purchased, and expired trial states; an expired trial opens Settings directly on License. Portable builds bypass this gate and intentionally have no custom license store. If the Store service is temporarily unavailable, launch is allowed and the failure is logged so transient infrastructure cannot lock a legitimate user out.

Distribution is detected through documented package identity. Unpackaged/standalone launches return before creating a `StoreContext`, enable the complete engine, and hide the License navigation/page and purchase controls. The same executable codebase retains the optional packaged Store path; there is no duplicate engine or standalone activation implementation.

## Dynamic monitor and workspace model

`WorkspaceEngine` stores monitors in `Dictionary<MonitorId, MonitorWorkspaceState>` and windows in `Dictionary<WindowId, ManagedWindowState>`. A monitor contains an active workspace number, workspace count, and last-focused HWND per workspace. There are no `Monitor1`/`Monitor2` fields, monitor array limits, or coordinate-based permanent keys.

`MonitorDiscovery` enumerates current `HMONITOR` values and uses `MONITORINFOEX` plus `EnumDisplayDevices` to derive a physical display device ID and device key. Coordinates are retained only for ordering and display metadata. Reconnects with the same identity recover the active selection when they occur during the same process lifetime.

Duplicate hardware IDs are disambiguated with the active display output name so two identical panels cannot collapse into one logical monitor. An incomplete callback result or a transient zero-monitor result is rejected rather than interpreted as every monitor disconnecting. Display events also reconcile the physical monitor of already-managed visible windows once; there is no recurring enumeration.

On removal, hidden windows associated with that monitor are restored first and assignments are conservatively migrated to the active workspace of the primary/first surviving monitor. With no fallback, assignments are discarded after restoration actions are emitted.

## Independence invariant

`PrepareSwitch(monitorId, targetWorkspace, foreground)` selects outgoing and incoming windows using an exact `window.MonitorId == monitorId` predicate. It emits an explicit, testable native-mutation plan:

1. child/owned-window hides before parent hides;
2. parent `ShowPreservingPlacement` actions before owned-window shows;
3. a focus action only if the outgoing foreground HWND belonged to the target monitor.

It never walks or emits operations for another monitor. Native code executes that exact mutation list. Immediately before each call, the runtime verifies the command monitor, current logical assignment/workspace, current physical `HMONITOR` (or managed owner chain), and a per-HWND instance token. A stale plan or reused handle is rejected without issuing a native mutation. This makes monitor independence both a domain property and an execution-time safety boundary.

### 2026-08-21 cross-monitor/snap failure analysis

The previous design had three compounding defects:

1. monitor scoping existed only when the transition list was created; the executor trusted a later-stale assignment and did not revalidate physical monitor membership;
2. every `EVENT_OBJECT_LOCATIONCHANGE`, including callbacks caused by this app's own calls, could be interpreted as a user monitor move and rewrite that assignment;
3. every normal show called `SetWindowPlacement`, which writes the window's show state and rectangles even though `ShowWindow(SW_HIDE)` never destroyed them. Windows 11 arranged/snap state is not represented by the saved logical model, so this could visibly re-layout a window.

The historical hardware log had two distinct monitor device IDs, but recorded Notepad in the target monitor's logical set. That confirms the wrong-membership state reached the switch boundary; the old log did not include per-HWND native commands, so it cannot reconstruct the final callback ordering. The new debug trace records every native mutation with HWND, reason, command monitor, physical monitor, result, and before/after placement.

## Event architecture

The resident thread blocks in `GetMessage`; it has no busy loop and no recurring enumeration timer.

```text
SetWinEventHook callback ──timestamped queue + PostMessage──> hidden top-level message window
                                              │
display/power messages ──one-shot debounce────┤
global hotkeys / tray callbacks───────────────┤
                                              ▼
                                  filter / update WorkspaceEngine
                                              │
                                              ▼
                                  durable recovery intent
                                              │
                                              ▼
                                    ShowWindow / focus action
```

Startup performs one `EnumWindows`. Normal tracking uses `SetWinEventHook` for create, destroy, show, hide, location, foreground, and move/size-end events. Native callbacks do no domain work; they enqueue the HWND, event type, thread, and WinEvent timestamp, then post to the message loop.

`NativeMutationTracker` correlates events generated during this app's show/hide/focus calls. Those callbacks—including indirect foreground changes—are not treated as user actions. Noisy `EVENT_OBJECT_LOCATIONCHANGE` is never sufficient to change monitor ownership. A visible window is reassigned after the user-level `EVENT_SYSTEM_MOVESIZEEND`; topology events separately reconcile already-managed visible HWNDs once.

Display, device, setting, and resume messages schedule a 500 ms one-shot timer to coalesce topology churn. It is killed after firing and is not an idle poll.

## Window lifecycle and filtering

Filtering is centralized in `WindowFilter`. It rejects non-root/child windows, this process, shell infrastructure classes, menus/tooltips, DWM-cloaked windows, unowned tool windows, invisible untracked windows, and untitled unowned helpers. With `--debug`, every exclusion records its reason.

New eligible windows join the active workspace of their detected monitor. An owned window inherits its managed owner's monitor/workspace. Owners are recursively considered before dialogs, which keeps modal chains together.

A move/size-end event for a visible, unowned managed window checks its current `HMONITOR`. Crossing monitors immediately reassigns it to the destination monitor's active workspace; no hide is issued for that move. Existing owner relationships are refreshed as windows evolve, and dialogs continue to inherit the owner's monitor/workspace.

## Visibility and focus

`WindowVisibilityService` is the replaceable visibility boundary. The current implementation captures `WINDOWPLACEMENT`, journals recovery intent, attaches a recovery property to the HWND, and then calls documented `ShowWindow` commands. Hidden state is committed to the domain only after visibility verification succeeds.

Normal and crash-recovery shows use `ShowWindow(SW_SHOWNA)`, which exposes the HWND in its current size, position, and state without activation. `SetWindowPlacement` and `SetWindowPos` are not present in the resident application. This preserves native minimized/maximized and Windows 11 arranged/snap state instead of reconstructing geometry from an incomplete model.

The engine never infers “hidden by us” from `IsWindowVisible == false`. External hides remain external. If another application re-shows an inactive window, the stale claim is removed and a new journal entry is written before any corrective hide.

Foreground WinEvents update the last-focused window for its workspace. A switch attempts to focus the remembered non-minimized target only when it hid the actual foreground window on that same monitor. If another monitor owns foreground focus, no focus command is planned. Failed focus is harmless and is not retried in a loop.

## Interop and Native AOT

The small documented API surface is declared with .NET source-generated `LibraryImport` and `UnmanagedCallersOnly` callbacks. This gives CsWin32-like generated stubs without a runtime dependency and keeps callback signatures explicit for Native AOT. CsWin32 was not added as a package because the application uses a compact, audited set of structs and calls and the direct source-generated declarations produced a smaller dependency surface.

JSON recovery, settings, and runtime-state serialization use `JsonSerializerContext`; no runtime reflection or dynamic code generation is required in the resident engine. The settings UI is published self-contained but intentionally not Native AOT because WPF remains isolated and is absent whenever Settings is closed. The resident Native AOT publish completes without trim or AOT warnings. Version 1.0.0 is built with SDK 10.0.404/runtime 10.0.15 so the self-contained payload contains the serviced Native AOT runtime rather than the vulnerable 10.0.10 compiler/runtime pack.

## Why not Windows virtual desktops

Windows 11's supported virtual-desktop behavior is global across monitors. MonitorSpaces therefore owns only a logical mapping and window visibility; it does not call undocumented virtual-desktop COM interfaces, alter Explorer's desktop state, or pretend native desktops are per-monitor.
