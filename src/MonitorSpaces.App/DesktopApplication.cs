using System.Diagnostics;
using System.Text;
using MonitorSpaces.Core;
using MonitorSpaces.Windows;

namespace MonitorSpaces.App;

internal sealed class DesktopApplication : IWin32MessageHandler, IDisposable
{
    private readonly IDesktopLogger _logger;
    private readonly RecoveryJournal _journal;
    private readonly MonitorSpacesSettings _settings;
    private readonly WorkspaceEngine _engine;
    private readonly MonitorDiscovery _monitorDiscovery;
    private readonly WindowFilter _windowFilter;
    private readonly WindowVisibilityService _visibility = new();
    private readonly WindowIdentityService _windowIdentities = new();
    private readonly NativeMutationTracker _nativeMutations = new();
    private readonly Dictionary<MonitorId, int> _rememberedActiveWorkspaces = [];
    private readonly Win32MessageHost _messageHost;
    private readonly WindowEventHook _windowEvents;
    private readonly GlobalHotkeys _hotkeys;
    private readonly TrayIcon _tray;
    private readonly SettingsLauncher _settingsLauncher;
    private readonly WorkspaceControlServer _controlServer;
    private readonly WorkspaceIndicatorWindow? _workspaceIndicator;
    private int _shutdownState;
    private int _emptyTopologyRefreshes;
    private readonly bool _initialized;

    public DesktopApplication(
        IDesktopLogger logger,
        RecoveryJournal journal,
        MonitorSpacesSettings settings,
        bool launchProductUi = true)
    {
        _logger = logger;
        _journal = journal;
        _settings = settings;
        _settings.Normalize();
        _engine = new(_settings.WorkspaceCount);
        _monitorDiscovery = new(logger);
        _windowFilter = new(logger);
        var prior = journal.TryLoad();
        var carryForward = RecoveryRestorer.Restore(prior, _visibility, logger);
        journal.BeginSession(carryForward);

        _messageHost = new(this);
        _controlServer = new(_messageHost.WindowHandle, logger);
        _settingsLauncher = new(logger, _controlServer.PipeName);
        if (_settings.ShowWorkspaceIndicator)
        {
            try
            {
                _workspaceIndicator = new(_messageHost.WindowHandle);
            }
            catch (Exception exception)
            {
                _logger.Warning($"Workspace indicator is unavailable: {exception.Message}");
            }
        }

        RefreshMonitorTopology();

        // Install hooks before the initial enumeration. Events arriving during
        // enumeration queue on this same message loop and are idempotent.
        _windowEvents = new(_messageHost.WindowHandle, logger);
        _hotkeys = new(_messageHost.WindowHandle, _settings, logger);
        _tray = new(
            _messageHost.WindowHandle,
            () => _engine.Monitors,
            SwitchWorkspace,
            RestoreAllHiddenInteractively,
            ShowDiagnostics,
            () => _settingsLauncher.TryOpen(initialPage: "Overview"),
            () => _settingsLauncher.TryOpen(initialPage: "General"),
            () => _messageHost.RequestExit(),
            (monitorId, workspace) => _settings.GetWorkspaceName(monitorId, workspace),
            GetTrayMonitorLabel,
            logger);

        foreach (var window in WindowEnumerator.EnumerateTopLevelWindows())
        {
            TrackCandidate(window);
        }

        _initialized = true;
        PublishRuntimeState();
        _logger.Info($"MonitorSpaces started. Managed windows={_engine.Windows.Count}; hidden={_engine.HiddenWindowCount}.");
        if (launchProductUi && !_settings.FirstRunCompleted)
        {
            _settingsLauncher.TryOpen(onboarding: true);
        }
        else if (launchProductUi && _settings.OpenSettingsOnLaunch)
        {
            _settingsLauncher.TryOpen();
        }
    }

    public int Run()
    {
        try
        {
            return _messageHost.RunMessageLoop();
        }
        finally
        {
            Shutdown();
        }
    }

