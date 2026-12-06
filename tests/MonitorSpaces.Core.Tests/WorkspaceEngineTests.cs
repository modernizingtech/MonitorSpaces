using MonitorSpaces.Core;
using Xunit;

namespace MonitorSpaces.Core.Tests;

public sealed class WorkspaceEngineTests
{
    private static readonly MonitorId MonitorA = new("monitor-a");
    private static readonly MonitorId MonitorB = new("monitor-b");
    private static readonly MonitorId MonitorC = new("monitor-c");

    [Fact]
    public void SwitchingOneMonitorNeverProducesActionsForOtherMonitors()
    {
        var engine = CreateThreeMonitorEngine();
        Track(engine, 1, MonitorA); // A1
        Track(engine, 2, MonitorA); // A2
        Track(engine, 4, MonitorB); // B1
        Track(engine, 5, MonitorC); // C1

        var move = engine.MoveWindowToWorkspace(new(3), 2);
        Assert.Null(move); // Window 3 is not tracked yet.
        Track(engine, 3, MonitorA);
        var hideA3 = engine.MoveWindowToWorkspace(new(3), 2);
        Assert.Equal(VisibilityOperationKind.Hide, hideA3?.Kind);
        engine.RecordVisibilityResult(new(3), VisibilityOperationKind.Hide, succeeded: true);

        var transition = engine.PrepareSwitch(MonitorA, 2, new(1));

        Assert.Collection(
            transition.Operations,
            operation => AssertOperation(operation, 1, VisibilityOperationKind.Hide, MonitorA),
            operation => AssertOperation(operation, 2, VisibilityOperationKind.Hide, MonitorA),
            operation => AssertOperation(operation, 3, VisibilityOperationKind.Show, MonitorA));
        Assert.DoesNotContain(transition.Operations,
            operation => operation.WindowId is { Value: 4 or 5 });
    }

    [Fact]
    public void HardwareRegressionSwitchPlanCannotMutateOtherMonitorPlacementStateOrAssignment()
    {
        var engine = CreateThreeMonitorEngine();
        Track(engine, 1, MonitorA); // A1, outgoing
        Track(engine, 2, MonitorA);
        var hideA2 = engine.MoveWindowToWorkspace(new(2), 2);
        engine.RecordVisibilityResult(new(2), hideA2!.Kind, succeeded: true);
        Track(engine, 101, MonitorB); // B1, distinct snapped placement
        Track(engine, 201, MonitorC); // C1, distinct maximized placement

        var states = new Dictionary<WindowId, SimulatedNativeState>
        {
            [new(1)] = new(true, new(10, 20, 610, 820), "normal", MonitorA, 1),
            [new(2)] = new(false, new(80, 90, 780, 890), "normal", MonitorA, 2),
            [new(101)] = new(true, new(1920, 0, 2880, 1040), "snapped-left", MonitorB, 1),
            [new(201)] = new(true, new(-1600, 0, 0, 900), "maximized", MonitorC, 1),
        };
        var bBefore = states[new(101)];
        var cBefore = states[new(201)];

        // B1 is foreground while the cursor-targeted switch is for A. Focus on B
        // must remain untouched, as must B/C placement and logical assignment.
        var transition = engine.PrepareSwitch(MonitorA, 2, new WindowId(101));
        foreach (var mutation in transition.Mutations)
        {
            var state = states[mutation.WindowId];
            states[mutation.WindowId] = mutation.Kind switch
            {
                WorkspaceMutationKind.Hide => state with { IsVisible = false },
                WorkspaceMutationKind.ShowPreservingPlacement => state with { IsVisible = true },
                WorkspaceMutationKind.Focus => state with { State = state.State + "+focused" },
                _ => state,
            };
        }

        Assert.Collection(
            transition.Mutations,
            mutation =>
            {
                Assert.Equal(new WindowId(1), mutation.WindowId);
                Assert.Equal(WorkspaceMutationKind.Hide, mutation.Kind);
                Assert.Equal(MonitorA, mutation.MonitorId);
            },
            mutation =>
            {
                Assert.Equal(new WindowId(2), mutation.WindowId);
                Assert.Equal(WorkspaceMutationKind.ShowPreservingPlacement, mutation.Kind);
                Assert.Equal(MonitorA, mutation.MonitorId);
            });
        Assert.DoesNotContain(transition.Mutations, mutation => mutation.WindowId is { Value: 101 or 201 });
        Assert.Equal(bBefore, states[new(101)]);
        Assert.Equal(cBefore, states[new(201)]);
        Assert.Equal(MonitorB, engine.FindWindow(new(101))?.MonitorId);
        Assert.Equal(MonitorC, engine.FindWindow(new(201))?.MonitorId);
        Assert.Null(transition.PreferredFocus);
    }

