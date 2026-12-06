namespace MonitorSpaces.Core;

/// <summary>
/// Owns all logical workspace state. Every transition is scoped by a MonitorId;
/// the engine has no positional monitor fields and no monitor-count ceiling.
/// </summary>
public sealed class WorkspaceEngine(int defaultWorkspaceCount = 4)
{
    private readonly Dictionary<MonitorId, MonitorWorkspaceState> _monitors = [];
    private readonly Dictionary<WindowId, ManagedWindowState> _windows = [];

    public int DefaultWorkspaceCount { get; } = defaultWorkspaceCount > 0
        ? defaultWorkspaceCount
        : throw new ArgumentOutOfRangeException(nameof(defaultWorkspaceCount));

    public IReadOnlyList<MonitorSnapshot> Monitors => _monitors.Values
        .Select(ToSnapshot)
        .OrderByDescending(monitor => monitor.IsPrimary)
        .ThenBy(monitor => monitor.DisplayName, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    public IReadOnlyList<WindowSnapshot> Windows => _windows.Values
        .Select(ToSnapshot)
        .ToArray();

    public int HiddenWindowCount => _windows.Values.Count(window => window.HiddenByUs);

    public void AddOrUpdateMonitor(
        MonitorId id,
        string displayName,
        bool isPrimary = false,
        int? workspaceCount = null,
        int? activeWorkspace = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id.Value);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);

