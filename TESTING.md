# Testing

## 2026-12-06 version 1.0.0 UI/control release verification

The public 1.0.0 version-only rebuild passed all 55 tests. The exact ZIP and unpacked MSIX engine and Settings binaries matched the publish output and passed smoke tests; their embedded versions and the MSIX manifest were verified. No hardware retest or MSIX installation was performed for the renumbering.

- Release solution build: passed, 0 warnings, 0 errors.
- Formatting verification: passed; 0 of 74 files changed.
- Automated tests: 55 passed, 0 failed, 0 skipped.
- Added source-generated runtime-state round-trip/schema coverage and strict workspace-control protocol coverage, including Unicode monitor identities and malformed/out-of-range rejection.
- Live event-driven Overview control test on two connected physical monitors: secondary display switched from workspace 1 to 2 and back; the primary display received no active-workspace change; Settings remained alive throughout.
- Exact versioned Native AOT engine `--smoke-test`: exit 0; no runtime state or recovery journal remained.
- Exact self-contained Settings `--smoke-test`: exit 0 and no process remained.
- Patched Native AOT publish: SDK 10.0.404/runtime 10.0.15, with no compiler, trim, AOT, or vulnerability warnings.
- Signed local MSIX creation, expected-signer validation, and MakeAppx unpack validation: passed.
- Clean resident `--exit`: process exited, `runtime-state.json` removed, and no `recovery.json` remained.
- Production assets were regenerated and inspected at 16, 32, and 256 pixels.
- Standalone Settings smoke asserts that unpackaged builds collapse both the License navigation entry and License page, including when launched with `--page License`; the exact ZIP payload passed.
- Standalone ZIP inspection verifies the engine, Settings companion, quick-start README, .NET redistribution license, third-party notices, and absence of PDB files.

Computer Use was intentionally unavailable for this pass. Light/dark visual appearance, keyboard focus traversal, live clickable Overview interaction, tray click/menu presentation, and common DPI scaling remain explicit manual checks; they are not claimed as executed.

## 2026-10-30 final productization verification

- Release solution build: passed, 0 warnings, 0 errors.
- Formatting verification: passed.
- Automated tests: 46 passed, 0 failed, 0 skipped.
- Native AOT `win-x64` publish: passed with no compiler, trim, or AOT warnings.
- Self-contained Settings single-file publish: passed.
- Signed local MSIX creation, signature verification, and MakeAppx unpack validation: passed.
- Exact published Native AOT engine `--smoke-test`: exit 0.
- Exact published Settings `--smoke-test --page License`: exit 0 and the process fully terminated.
- Engine from the unpacked final MSIX: exit 0 in isolated smoke mode.
- Clean smoke shutdowns left no Settings process and no recovery journal.

The final workspace-indicator host ran across two connected monitors at 144 DPI and 96 DPI. Both passed: target `HMONITOR` matched, foreground was unchanged, the indicator was excluded by the real window filter, remained visible until its one-shot timer, and was hidden afterward. Evidence is in `artifacts\indicator-validation\indicator-result-final.json`.

Existing real Windows 11 two-monitor acceptance remains authoritative because later productization changes do not alter workspace planning or visibility execution. Executed scenarios include bidirectional target/observer isolation, exact snapped-window preservation, repeated away/back cycles, new-window assignment, real foreground transitions, hidden-window destruction/stale-HWND cleanup, a 24-operation alternating-switch stress run, clean shutdown/recovery cleanup, Explorer restart/tray recovery, and isolated `--restore`. Primary evidence is in `artifacts\hardware-validation-final\hardware-isolation-result.json` and `artifacts\hardware-acceptance-continuation-final7\hardware-acceptance-result.json`.

## Historical 2026-10-25 release-readiness revalidation

- Release build and automated tests: 27 passed, 0 failed, 0 skipped.
- Formatting verification: passed.
- Native AOT and self-contained single-file `win-x64` publishes: passed with no build, trim, or AOT warnings.
- The refreshed Native AOT executable launched in isolated offline `--restore` mode and exited 0.
- SHA-256 manifests were refreshed and verified for both published executables.
- No physical multi-monitor test was performed during this review. The hardware matrix below remains the user acceptance gate.

## Historical 2026-10-29 product-UI verification

- Full Release build: succeeded with 0 warnings and 0 errors.
- Automated tests: 40 passed, 0 failed, 0 skipped.
- Formatting verification: passed.
- Added coverage for source-generated settings persistence, explicit-null/corrupt-settings safety, normalization, and editable hotkey parsing.
- Native AOT resident engine and self-contained Settings publish: passed.
- Native AOT `--smoke-test`: exited 0 without opening onboarding.
- The settings executable has a bounded `--smoke-test` path that creates, renders, and cleanly closes the real WPF window using an isolated settings file.
- No physical multi-monitor validation was performed for this UI pass.

## Automated results

Final verified command:

```powershell
dotnet build .\MonitorSpaces.sln --configuration Release --no-restore
dotnet test .\tests\MonitorSpaces.Core.Tests\MonitorSpaces.Core.Tests.csproj `
  --configuration Release --no-build --no-restore