    [Fact]
    public void NewWindowUsesActiveWorkspaceOfDetectedMonitor()
    {
        var engine = CreateThreeMonitorEngine();
        engine.PrepareSwitch(MonitorB, 3, null);

        var window = engine.TrackWindow(new(42), MonitorB, null, isVisible: true);

        Assert.Equal(MonitorB, window.MonitorId);
        Assert.Equal(3, window.WorkspaceNumber);
    }

    [Fact]
    public void OwnedWindowInheritsOwnerMonitorAndWorkspace()
    {
        var engine = CreateThreeMonitorEngine();
        var parent = engine.TrackWindow(new(10), MonitorA, null, isVisible: true);
        var hide = engine.MoveWindowToWorkspace(parent.Id, 2);
        Assert.NotNull(hide);
        engine.RecordVisibilityResult(parent.Id, VisibilityOperationKind.Hide, true);

        var dialog = engine.TrackWindow(new(11), MonitorC, parent.Id, isVisible: true);

        Assert.Equal(MonitorA, dialog.MonitorId);
        Assert.Equal(2, dialog.WorkspaceNumber);
        Assert.Equal(parent.Id, dialog.OwnerId);
        Assert.Equal(VisibilityOperationKind.Hide,
            engine.PrepareVisibilityCorrection(dialog.Id)?.Kind);
    }

    [Fact]
    public void ExistingDialogTracksChangedOwnerAndCanClearDestroyedOwnership()
    {
        var engine = CreateThreeMonitorEngine();
        var owner = engine.TrackWindow(new(10), MonitorB, null, isVisible: true);
        var move = engine.MoveWindowToWorkspace(owner.Id, 3);
        engine.RecordVisibilityResult(owner.Id, move!.Kind, true);
        engine.TrackWindow(new(11), MonitorA, null, isVisible: true);

        var inherited = engine.TrackWindow(new(11), MonitorA, owner.Id, isVisible: true);
        var detached = engine.TrackWindow(new(11), MonitorB, ownerId: null, isVisible: true);

        Assert.Equal(MonitorB, inherited.MonitorId);
        Assert.Equal(3, inherited.WorkspaceNumber);
        Assert.Equal(owner.Id, inherited.OwnerId);
        Assert.Null(detached.OwnerId);
        Assert.Equal(MonitorB, detached.MonitorId);
        Assert.Equal(3, detached.WorkspaceNumber);
    }

    [Fact]
    public void SwitchingEmptyWorkspaceChangesOnlyActiveSelection()
    {
        var engine = CreateThreeMonitorEngine();

        var transition = engine.PrepareSwitch(MonitorC, 4, null);

        Assert.Empty(transition.Operations);
        Assert.Equal(4, engine.FindMonitor(MonitorC)?.ActiveWorkspace);
        Assert.Equal(1, engine.FindMonitor(MonitorA)?.ActiveWorkspace);
        Assert.Equal(1, engine.FindMonitor(MonitorB)?.ActiveWorkspace);
    }

    [Fact]
    public void VisibleWindowMovedAcrossMonitorsJoinsDestinationActiveWorkspace()
    {
        var engine = CreateThreeMonitorEngine();
        engine.PrepareSwitch(MonitorC, 3, null);
        Track(engine, 1, MonitorA);

        var operation = engine.MoveWindowToMonitor(new(1), MonitorC);
        var moved = engine.FindWindow(new(1));

        Assert.Null(operation);
        Assert.Equal(MonitorC, moved?.MonitorId);
        Assert.Equal(3, moved?.WorkspaceNumber);
        Assert.True(moved?.IsKnownVisible);
    }

    [Fact]
    public void MovingForegroundWindowToInactiveWorkspacePlansHide()
    {
        var engine = CreateThreeMonitorEngine();
        Track(engine, 8, MonitorB);

        var operation = engine.MoveWindowToWorkspace(new(8), 4);

        AssertOperation(operation!, 8, VisibilityOperationKind.Hide, MonitorB);
    }

    [Fact]
    public void DestroyedWindowIsRemovedFromFocusBookkeeping()
    {
        var engine = CreateThreeMonitorEngine();
        Track(engine, 1, MonitorA);
        engine.RecordForeground(new(1));
        Assert.True(engine.DestroyWindow(new(1)));

        var away = engine.PrepareSwitch(MonitorA, 2, null);
        var back = engine.PrepareSwitch(MonitorA, 1, null);

        Assert.Empty(away.Operations);
        Assert.Null(back.PreferredFocus);
        Assert.Null(engine.FindWindow(new(1)));
    }