    public bool TryHandleMessage(nint window, uint message, nuint wParam, nint lParam, out nint result)
    {
        result = 0;
        if (!_initialized)
        {
            return false;
        }

        try
        {
            if (message == DesktopMessages.WindowEvent)
            {
                if (_windowEvents.TryDequeue(out var windowEvent))
                {
                    HandleWindowEvent(windowEvent);
                }

                return true;
            }

            if (message == DesktopMessages.Hotkey)
            {
                if (_hotkeys.TryResolve(wParam, out var action))
                {
                    HandleHotkey(action);
                }

                return true;
            }

            if (message == DesktopMessages.TrayCallback)
            {
                _tray.HandleCallback(lParam);
                return true;
            }

            if (message == DesktopMessages.RestoreRequested)
            {
                RestoreAllHiddenInteractively();
                return true;
            }

            if (message == DesktopMessages.ExitRequested)
            {
                _messageHost.RequestExit();
                return true;
            }

            if (message == DesktopMessages.OpenSettingsRequested)
            {
                _settingsLauncher.TryOpen();
                return true;
            }

            if (message == DesktopMessages.ControlCommand)
            {
                while (_controlServer.TryDequeue(out var command))
                {
                    var monitorId = new MonitorId(command.MonitorId);
                    var monitor = _engine.FindMonitor(monitorId);
                    if (monitor is null || command.Workspace > monitor.WorkspaceCount)
                    {
                        _logger.Warning(
                            $"Rejected Settings workspace switch for unavailable monitor/workspace: " +
                            $"{command.MonitorId} / {command.Workspace}.");
                        continue;
                    }

                    SwitchWorkspace(monitorId, command.Workspace);
                }

                return true;
            }

            if (_tray.TaskbarCreatedMessage != 0 && message == _tray.TaskbarCreatedMessage)
            {
                _logger.Info("Explorer taskbar restarted; restoring notification icon.");
                _tray.RestoreAfterTaskbarRestart();
                return true;
            }

            if (message is DesktopMessages.DisplayChange or DesktopMessages.DeviceChange or DesktopMessages.SettingChange ||
                (message == DesktopMessages.PowerBroadcast && unchecked((uint)wParam) == DesktopMessages.AutomaticResume))
            {
                NativeWindowApi.DebounceTopologyRefresh(_messageHost.WindowHandle);
                return false;
            }

            if (message == DesktopMessages.Timer && wParam == DesktopMessages.TopologyTimerId)
            {
                NativeWindowApi.CancelTopologyRefresh(_messageHost.WindowHandle);
                RefreshMonitorTopology();
                return true;
            }

            if (message == DesktopMessages.Timer && wParam == DesktopMessages.WorkspaceIndicatorTimerId)
            {
                _workspaceIndicator?.Hide();
                return true;
            }
        }
        catch (Exception exception)
        {
            _logger.Error($"Message 0x{message:X} failed safely.", exception);
        }

        return false;
    }

    public void EmergencyRestore() => Shutdown();

    public void Dispose()
    {
        Shutdown();
        _tray.Dispose();
        _hotkeys.Dispose();
        _windowEvents.Dispose();
        _workspaceIndicator?.Dispose();
        _controlServer.Dispose();
        _messageHost.Dispose();
    }

    private void RefreshMonitorTopology()
    {
        var previous = _engine.Monitors.ToDictionary(monitor => monitor.Id);
        var discovered = _monitorDiscovery.Refresh();
        if (discovered.Count == 0)
        {
            _emptyTopologyRefreshes++;
            if (previous.Count == 0)
            {
                throw new InvalidOperationException("Windows reported no active monitors during startup.");
            }

            // A transient empty result is possible while docking/resume changes
            // are still settling. Retaining the old topology is safer than
            // restoring/reassigning every managed window on bad evidence.
            _logger.Warning($"Ignored empty monitor topology refresh attempt {_emptyTopologyRefreshes}; retaining previous assignments.");
            NativeWindowApi.DebounceTopologyRefresh(_messageHost.WindowHandle, 1_000);
            return;
        }

        _emptyTopologyRefreshes = 0;
        var discoveredIds = discovered.Select(monitor => monitor.Id).ToHashSet();

        foreach (var monitor in discovered)
        {
            var remembered = _rememberedActiveWorkspaces.GetValueOrDefault(monitor.Id, 1);
            _engine.AddOrUpdateMonitor(
                monitor.Id,
                monitor.DisplayName,
                monitor.IsPrimary,
                workspaceCount: _settings.WorkspaceCount,
                activeWorkspace: _engine.FindMonitor(monitor.Id) is null ? remembered : null);
        }

        var fallback = discovered.FirstOrDefault(monitor => monitor.IsPrimary) ?? discovered[0];
        foreach (var removed in previous.Values.Where(monitor => !discoveredIds.Contains(monitor.Id)))
        {
            _rememberedActiveWorkspaces[removed.Id] = removed.ActiveWorkspace;
            _logger.Warning($"Monitor disconnected: {removed.Id}. Restoring and migrating its windows.");
            var operations = _engine.RemoveMonitor(removed.Id, fallback?.Id);
            ExecuteOperations(operations, reason: "monitor-disconnect");
        }

        if (previous.Count != 0)
        {
            // Topology changes can move windows without a user MOVESIZEEND (for
            // example docking or changing the primary display). Reconcile only
            // already-managed visible HWNDs once in response to the display
            // event; this is not a polling enumeration.
            foreach (var managed in _engine.Windows
                         .Where(candidate => candidate.IsKnownVisible && !candidate.HiddenByUs)
                         .ToArray())
            {
                TrackCandidate(managed.Id.ToIntPtr(), allowMonitorReassignment: true);
            }
        }

        PublishRuntimeState();
    }

