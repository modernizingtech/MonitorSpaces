namespace MonitorSpaces.Core;

public enum VisibilityOperationKind
{
    Hide,
    Show,
}

public sealed record VisibilityOperation(
    WindowId WindowId,
    VisibilityOperationKind Kind,
    MonitorId MonitorId,
    int WorkspaceNumber);

/// <summary>
/// The complete set of user-visible native mutations permitted for a logical
/// workspace switch. A normal show deliberately does not include a placement
/// mutation: hiding a window does not destroy its native position, size, show
/// state, or Windows 11 snap state.
/// </summary>
public enum WorkspaceMutationKind
{
    Hide,
    ShowPreservingPlacement,
    Focus,
}

public sealed record WorkspaceMutation(
    WindowId WindowId,
    WorkspaceMutationKind Kind,
    MonitorId MonitorId,
    int WorkspaceNumber);

public sealed record WorkspaceTransition(
    MonitorId MonitorId,
    int PreviousWorkspace,
    int TargetWorkspace,
    IReadOnlyList<VisibilityOperation> Operations,
    WindowId? PreferredFocus)
{
    public IReadOnlyList<WorkspaceMutation> Mutations
    {
        get
        {
            var mutations = new List<WorkspaceMutation>(Operations.Count + (PreferredFocus is null ? 0 : 1));
            mutations.AddRange(Operations.Select(operation => new WorkspaceMutation(
                operation.WindowId,
                operation.Kind == VisibilityOperationKind.Hide
                    ? WorkspaceMutationKind.Hide
                    : WorkspaceMutationKind.ShowPreservingPlacement,
                operation.MonitorId,
                operation.WorkspaceNumber)));

            if (PreferredFocus is { } focus)
            {
                mutations.Add(new(focus, WorkspaceMutationKind.Focus, MonitorId, TargetWorkspace));
            }

            return mutations;
        }
    }

    public static WorkspaceTransition NoChange(MonitorId monitorId, int workspace) =>
        new(monitorId, workspace, workspace, [], null);
}

public sealed record MonitorSnapshot(
    MonitorId Id,
    string DisplayName,
    int WorkspaceCount,
    int ActiveWorkspace,
    bool IsPrimary);

public sealed record WindowSnapshot(
    WindowId Id,
    MonitorId MonitorId,
    int WorkspaceNumber,
    WindowId? OwnerId,
    bool HiddenByUs,
    bool IsKnownVisible);

internal sealed class MonitorWorkspaceState(
    MonitorId id,
    string displayName,
    int workspaceCount,
    int activeWorkspace,
    bool isPrimary)
{
    public MonitorId Id { get; } = id;
    public string DisplayName { get; set; } = displayName;
    public int WorkspaceCount { get; set; } = workspaceCount;
    public int ActiveWorkspace { get; set; } = activeWorkspace;
    public bool IsPrimary { get; set; } = isPrimary;
    public Dictionary<int, WindowId> LastFocusedByWorkspace { get; } = [];
}

internal sealed class ManagedWindowState(
    WindowId id,
    MonitorId monitorId,
    int workspaceNumber,
    WindowId? ownerId,
    bool isKnownVisible)
{
    public WindowId Id { get; } = id;
    public MonitorId MonitorId { get; set; } = monitorId;
    public int WorkspaceNumber { get; set; } = workspaceNumber;
    public WindowId? OwnerId { get; set; } = ownerId;
    public bool HiddenByUs { get; set; }
    public bool IsKnownVisible { get; set; } = isKnownVisible;
}