    [Fact]
    public void FailedHideIsNeverRecordedAsHiddenByUs()
    {
        var engine = CreateThreeMonitorEngine();
        Track(engine, 1, MonitorA);
        var transition = engine.PrepareSwitch(MonitorA, 2, null);

        engine.RecordVisibilityResult(new(1), VisibilityOperationKind.Hide, succeeded: false);

        Assert.Single(transition.Operations);
        Assert.False(engine.FindWindow(new(1))?.HiddenByUs);
    }

    [Fact]
    public void RestoreAllIncludesOnlyWindowsActuallyHiddenByUs()
    {
        var engine = CreateThreeMonitorEngine();
        Track(engine, 1, MonitorA);
        Track(engine, 2, MonitorB);
        var transition = engine.PrepareSwitch(MonitorA, 2, null);
        engine.RecordVisibilityResult(new(1), VisibilityOperationKind.Hide, true);

        var operations = engine.PrepareRestoreAllHidden();

        Assert.Single(operations);
        AssertOperation(operations[0], 1, VisibilityOperationKind.Show, MonitorA);
        Assert.DoesNotContain(operations, operation => operation.WindowId == new WindowId(2));
    }

    [Fact]
    public void AddingMonitorDoesNotRequireContiguousOrNumericIdentity()
    {
        var engine = new WorkspaceEngine();
        var unusualId = new MonitorId("MONITOR\\DEL40A9\\{b7}:output-Z");

        engine.AddOrUpdateMonitor(unusualId, "Portrait display", activeWorkspace: 4);
        var window = engine.TrackWindow(new(99), unusualId, null, true);

        Assert.Single(engine.Monitors);
        Assert.Equal(4, window.WorkspaceNumber);
    }

    [Fact]
    public void RemovingMonitorRestoresHiddenWindowsAndMigratesToFallback()
    {
        var engine = CreateThreeMonitorEngine();
        Track(engine, 1, MonitorC);
        var transition = engine.PrepareSwitch(MonitorC, 2, null);
        engine.RecordVisibilityResult(new(1), transition.Operations[0].Kind, true);
        engine.PrepareSwitch(MonitorB, 4, null);

        var operations = engine.RemoveMonitor(MonitorC, MonitorB);
        var migrated = engine.FindWindow(new(1));

        Assert.Single(operations);
        Assert.Equal(VisibilityOperationKind.Show, operations[0].Kind);
        Assert.Equal(MonitorB, migrated?.MonitorId);
        Assert.Equal(4, migrated?.WorkspaceNumber);
        Assert.True(migrated?.HiddenByUs);
        engine.RecordVisibilityResult(operations[0].WindowId, operations[0].Kind, succeeded: true);
        Assert.False(engine.FindWindow(new(1))?.HiddenByUs);
    }

    [Fact]
    public void NavigationWrapsForAnyConfiguredWorkspaceCount()
    {
        var engine = new WorkspaceEngine(defaultWorkspaceCount: 7);
        engine.AddOrUpdateMonitor(MonitorA, "A");

        Assert.Equal(7, engine.GetNavigationTarget(MonitorA, -1));
        engine.PrepareSwitch(MonitorA, 7, null);
        Assert.Equal(1, engine.GetNavigationTarget(MonitorA, 1));
    }

    [Fact]
    public void ReturningToWorkspacePrefersItsLastFocusedWindow()
    {
        var engine = CreateThreeMonitorEngine();
        Track(engine, 21, MonitorA);
        Track(engine, 22, MonitorA);

        Track(engine, 23, MonitorA);
        var hide23 = engine.MoveWindowToWorkspace(new(23), 2);
        engine.RecordVisibilityResult(new(23), hide23!.Kind, true);

        var away = engine.PrepareSwitch(MonitorA, 2, new WindowId(22));
        foreach (var operation in away.Operations)
        {
            engine.RecordVisibilityResult(operation.WindowId, operation.Kind, true);
        }

        var back = engine.PrepareSwitch(MonitorA, 1, new WindowId(23));

        Assert.Equal(new WindowId(22), back.PreferredFocus);
    }

    [Fact]
    public void OwnedDialogIsHiddenBeforeParentAndShownAfterParent()
    {
        var engine = CreateThreeMonitorEngine();
        var parent = engine.TrackWindow(new(30), MonitorA, null, true);
        var dialog = engine.TrackWindow(new(31), MonitorA, parent.Id, true);

        var away = engine.PrepareSwitch(MonitorA, 2, null);
        Assert.Equal([dialog.Id, parent.Id], away.Operations.Select(operation => operation.WindowId));
        foreach (var operation in away.Operations)
        {
            engine.RecordVisibilityResult(operation.WindowId, operation.Kind, true);
        }

        var back = engine.PrepareSwitch(MonitorA, 1, null);
        Assert.Equal([parent.Id, dialog.Id], back.Operations.Select(operation => operation.WindowId));
    }