    private void HandleWindowEvent(NativeWindowEvent windowEvent)
    {
        var eventType = windowEvent.EventType;
        var nativeWindow = windowEvent.Window;
        var id = WindowId.FromIntPtr(nativeWindow);
        if (_nativeMutations.IsSelfGenerated(windowEvent))
        {
            _logger.Debug($"Ignored self-generated WinEvent 0x{eventType:X} for {id} at tick {windowEvent.EventTime}.");
            return;
        }

        switch (eventType)
        {
            case DesktopMessages.EventWindowDestroy:
                if (_engine.DestroyWindow(id))
                {
                    TryRemoveRecoveryEntry(id);
                    _logger.Debug($"Destroyed managed window {id}.");
                }

                _windowIdentities.Forget(id);

                break;

            case DesktopMessages.EventWindowHide:
                _engine.ObserveExternalVisibility(id, isVisible: false);
                break;

            case DesktopMessages.EventWindowShow:
                var beforeShow = _engine.FindWindow(id);
                if (beforeShow?.HiddenByUs == true)
                {
                    // An external show invalidates our old recovery claim. If the
                    // workspace is inactive, TrackCandidate creates a fresh entry.
                    TryRemoveRecoveryEntry(id);
                    _engine.ObserveExternalVisibility(id, isVisible: true);
                }

                TrackCandidate(nativeWindow, allowMonitorReassignment: false);
                break;

            case DesktopMessages.EventForeground:
                TrackCandidate(nativeWindow, allowMonitorReassignment: false);
                _engine.RecordForeground(id);
                break;

            case DesktopMessages.EventWindowCreate:
                TrackCandidate(nativeWindow, allowMonitorReassignment: false);
                break;

            case DesktopMessages.EventWindowLocationChange:
                // LOCATIONCHANGE is also raised by ShowWindow, placement/state
                // changes, DPI changes, and application layout. It is not proof
                // of a user crossing monitors. MOVESIZEEND is the reassignment
                // signal; ignoring this noisy event prevents recursive side effects.
                break;

            case DesktopMessages.EventMoveSizeEnd:
                TrackCandidate(nativeWindow, allowMonitorReassignment: true);
                break;
        }
    }