        var count = workspaceCount ?? DefaultWorkspaceCount;
        if (count <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(workspaceCount));
        }

        if (_monitors.TryGetValue(id, out var existing))
        {
            existing.DisplayName = displayName;
            existing.IsPrimary = isPrimary;
            existing.WorkspaceCount = count;
            existing.ActiveWorkspace = Math.Clamp(existing.ActiveWorkspace, 1, count);
            return;
        }

        var active = activeWorkspace ?? 1;
        ValidateWorkspace(active, count);
        _monitors.Add(id, new(id, displayName, count, active, isPrimary));
    }

    /// <summary>
    /// Removes a monitor without stranding its windows. Hidden windows receive a
    /// show operation and all surviving assignments migrate to the fallback's
    /// current workspace. With no fallback, assignments are discarded after the
    /// caller receives restoration operations.
    /// </summary>
    public IReadOnlyList<VisibilityOperation> RemoveMonitor(MonitorId id, MonitorId? fallbackMonitorId)
    {
        if (!_monitors.Remove(id))
        {
            return [];
        }

        MonitorWorkspaceState? fallback = null;
        if (fallbackMonitorId is { } fallbackId)
        {
            _monitors.TryGetValue(fallbackId, out fallback);
        }

        var affected = _windows.Values.Where(window => window.MonitorId == id).ToArray();
        var operations = OrderForShow(affected.Where(window => window.HiddenByUs))
            .Select(window => new VisibilityOperation(
                window.Id,
                VisibilityOperationKind.Show,
                fallback?.Id ?? id,
                fallback?.ActiveWorkspace ?? window.WorkspaceNumber))
            .ToArray();

        foreach (var window in affected)
        {
            if (fallback is null)
            {
                _windows.Remove(window.Id);
            }
            else
            {
                window.MonitorId = fallback.Id;
                window.WorkspaceNumber = fallback.ActiveWorkspace;
                if (!window.HiddenByUs)
                {
                    window.IsKnownVisible = true;
                }
            }
        }

        return operations;
    }

    public WindowSnapshot TrackWindow(
        WindowId id,
        MonitorId detectedMonitorId,
        WindowId? ownerId,
        bool isVisible)
    {
        if (_windows.TryGetValue(id, out var existing))
        {
            existing.IsKnownVisible = isVisible || existing.IsKnownVisible;
            existing.OwnerId = ownerId;
            if (ownerId is { } newOwner && _windows.TryGetValue(newOwner, out var ownerWindow))
            {
                existing.MonitorId = ownerWindow.MonitorId;
                existing.WorkspaceNumber = ownerWindow.WorkspaceNumber;
            }

            return ToSnapshot(existing);
        }

        MonitorId monitorId;
        int workspace;
        if (ownerId is { } owner && _windows.TryGetValue(owner, out var newOwnerWindow))
        {
            monitorId = newOwnerWindow.MonitorId;
            workspace = newOwnerWindow.WorkspaceNumber;
        }
        else
        {
            var monitor = GetMonitor(detectedMonitorId);
            monitorId = monitor.Id;
            workspace = monitor.ActiveWorkspace;
        }

        var state = new ManagedWindowState(id, monitorId, workspace, ownerId, isVisible);
        _windows.Add(id, state);
        return ToSnapshot(state);
    }

    public bool DestroyWindow(WindowId id)
    {
        if (!_windows.Remove(id))
        {
            return false;
        }

        foreach (var monitor in _monitors.Values)
        {
            foreach (var workspace in monitor.LastFocusedByWorkspace
                         .Where(pair => pair.Value == id)
                         .Select(pair => pair.Key)
                         .ToArray())
            {
                monitor.LastFocusedByWorkspace.Remove(workspace);
            }
        }

        foreach (var child in _windows.Values.Where(window => window.OwnerId == id))
        {
            child.OwnerId = null;
        }

        return true;
    }

    public WindowSnapshot? FindWindow(WindowId id) =>
        _windows.TryGetValue(id, out var window) ? ToSnapshot(window) : null;

    public MonitorSnapshot? FindMonitor(MonitorId id) =>
        _monitors.TryGetValue(id, out var monitor) ? ToSnapshot(monitor) : null;

    public void RecordForeground(WindowId id)
    {
        if (!_windows.TryGetValue(id, out var window) ||
            !_monitors.TryGetValue(window.MonitorId, out var monitor) ||
            window.HiddenByUs)
        {
            return;
        }

        monitor.LastFocusedByWorkspace[window.WorkspaceNumber] = id;
    }

    public WorkspaceTransition PrepareSwitch(MonitorId monitorId, int targetWorkspace, WindowId? foreground)
    {
        var monitor = GetMonitor(monitorId);
        ValidateWorkspace(targetWorkspace, monitor.WorkspaceCount);

        var outgoing = monitor.ActiveWorkspace;
        if (outgoing == targetWorkspace)
        {
            return WorkspaceTransition.NoChange(monitorId, outgoing);
        }

        var targetOwnedForeground = foreground is { } focused &&
            _windows.TryGetValue(focused, out var focusedWindow) &&
            focusedWindow.MonitorId == monitorId &&
            focusedWindow.WorkspaceNumber == outgoing &&
            !focusedWindow.HiddenByUs;
        if (targetOwnedForeground)
        {
            monitor.LastFocusedByWorkspace[outgoing] = foreground!.Value;
        }

        // Update the logical selection before native actions run. WinEvent callbacks
        // are serialized back onto the same message loop and will now see the target.
        monitor.ActiveWorkspace = targetWorkspace;

        var outgoingWindows = _windows.Values.Where(window =>
            window.MonitorId == monitorId &&
            window.WorkspaceNumber == outgoing &&
            !window.HiddenByUs &&
            window.IsKnownVisible);
        var incomingWindows = _windows.Values.Where(window =>
            window.MonitorId == monitorId &&
            window.WorkspaceNumber == targetWorkspace &&
            window.HiddenByUs);

        var operations = new List<VisibilityOperation>();
        operations.AddRange(OrderForHide(outgoingWindows).Select(window =>
            new VisibilityOperation(window.Id, VisibilityOperationKind.Hide, monitorId, outgoing)));
        operations.AddRange(OrderForShow(incomingWindows).Select(window =>
            new VisibilityOperation(window.Id, VisibilityOperationKind.Show, monitorId, targetWorkspace)));

        // A cursor-targeted switch must not steal focus from a window on a
        // different monitor. Restore focus only when this switch hid the actual
        // foreground window belonging to the target monitor.
        var preferred = targetOwnedForeground ? GetPreferredFocus(monitor, targetWorkspace) : null;
        return new(monitorId, outgoing, targetWorkspace, operations, preferred);
    }

    public int GetNavigationTarget(MonitorId monitorId, int delta)
    {
        var monitor = GetMonitor(monitorId);
        var zeroBased = (monitor.ActiveWorkspace - 1 + delta) % monitor.WorkspaceCount;
        if (zeroBased < 0)
        {
            zeroBased += monitor.WorkspaceCount;
        }

        return zeroBased + 1;
    }

    public VisibilityOperation? MoveWindowToMonitor(WindowId id, MonitorId destinationMonitorId)
    {
        if (!_windows.TryGetValue(id, out var window))
        {
            return null;
        }

        var destination = GetMonitor(destinationMonitorId);
        window.MonitorId = destination.Id;
        window.WorkspaceNumber = destination.ActiveWorkspace;

        // Crossing-monitor moves are observed only for visible windows in the
        // native layer. If stale state says we hid it, prefer exposing it.
        if (!window.HiddenByUs)
        {
            window.IsKnownVisible = true;
            return null;
        }

        return new(id, VisibilityOperationKind.Show, destination.Id, destination.ActiveWorkspace);
    }

    public VisibilityOperation? MoveWindowToWorkspace(WindowId id, int targetWorkspace)
    {
        if (!_windows.TryGetValue(id, out var window))
        {
            return null;
        }

        var monitor = GetMonitor(window.MonitorId);
        ValidateWorkspace(targetWorkspace, monitor.WorkspaceCount);
        window.WorkspaceNumber = targetWorkspace;

        if (targetWorkspace == monitor.ActiveWorkspace && window.HiddenByUs)
        {
            return new(id, VisibilityOperationKind.Show, window.MonitorId, targetWorkspace);
        }

        if (targetWorkspace != monitor.ActiveWorkspace && !window.HiddenByUs && window.IsKnownVisible)
        {
            return new(id, VisibilityOperationKind.Hide, window.MonitorId, targetWorkspace);
        }

        return null;
    }

    public VisibilityOperation? PrepareVisibilityCorrection(WindowId id)
    {
        if (!_windows.TryGetValue(id, out var window) ||
            !_monitors.TryGetValue(window.MonitorId, out var monitor))
        {
            return null;
        }

        if (window.WorkspaceNumber != monitor.ActiveWorkspace &&
            !window.HiddenByUs &&
            window.IsKnownVisible)
        {
            return new(id, VisibilityOperationKind.Hide, window.MonitorId, window.WorkspaceNumber);
        }

        return null;
    }

    /// <summary>
    /// Produces a fresh plan from committed physical results. This makes a
    /// repeated selection of the already-active workspace repair a prior partial
    /// transition without replaying stale commands.
    /// </summary>
    public IReadOnlyList<VisibilityOperation> PrepareReconciliation(MonitorId monitorId)
    {
        var monitor = GetMonitor(monitorId);
        var hide = _windows.Values.Where(window =>
            window.MonitorId == monitorId &&
            window.WorkspaceNumber != monitor.ActiveWorkspace &&
            !window.HiddenByUs &&
            window.IsKnownVisible);
        var show = _windows.Values.Where(window =>
            window.MonitorId == monitorId &&
            window.WorkspaceNumber == monitor.ActiveWorkspace &&
            window.HiddenByUs);

        return OrderForHide(hide)
            .Select(window => new VisibilityOperation(
                window.Id, VisibilityOperationKind.Hide, monitorId, window.WorkspaceNumber))
            .Concat(OrderForShow(show).Select(window => new VisibilityOperation(
                window.Id, VisibilityOperationKind.Show, monitorId, window.WorkspaceNumber)))
            .ToArray();
    }

    public void RecordVisibilityResult(WindowId id, VisibilityOperationKind operation, bool succeeded)
    {
        if (!succeeded || !_windows.TryGetValue(id, out var window))
        {
            return;
        }

        window.HiddenByUs = operation == VisibilityOperationKind.Hide;
        window.IsKnownVisible = operation == VisibilityOperationKind.Show;
    }

    public void ObserveExternalVisibility(WindowId id, bool isVisible)
    {
        if (!_windows.TryGetValue(id, out var window))
        {
            return;
        }

        // A show event received while the logical flag is still set means some
        // other actor exposed the window. Our own show commits the flag before
        // its queued WinEvent is processed. Stop claiming it is hidden by us;
        // the runtime removes the stale journal entry before any correction.
        if (isVisible)
        {
            window.HiddenByUs = false;
        }

        // A hide event never proves that we caused it.
        window.IsKnownVisible = isVisible;
    }

    public IReadOnlyList<VisibilityOperation> PrepareRestoreAllHidden()
    {
        return OrderForShow(_windows.Values.Where(window => window.HiddenByUs))
            .Select(window => new VisibilityOperation(
                window.Id,
                VisibilityOperationKind.Show,
                window.MonitorId,
                window.WorkspaceNumber))
            .ToArray();
    }

    private WindowId? GetPreferredFocus(MonitorWorkspaceState monitor, int workspace)
    {
        if (monitor.LastFocusedByWorkspace.TryGetValue(workspace, out var focused) &&
            _windows.TryGetValue(focused, out var focusedWindow) &&
            focusedWindow.MonitorId == monitor.Id &&
            focusedWindow.WorkspaceNumber == workspace &&
            (focusedWindow.HiddenByUs || focusedWindow.IsKnownVisible))
        {
            return focused;
        }

        return OrderForHide(_windows.Values.Where(window =>
                window.MonitorId == monitor.Id &&
                window.WorkspaceNumber == workspace &&
                (window.HiddenByUs || window.IsKnownVisible)))
            .Select(window => (WindowId?)window.Id)
            .FirstOrDefault();
    }

    private IEnumerable<ManagedWindowState> OrderForHide(IEnumerable<ManagedWindowState> windows) =>
        windows.OrderByDescending(GetOwnerDepth).ThenBy(window => window.Id.Value);

    private IEnumerable<ManagedWindowState> OrderForShow(IEnumerable<ManagedWindowState> windows) =>
        windows.OrderBy(GetOwnerDepth).ThenBy(window => window.Id.Value);

    private int GetOwnerDepth(ManagedWindowState window)
    {
        var depth = 0;
        var owner = window.OwnerId;
        var visited = new HashSet<WindowId>();
        while (owner is { } ownerId && visited.Add(ownerId) && _windows.TryGetValue(ownerId, out var parent))
        {
            depth++;
            owner = parent.OwnerId;
        }

        return depth;
    }

    private MonitorWorkspaceState GetMonitor(MonitorId id) =>
        _monitors.TryGetValue(id, out var monitor)
            ? monitor
            : throw new KeyNotFoundException($"Unknown monitor '{id}'.");

    private static void ValidateWorkspace(int workspace, int count)
    {
        if (workspace < 1 || workspace > count)
        {
            throw new ArgumentOutOfRangeException(nameof(workspace), workspace,
                $"Workspace must be between 1 and {count}.");
        }
    }

    private static MonitorSnapshot ToSnapshot(MonitorWorkspaceState monitor) =>
        new(monitor.Id, monitor.DisplayName, monitor.WorkspaceCount, monitor.ActiveWorkspace, monitor.IsPrimary);

    private static WindowSnapshot ToSnapshot(ManagedWindowState window) =>
        new(window.Id, window.MonitorId, window.WorkspaceNumber, window.OwnerId,
            window.HiddenByUs, window.IsKnownVisible);
}