    [Fact]
    public void ExternalShowInvalidatesHiddenClaimAndPlansFreshCorrection()
    {
        var engine = CreateThreeMonitorEngine();
        Track(engine, 40, MonitorB);
        var away = engine.PrepareSwitch(MonitorB, 2, null);
        engine.RecordVisibilityResult(new(40), away.Operations[0].Kind, true);

        engine.ObserveExternalVisibility(new(40), isVisible: true);
        var window = engine.FindWindow(new(40));
        var correction = engine.PrepareVisibilityCorrection(new(40));

        Assert.False(window?.HiddenByUs);
        Assert.True(window?.IsKnownVisible);
        Assert.Equal(VisibilityOperationKind.Hide, correction?.Kind);
    }

    [Fact]
    public void ModelSupportsManyMonitorsWithoutAConfiguredCeiling()
    {
        var engine = new WorkspaceEngine();
        for (var index = 0; index < 16; index++)
        {
            var monitor = new MonitorId($"physical-{index * 17 + 3}");
            engine.AddOrUpdateMonitor(monitor, $"Display {index}");
            engine.TrackWindow(new WindowId(1000 + index), monitor, null, true);
        }

        var target = new MonitorId("physical-122"); // index 7
        var transition = engine.PrepareSwitch(target, 2, null);

        Assert.Equal(16, engine.Monitors.Count);
        Assert.Single(transition.Operations);
        Assert.Equal(new WindowId(1007), transition.Operations[0].WindowId);
        Assert.All(engine.Monitors.Where(monitor => monitor.Id != target),
            monitor => Assert.Equal(1, monitor.ActiveWorkspace));
    }

    [Fact]
    public void RemovingLastMonitorStillEmitsRestoreBeforeDroppingAssignment()
    {
        var engine = new WorkspaceEngine();
        engine.AddOrUpdateMonitor(MonitorA, "Only monitor");
        Track(engine, 77, MonitorA);
        var away = engine.PrepareSwitch(MonitorA, 2, null);
        engine.RecordVisibilityResult(new WindowId(77), away.Operations[0].Kind, true);

        var restore = engine.RemoveMonitor(MonitorA, fallbackMonitorId: null);

        Assert.Single(restore);
        Assert.Equal(VisibilityOperationKind.Show, restore[0].Kind);
        Assert.Null(engine.FindWindow(new WindowId(77)));
        Assert.Empty(engine.Monitors);
    }

    [Fact]
    public void ReconciliationRepairsOnlyIncompleteStateOnTheRequestedMonitor()
    {
        var engine = CreateThreeMonitorEngine();
        Track(engine, 1, MonitorA);
        Track(engine, 2, MonitorA);
        Track(engine, 101, MonitorB);
        var moveA2 = engine.MoveWindowToWorkspace(new(2), 2);
        engine.RecordVisibilityResult(new(2), moveA2!.Kind, true);

        var transition = engine.PrepareSwitch(MonitorA, 2, new WindowId(1));
        // Simulate A1 hide failing while A2 show succeeds.
        engine.RecordVisibilityResult(new(1), VisibilityOperationKind.Hide, succeeded: false);
        engine.RecordVisibilityResult(new(2), VisibilityOperationKind.Show, succeeded: true);

        var repair = engine.PrepareReconciliation(MonitorA);

        Assert.Single(repair);
        AssertOperation(repair[0], 1, VisibilityOperationKind.Hide, MonitorA);
        Assert.DoesNotContain(repair, operation => operation.WindowId == new WindowId(101));
        Assert.Equal(2, transition.TargetWorkspace);
    }

    private static WorkspaceEngine CreateThreeMonitorEngine()
    {
        var engine = new WorkspaceEngine();
        engine.AddOrUpdateMonitor(MonitorA, "A", isPrimary: true);
        engine.AddOrUpdateMonitor(MonitorB, "B");
        engine.AddOrUpdateMonitor(MonitorC, "C");
        return engine;
    }

    private static void Track(WorkspaceEngine engine, long id, MonitorId monitor) =>
        engine.TrackWindow(new(id), monitor, null, isVisible: true);

    private static void AssertOperation(
        VisibilityOperation operation,
        long windowId,
        VisibilityOperationKind kind,
        MonitorId monitorId)
    {
        Assert.Equal(new WindowId(windowId), operation.WindowId);
        Assert.Equal(kind, operation.Kind);
        Assert.Equal(monitorId, operation.MonitorId);
    }

    private sealed record SimulatedNativeState(
        bool IsVisible,
        SimulatedPlacement Placement,
        string State,
        MonitorId MonitorId,
        int Workspace);

    private sealed record SimulatedPlacement(int Left, int Top, int Right, int Bottom);
}
