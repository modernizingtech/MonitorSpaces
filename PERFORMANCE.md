# Performance

These measurements were taken on 2026-12-06 with Settings closed, using the self-contained Native AOT x64 release candidate before it was renumbered to 1.0.0.

## Environment

- Windows 11 build `10.0.26300`
- x64, 20 logical processors
- .NET SDK `10.0.404`; Native AOT compiler/runtime pack `10.0.15`
- 2 active physical monitors
- workspace indicator enabled but idle

## Results

| Metric | Native AOT result |
| --- | ---: |
| Native AOT executable | 4,976,640 bytes (4.75 MiB) |
| Startup to published ready state | 239.8 ms |
| Idle sample duration | 30.00 s |
| CPU time consumed during idle sample | 0.0156 s |
| Normalized idle CPU | 0.0026% |
| Working set | 20,369,408 bytes (19.43 MiB) |
| Private memory | 6,471,680 bytes (6.17 MiB) |
| Thread count | 6 |
| Handle count | 216 |
| Settings processes resident | 0 |

Compared with the earlier internal development build, the serviced runtime plus Overview state/control support increased the executable by 344,064 bytes, working set by 2,854,912 bytes, and private memory by 983,040 bytes. Thread and handle counts remained 6 and 216, while normalized idle CPU improved from 0.0130% to 0.0026%. No continuous work was introduced.

## Method

The exact versioned portable executable ran with the current user's completed tray-only settings. Startup time was measured from process launch until the matching process ID appeared in the atomically published Overview runtime-state file, after licensing, monitor discovery, hooks/hotkeys/tray setup, initial adoption, and state publication.

Idle CPU is the `TotalProcessorTime` delta divided by 30.00 seconds and 20 logical processors. Working set, private memory, threads, and handles were sampled at the end. No Settings process existed during the sample. Immediately before measurement, the exact executable completed a secondary-monitor workspace switch and restore with zero active-workspace change on the observer monitor. The engine then received its real `--exit` message, exited cleanly, and left neither runtime state nor a recovery journal.

## Why idle stays quiet

- one blocking `GetMessage` loop;
- `SetWinEventHook` and Windows display/power messages instead of polling;
- one initial `EnumWindows`; topology events inspect only already-managed visible windows once, with no recurring enumeration;
- one-shot topology debounce and one-shot indicator-dismiss timers;
- buffered normal logging and no background logger thread;
- disk writes only for lifecycle logs and safety-critical recovery state changes.

Window count affects event handling and transition work, not constant per-monitor polling. Switching cost is proportional only to windows in the selected monitor's outgoing/incoming workspaces.