    private void TrackCandidate(nint nativeWindow, bool allowMonitorReassignment = false, int ownerDepth = 0)
    {
        var id = WindowId.FromIntPtr(nativeWindow);
        var existing = _engine.FindWindow(id);
        if (existing is not null && !_windowIdentities.Matches(id))
        {
            // The numeric HWND was destroyed/reused or its ownership changed.
            // Discard stale logical state before evaluating the new instance.
            _engine.DestroyWindow(id);
            TryRemoveRecoveryEntry(id);
            _windowIdentities.Forget(id);
            existing = null;
            _logger.Warning($"Discarded stale identity for reused window handle {id}.");
        }

        if (existing is not null)
        {
            var existingOwner = NativeWindowApi.GetOwner(id);
            if (existingOwner is { } existingOwnerId &&
                _engine.FindWindow(existingOwnerId) is null &&
                ownerDepth < 8)
            {
                TrackCandidate(existingOwnerId.ToIntPtr(), allowMonitorReassignment: false, ownerDepth + 1);
            }

            existing = _engine.TrackWindow(
                id,
                existing.MonitorId,
                existingOwner,
                NativeWindowApi.IsVisible(id));
            if (NativeWindowApi.IsVisible(id))
            {
                if (_windowFilter.IsLikelyBorderlessFullscreen(nativeWindow))
                {
                    _engine.DestroyWindow(id);
                    TryRemoveRecoveryEntry(id);
                    _windowIdentities.Forget(id);
                    _logger.Info($"Stopped managing borderless fullscreen window {id}.");
                    return;
                }

                if (existing.HiddenByUs)
                {
                    TryRemoveRecoveryEntry(id);
                    _engine.ObserveExternalVisibility(id, isVisible: true);
                }

                var detected = allowMonitorReassignment
                    ? _monitorDiscovery.GetForWindow(nativeWindow)
                    : null;
                if (existing.OwnerId is null &&
                    detected is not null &&
                    _engine.FindMonitor(detected.Id) is not null &&
                    detected.Id != existing.MonitorId)
                {
                    var operation = _engine.MoveWindowToMonitor(id, detected.Id);
                    if (operation is not null)
                    {
                        ExecuteOperation(operation);
                    }

                    _logger.Info($"Window {id} moved to {detected.Id} workspace {_engine.FindWindow(id)?.WorkspaceNumber}.");
                }
            }

            var correction = _engine.PrepareVisibilityCorrection(id);
            if (correction is not null)
            {
                ExecuteOperation(correction);
            }

            return;
        }

        var owner = NativeWindowApi.GetOwner(id);
        if (owner is { } ownerId && _engine.FindWindow(ownerId) is null && ownerDepth < 8)
        {
            TrackCandidate(ownerId.ToIntPtr(), allowMonitorReassignment: false, ownerDepth + 1);
        }

        var ownerIsManaged = owner is { } managedOwner && _engine.FindWindow(managedOwner) is not null;
        var filter = _windowFilter.Evaluate(nativeWindow, ownerIsManaged);
        if (!filter.IsEligible)
        {
            return;
        }

        var monitor = _monitorDiscovery.GetForWindow(nativeWindow);
        if (monitor is null || _engine.FindMonitor(monitor.Id) is null)
        {
            _logger.Warning($"Eligible window {id} could not be mapped to an active monitor; leaving it unmanaged.");
            return;
        }

        if (!_windowIdentities.TryRegister(id, out var identity))
        {
            _logger.Warning($"Eligible window {id} could not be identity-tagged (likely protected/elevated); leaving it unmanaged.");
            return;
        }

        var tracked = _engine.TrackWindow(id, monitor.Id, owner, isVisible: true);
        _logger.Debug($"Tracking {id} pid={identity.ProcessId} tid={identity.ThreadId} monitor={tracked.MonitorId} workspace={tracked.WorkspaceNumber} title='{filter.Title}'.");
        var initialCorrection = _engine.PrepareVisibilityCorrection(id);
        if (initialCorrection is not null)
        {
            ExecuteOperation(initialCorrection);
        }
    }