```

Current result on 2026-12-06:

- Build: succeeded, 0 warnings, 0 errors
- Tests: 55 passed, 0 failed, 0 skipped
- Whitespace formatting verification: passed

The suite covers:

- exact visibility actions for one monitor with B/C receiving none;
- the reported A/B/C regression with distinct B/C placement, snap/show state, visibility, focus, and assignments receiving no commands;
- an explicit full switch command set (`Hide`, `ShowPreservingPlacement`, optional `Focus`) consumed by the runtime;
- 3-monitor and 16-monitor simultaneous models;
- duplicate hardware IDs being disambiguated instead of collapsing monitors;
- app-generated show/hide/location/focus WinEvent correlation, including tick-count wraparound and indirect foreground events;
- nonnumeric/noncontiguous monitor identities;
- new-window assignment to the detected monitor's active workspace;
- owner/dialog monitor and workspace inheritance;
- child-before-parent hide and parent-before-child show ordering;
- empty workspace switching;
- cross-monitor reassignment to the destination active workspace;
- moving a window between workspaces;
- destroyed-window and focus bookkeeping;
- last-focused restoration;
- failed-hide state;
- external re-show correction;
- restore-only-when-hidden-by-us behavior;
- add/remove monitor migration and restoration;
- partial-transition reconciliation and durable removal failure rollback;
- existing owned-window relationship changes;
- arbitrary workspace-count navigation;
- recovery matching that rejects dead HWNDs and HWND/PID reuse.

## Native and release verification performed

- Release build and self-contained single-file x64 publish: passed.
- Native AOT compilation and link: passed with no compiler, trim, or AOT warnings.
- The exact final 4,632,576-byte Native AOT executable launched and completed startup/shutdown smoke.
- Final Native AOT startup enumerated two active physical displays and 11 eligible windows during performance validation.
- A resident Native AOT run used debug logging, remained idle, and exited through its own `--exit` message.
- Message-based `--exit` performed a clean shutdown and left no recovery file.
- Offline `--restore` on an empty journal returned successfully.
- Debug filtering recorded concrete exclusion reasons for shell, cloaked, child/helper, invisible, untitled, and self-owned windows.

The real global-hotkey isolation harness did execute successfully in the validated engine pass. It captured before/after native state in both monitor directions and preserved a snapped Notepad window exactly. The broader docking/cable/game/elevation matrix below remains manual and is not claimed as completed.

## Primary two-monitor acceptance

1. Launch the AOT executable.
2. Put Chrome on monitor 1, workspace 1.
3. Put Windows Terminal on monitor 2, workspace 1.
4. Put the cursor on monitor 1 and press `Ctrl+Alt+Right`.
5. Verify Chrome disappears and Terminal does not flicker, hide, restore, move, or lose state.
6. Open Notepad on monitor 1; it should join monitor 1 workspace 2.
7. Press `Ctrl+Alt+Left` over monitor 1. Chrome should return with its prior placement/state and Notepad should disappear.
8. Switch monitor 2 independently and verify monitor 1 is unchanged.
9. Test minimized and maximized windows, a file dialog, Explorer, Chromium, Terminal, Office, and multiple windows from one process.
10. Exit from the tray and verify every app-hidden window returns.

Use `--debug` and inspect `%LOCALAPPDATA%\IndependentDesktops\IndependentDesktops.log` while testing.

For a repeatable state-fingerprint run, `tools\Validate-HardwareIsolation.ps1` launches the release binary and a disposable Notepad observer, records exact HWND placement/state, exercises both monitor directions, and cleans up through `--exit`. It deliberately requires interactive-session permission because it sends the real global hotkeys.

## Topology and lifecycle matrix

- Connect a second/third monitor while running; confirm dynamic tray entries and workspace 1 default.
- Disconnect a monitor while it owns hidden windows; confirm they are exposed/migrated.
- Reconnect the same monitor; confirm its in-process active selection returns when the device identity is stable.
- Dock/undock and perform HDMI/DisplayPort reconnects.
- Change resolution, DPI scaling, orientation, monitor order, and primary display.
- Sleep/resume and restart Explorer; confirm topology refresh and tray re-add.
- Drag a visible window across monitors; it must stay visible and join the destination active workspace.
- Close a hidden window; confirm no stale restore occurs.
- Try an elevated app from the unelevated utility; it should remain safely visible if Windows denies control.
- Exercise exclusive-fullscreen games separately; conservative non-management is acceptable.

## Recovery drills

Use disposable test windows, not important unsaved work:

1. Hide a test window by switching its monitor.
2. Confirm `recovery.json` contains its HWND/PID/placement.
3. Terminate the utility abnormally.
4. Relaunch; the test window should be exposed before normal adoption.
5. Repeat and run `MonitorSpaces.exe --restore` instead.
6. Confirm a clean tray exit removes `recovery.json` only after all restores succeed.
7. Verify a destroyed HWND or deliberately mismatched PID is not shown by recovery.
