namespace MonitorSpaces.Core;

public sealed record WindowPlacementSnapshot(
    uint Flags,
    uint ShowCommand,
    int MinPositionX,
    int MinPositionY,
    int MaxPositionX,
    int MaxPositionY,
    int NormalLeft,
    int NormalTop,
    int NormalRight,
    int NormalBottom);

public sealed record RecoveryWindowEntry(
    WindowId WindowId,
    uint ProcessId,
    MonitorId MonitorId,
    int WorkspaceNumber,
    DateTimeOffset HiddenAtUtc,
    WindowPlacementSnapshot Placement);

public sealed record RecoverySnapshot(
    int SchemaVersion,
    Guid SessionId,
    int OwnerProcessId,
    bool CleanShutdown,
    IReadOnlyList<RecoveryWindowEntry> HiddenWindows)
{
    public const int CurrentSchemaVersion = 1;

    public static RecoverySnapshot Create(int processId) =>
        new(CurrentSchemaVersion, Guid.NewGuid(), processId, false, []);
}

public static class RecoveryPlanner
{
    /// <summary>
    /// Matches both HWND and PID to reduce the risk of exposing an unrelated
    /// window after Windows has reused a destroyed HWND value.
    /// </summary>
    public static IReadOnlyList<RecoveryWindowEntry> PlanConservativeRestore(
        RecoverySnapshot snapshot,
        IReadOnlyDictionary<WindowId, uint> survivingWindows)
    {
        return snapshot.HiddenWindows
            .Where(entry => survivingWindows.TryGetValue(entry.WindowId, out var processId) &&
                            processId == entry.ProcessId)
            .ToArray();
    }
}