    private void HandleHotkey(HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.PreviousWorkspace:
                SwitchWorkspaceUnderCursor(delta: -1);
                break;
            case HotkeyAction.NextWorkspace:
                SwitchWorkspaceUnderCursor(delta: 1);
                break;
            case HotkeyAction.Workspace1:
                SwitchWorkspaceUnderCursor(target: 1);
                break;
            case HotkeyAction.Workspace2:
                SwitchWorkspaceUnderCursor(target: 2);
                break;
            case HotkeyAction.Workspace3:
                SwitchWorkspaceUnderCursor(target: 3);
                break;
            case HotkeyAction.Workspace4:
                SwitchWorkspaceUnderCursor(target: 4);
                break;
            case HotkeyAction.MoveWindowPrevious:
                MoveForegroundWindow(delta: -1);
                break;
            case HotkeyAction.MoveWindowNext:
                MoveForegroundWindow(delta: 1);
                break;
        }
    }

    private void SwitchWorkspaceUnderCursor(int? target = null, int delta = 0)
    {
        var monitor = _monitorDiscovery.GetUnderCursor();
        if (monitor is null)
        {
            return;
        }

        var workspace = target ?? _engine.GetNavigationTarget(monitor.Id, delta);
        SwitchWorkspace(monitor.Id, workspace);
    }

    private void SwitchWorkspace(MonitorId monitorId, int workspace)
    {
        var foreground = NativeWindowApi.GetForegroundWindow();
        var transition = _engine.PrepareSwitch(monitorId, workspace, foreground);
        if (transition.PreviousWorkspace == transition.TargetWorkspace)
        {
            ExecuteOperations(
                _engine.PrepareReconciliation(monitorId),
                reason: "workspace-reconciliation",
                requiredMonitor: monitorId);
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        ExecuteTransition(transition);

        stopwatch.Stop();
        _logger.Info($"Switched {monitorId} from workspace {transition.PreviousWorkspace} to {workspace} in {stopwatch.Elapsed.TotalMilliseconds:F1} ms; actions={transition.Mutations.Count}.");
        var physicalMonitor = _monitorDiscovery.Current.FirstOrDefault(candidate => candidate.Id == monitorId);
        if (physicalMonitor is not null)
        {
            _workspaceIndicator?.Show(
                physicalMonitor,
                _settings.GetWorkspaceName(monitorId, workspace),
                workspace);
        }

        PublishRuntimeState();
    }

    private void MoveForegroundWindow(int delta)
    {
        var foreground = NativeWindowApi.GetForegroundWindow();
        if (foreground is null)
        {
            return;
        }

        TrackCandidate(foreground.Value.ToIntPtr(), allowMonitorReassignment: false);
        var window = _engine.FindWindow(foreground.Value);
        if (window is null)
        {
            return;
        }

        var target = _engine.GetNavigationTarget(window.MonitorId, delta);
        var operation = _engine.MoveWindowToWorkspace(window.Id, target);
        if (operation is not null)
        {
            ExecuteOperation(operation, reason: "move-window-workspace");
        }

        if (operation?.Kind == VisibilityOperationKind.Hide)
        {
            var monitor = _engine.FindMonitor(window.MonitorId);
            var fallback = _engine.Windows.FirstOrDefault(candidate =>
                candidate.MonitorId == window.MonitorId &&
                candidate.WorkspaceNumber == monitor?.ActiveWorkspace &&
                !candidate.HiddenByUs &&
                candidate.Id != window.Id);
            if (fallback is not null)
            {
                TryFocusManaged(fallback.Id, window.MonitorId, "move-window-workspace");
            }
        }

        _logger.Info($"Moved window {window.Id} on {window.MonitorId} to workspace {target}.");
    }

    private void ExecuteTransition(WorkspaceTransition transition)
    {
        foreach (var mutation in transition.Mutations)
        {
            try
            {
                if (mutation.Kind == WorkspaceMutationKind.Focus)
                {
                    TryFocusManaged(mutation.WindowId, transition.MonitorId, "workspace-switch");
                    continue;
                }

                var operation = new VisibilityOperation(
                    mutation.WindowId,
                    mutation.Kind == WorkspaceMutationKind.Hide
                        ? VisibilityOperationKind.Hide
                        : VisibilityOperationKind.Show,
                    mutation.MonitorId,
                    mutation.WorkspaceNumber);
                ExecuteOperation(operation, transition.MonitorId, "workspace-switch");
            }
            catch (Exception exception)
            {
                // Continue with unrelated HWNDs in the same target-monitor plan.
                // Every successful hide is already journaled, so a single bad
                // application cannot strand the rest or invalidate recovery.
                _logger.Error($"Native mutation {mutation.Kind} failed safely for {mutation.WindowId}.", exception);
            }
        }
    }

    private void ExecuteOperations(
        IEnumerable<VisibilityOperation> operations,
        string reason,
        MonitorId? requiredMonitor = null)
    {
        foreach (var operation in operations)
        {
            try
            {
                ExecuteOperation(operation, requiredMonitor, reason);
            }
            catch (Exception exception)
            {
                // Recovery and shutdown must continue past one hostile, hung, or
                // disappearing HWND so every other journaled window is exposed.
                _logger.Error(
                    $"Native operation {operation.Kind} failed safely for {operation.WindowId} during {reason}.",
                    exception);
            }
        }
    }

    private void ExecuteOperation(
        VisibilityOperation operation,
        MonitorId? requiredMonitor = null,
        string reason = "unspecified")
    {
        var current = _engine.FindWindow(operation.WindowId);
        if (!NativeWindowApi.IsWindow(operation.WindowId) || !_windowIdentities.Matches(operation.WindowId))
        {
            _engine.DestroyWindow(operation.WindowId);
            TryRemoveRecoveryEntry(operation.WindowId);
            _windowIdentities.Forget(operation.WindowId);
            return;
        }

        if (requiredMonitor is { } isolationMonitor &&
            (operation.MonitorId != isolationMonitor ||
             current is null ||
             current.MonitorId != isolationMonitor ||
             current.WorkspaceNumber != operation.WorkspaceNumber))
        {
            _logger.Error(
                $"ISOLATION BLOCK: rejected {operation.Kind} for {operation.WindowId}; " +
                $"switch={isolationMonitor}, command={operation.MonitorId}/{operation.WorkspaceNumber}, " +
                $"assignment={current?.MonitorId}/{current?.WorkspaceNumber}.");
            return;
        }

        if (requiredMonitor is null && current is not null &&
            (current.MonitorId != operation.MonitorId ||
             current.WorkspaceNumber != operation.WorkspaceNumber))
        {
            _logger.Warning(
                $"Rejected stale {operation.Kind} for {operation.WindowId}; " +
                $"command={operation.MonitorId}/{operation.WorkspaceNumber}, " +
                $"assignment={current.MonitorId}/{current.WorkspaceNumber}.");
            return;
        }

        if (requiredMonitor is { } physicalMonitor)
        {
            var actual = _monitorDiscovery.GetForWindow(operation.WindowId.ToIntPtr());
            if ((actual is null || actual.Id != physicalMonitor) &&
                (current is null || !HasOwnedRootOnMonitor(current, physicalMonitor)))
            {
                _logger.Error(
                    $"ISOLATION BLOCK: rejected {operation.Kind} for {operation.WindowId}; " +
                    $"physical monitor={actual?.Id.ToString() ?? "unknown"}, switch={physicalMonitor}. " +
                    "No native mutation was issued.");
                return;
            }
        }

        if (operation.Kind == VisibilityOperationKind.Hide)
        {
            if (current is null)
            {
                return;
            }

            if (!NativeWindowApi.IsVisible(operation.WindowId))
            {
                _engine.ObserveExternalVisibility(operation.WindowId, isVisible: false);
                return;
            }

            if (!_visibility.TryCapture(operation.WindowId, out var placement))
            {
                _logger.Warning($"Could not capture placement for {operation.WindowId}; refusing to hide it.");
                return;
            }

            var processId = _windowIdentities.Find(operation.WindowId)?.ProcessId ?? 0;
            if (processId == 0)
            {
                _logger.Warning($"Could not identify owner process for {operation.WindowId}; refusing to hide it.");
                return;
            }

            var entry = new RecoveryWindowEntry(
                operation.WindowId,
                processId,
                current.MonitorId,
                current.WorkspaceNumber,
                DateTimeOffset.UtcNow,
                placement);
            if (!_journal.TryAddBeforeHide(entry, out var journalError))
            {
                _logger.Warning($"Could not durably journal {operation.WindowId}; refusing to hide it: {journalError}");
                return;
            }

            if (!_visibility.TryMarkForRecovery(operation.WindowId))
            {
                TryRemoveRecoveryEntry(operation.WindowId);
                _logger.Warning($"Could not attach a recovery marker to {operation.WindowId}; refusing to hide it.");
                return;
            }

            var hidden = RunNativeMutation(
                operation,
                NativeMutationEffects.Visibility |
                NativeMutationEffects.Placement |
                NativeMutationEffects.IndirectFocus,
                () => _windowIdentities.Matches(operation.WindowId) &&
                      _visibility.TryHide(operation.WindowId),
                reason);
            _engine.RecordVisibilityResult(operation.WindowId, operation.Kind, hidden);
            if (!hidden)
            {
                TryRemoveRecoveryEntry(operation.WindowId);
                _logger.Warning($"ShowWindow could not hide {operation.WindowId}; it may be elevated or protected. No retry loop will run.");
            }

            return;
        }

        var recovery = _journal.Find(operation.WindowId);
        if (recovery is not null && recovery.ProcessId != NativeWindowApi.GetProcessId(operation.WindowId))
        {
            // HWND was reused. Never show the unrelated replacement.
            _engine.DestroyWindow(operation.WindowId);
            TryRemoveRecoveryEntry(operation.WindowId);
            _windowIdentities.Forget(operation.WindowId);
            return;
        }

        var restored = RunNativeMutation(
            operation,
            NativeMutationEffects.Visibility |
            NativeMutationEffects.Placement |
            NativeMutationEffects.IndirectFocus,
            () => _windowIdentities.Matches(operation.WindowId) &&
                  (recovery is not null
                      ? _visibility.TryRestore(operation.WindowId, recovery.Placement)
                      : _visibility.TryShowPreservingState(operation.WindowId)),
            reason);
        _engine.RecordVisibilityResult(operation.WindowId, operation.Kind, restored);
        if (restored)
        {
            TryRemoveRecoveryEntry(operation.WindowId);
        }
        else
        {
            _logger.Warning($"Could not restore {operation.WindowId}; its recovery entry is retained.");
        }
    }

    private void RestoreAllHiddenInteractively()
    {
        var operations = _engine.PrepareRestoreAllHidden();
        ExecuteOperations(operations, reason: "interactive-recovery");

        // Keep explicitly recovered windows accessible by joining the currently
        // selected workspace on their monitor.
        foreach (var operation in operations)
        {
            var window = _engine.FindWindow(operation.WindowId);
            var monitor = window is null ? null : _engine.FindMonitor(window.MonitorId);
            if (window is not null && monitor is not null && !window.HiddenByUs)
            {
                _engine.MoveWindowToWorkspace(window.Id, monitor.ActiveWorkspace);
            }
        }

        // Entries carried from a previous instance might not yet be in the model.
        foreach (var entry in _journal.Entries.ToArray())
        {
            if (!NativeWindowApi.IsWindow(entry.WindowId) ||
                NativeWindowApi.GetProcessId(entry.WindowId) != entry.ProcessId)
            {
                TryRemoveRecoveryEntry(entry.WindowId);
                continue;
            }

            if (_nativeMutations.Run(
                    entry.WindowId,
                    NativeMutationEffects.Visibility |
                    NativeMutationEffects.Placement |
                    NativeMutationEffects.IndirectFocus,
                    () => _visibility.TryRestore(entry.WindowId, entry.Placement)))
            {
                TryRemoveRecoveryEntry(entry.WindowId);
            }
        }

        _logger.Info("Interactive recovery requested from tray.");
    }

    private void ShowDiagnostics()
    {
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        var builder = new StringBuilder();
        builder.AppendLine($"Monitors: {_engine.Monitors.Count}");
        foreach (var monitor in _engine.Monitors)
        {
            builder.AppendLine($"  {monitor.DisplayName}: workspace {monitor.ActiveWorkspace}/{monitor.WorkspaceCount}");
        }

        builder.AppendLine($"Managed windows: {_engine.Windows.Count}");
        builder.AppendLine($"Hidden by this app: {_journal.Entries.Count}");
        builder.AppendLine($"Working set: {process.WorkingSet64 / (1024d * 1024d):F1} MiB");
        builder.AppendLine($"Private memory: {process.PrivateMemorySize64 / (1024d * 1024d):F1} MiB");
        builder.AppendLine($"Threads: {process.Threads.Count}");
        builder.AppendLine($"Handles: {process.HandleCount}");
        builder.AppendLine($"Uptime: {DateTime.Now - process.StartTime:g}");
        if (_hotkeys.Conflicts.Count > 0)
        {
            builder.AppendLine($"Hotkey conflicts: {string.Join(", ", _hotkeys.Conflicts)}");
        }

        builder.AppendLine($"Log: {AppPaths.LogFile}");
        DesktopDiagnostics.Show(_messageHost.WindowHandle, builder.ToString());
    }

    private string GetTrayMonitorLabel(MonitorId monitorId)
    {
        var monitor = _monitorDiscovery.Current.FirstOrDefault(candidate => candidate.Id == monitorId);
        if (monitor is null)
        {
            return _engine.FindMonitor(monitorId)?.DisplayName ?? monitorId.Value;
        }

        var name = monitor.DisplayName.EndsWith(" — Generic PnP Monitor", StringComparison.OrdinalIgnoreCase)
            ? monitor.DisplayName[..^" — Generic PnP Monitor".Length]
            : monitor.DisplayName;
        if (monitor.IsPrimary)
        {
            return $"{name} (Primary)";
        }

        var primary = _monitorDiscovery.Current.FirstOrDefault(candidate => candidate.IsPrimary);
        if (primary is null)
        {
            return name;
        }

        var horizontal = ((monitor.Bounds.Left + monitor.Bounds.Right) -
                          (primary.Bounds.Left + primary.Bounds.Right)) / 2;
        var vertical = ((monitor.Bounds.Top + monitor.Bounds.Bottom) -
                        (primary.Bounds.Top + primary.Bounds.Bottom)) / 2;
        var relation = Math.Abs(horizontal) >= Math.Abs(vertical)
            ? horizontal < 0 ? "Left" : "Right"
            : vertical < 0 ? "Above" : "Below";
        return $"{name} ({relation})";
    }

    private void PublishRuntimeState()
    {
        try
        {
            var state = new MonitorSpacesRuntimeState
            {
                EngineProcessId = Environment.ProcessId,
                UpdatedUtc = DateTimeOffset.UtcNow,
                Monitors = _engine.Monitors.Select(monitor =>
                {
                    var physical = _monitorDiscovery.Current.FirstOrDefault(candidate => candidate.Id == monitor.Id);
                    return new MonitorRuntimeState
                    {
                        MonitorId = monitor.Id.Value,
                        DisplayName = monitor.DisplayName,
                        IsPrimary = monitor.IsPrimary,
                        Left = physical?.Bounds.Left ?? 0,
                        Top = physical?.Bounds.Top ?? 0,
                        Right = physical?.Bounds.Right ?? 0,
                        Bottom = physical?.Bounds.Bottom ?? 0,
                        ActiveWorkspace = monitor.ActiveWorkspace,
                        WorkspaceNames = Enumerable.Range(1, monitor.WorkspaceCount)
                            .Select(workspace => _settings.GetWorkspaceName(monitor.Id, workspace))
                            .ToList(),
                    };
                }).ToList(),
            };
            MonitorSpacesRuntimeStateStore.Save(AppPaths.RuntimeStateFile, state);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.Warning($"Could not publish Overview state: {exception.Message}");
        }
    }

    private void TryRemoveRecoveryEntry(WindowId id)
    {
        try
        {
            _journal.Remove(id);
            // Keep the native marker until the durable journal no longer claims
            // the window. If saving fails, the next startup can still recover it.
            _visibility.ClearRecoveryMarker(id);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.Error($"Could not update recovery journal after exposing/removing {id}.", exception);
        }
    }

    private void Shutdown()
    {
        if (Interlocked.Exchange(ref _shutdownState, 1) != 0)
        {
            return;
        }

        _logger.Info("Shutdown requested; restoring every window hidden by this instance.");
        try
        {
            _windowEvents.Dispose();
            _hotkeys.Dispose();
            ExecuteOperations(_engine.PrepareRestoreAllHidden(), reason: "shutdown");

            // Also retry recovery entries carried from an earlier process.
            foreach (var entry in _journal.Entries.ToArray())
            {
                if (NativeWindowApi.IsWindow(entry.WindowId) &&
                    NativeWindowApi.GetProcessId(entry.WindowId) == entry.ProcessId &&
                    _nativeMutations.Run(
                        entry.WindowId,
                        NativeMutationEffects.Visibility | NativeMutationEffects.Placement,
                        () => _visibility.TryRestore(entry.WindowId, entry.Placement)))
                {
                    TryRemoveRecoveryEntry(entry.WindowId);
                }
            }

            _journal.FinishCleanlyIfEmpty();
        }
        catch (Exception exception)
        {
            // Never erase recovery state on a failed cleanup.
            _logger.Error("Shutdown recovery encountered an error; journal retained.", exception);
        }
        finally
        {
            _controlServer.Dispose();
            MonitorSpacesRuntimeStateStore.TryDelete(AppPaths.RuntimeStateFile);
            _windowIdentities.ClearAll();
            _tray.Dispose();
        }
    }

    private bool TryFocusManaged(WindowId id, MonitorId requiredMonitor, string reason)
    {
        var current = _engine.FindWindow(id);
        var actual = _monitorDiscovery.GetForWindow(id.ToIntPtr());
        if (current is null ||
            current.MonitorId != requiredMonitor ||
            current.HiddenByUs ||
            !_windowIdentities.Matches(id) ||
            (actual?.Id != requiredMonitor && !HasOwnedRootOnMonitor(current, requiredMonitor)))
        {
            _logger.Warning(
                $"ISOLATION BLOCK: rejected focus for {id}; required={requiredMonitor}, " +
                $"assignment={current?.MonitorId}, physical={actual?.Id.ToString() ?? "unknown"}.");
            return false;
        }

        var focused = _nativeMutations.Run(
            id,
            NativeMutationEffects.Focus,
            () => _windowIdentities.Matches(id) && _visibility.TryFocus(id));
        _logger.Debug($"NativeMutation reason={reason} action=Focus hwnd={id} monitor={requiredMonitor} result={focused}.");
        if (focused)
        {
            _engine.RecordForeground(id);
        }

        return focused;
    }

    private bool RunNativeMutation(
        VisibilityOperation operation,
        NativeMutationEffects effects,
        Func<bool> action,
        string reason)
    {
        _visibility.TryCapture(operation.WindowId, out var before);
        var physical = _monitorDiscovery.GetForWindow(operation.WindowId.ToIntPtr());
        var result = _nativeMutations.Run(operation.WindowId, effects, action);
        _visibility.TryCapture(operation.WindowId, out var after);
        _logger.Debug(
            $"NativeMutation reason={reason} action={operation.Kind} hwnd={operation.WindowId} " +
            $"commandMonitor={operation.MonitorId} physicalMonitor={physical?.Id.ToString() ?? "unknown"} " +
            $"result={result} before={FormatPlacement(before)} after={FormatPlacement(after)}.");
        return result;
    }

    private static string FormatPlacement(WindowPlacementSnapshot? placement) => placement is null
        ? "unavailable"
        : $"show={placement.ShowCommand},normal=({placement.NormalLeft},{placement.NormalTop}," +
          $"{placement.NormalRight},{placement.NormalBottom})";

    private bool HasOwnedRootOnMonitor(WindowSnapshot window, MonitorId monitorId)
    {
        var owner = window.OwnerId;
        var visited = new HashSet<WindowId>();
        while (owner is { } ownerId && visited.Add(ownerId))
        {
            var parent = _engine.FindWindow(ownerId);
            if (parent is null)
            {
                return false;
            }

            if (parent.OwnerId is null)
            {
                return parent.MonitorId == monitorId;
            }

            owner = parent.OwnerId;
        }

        return false;
    }
}
