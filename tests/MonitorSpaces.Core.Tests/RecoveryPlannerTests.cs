using MonitorSpaces.Core;
using Xunit;

namespace MonitorSpaces.Core.Tests;

public sealed class RecoveryPlannerTests
{
    private static readonly WindowPlacementSnapshot Placement =
        new(0, 1, 0, 0, 0, 0, 10, 20, 800, 600);

    [Fact]
    public void RecoveryRestoresOnlySurvivingMatchingProcessWindows()
    {
        var snapshot = new RecoverySnapshot(
            RecoverySnapshot.CurrentSchemaVersion,
            Guid.NewGuid(),
            100,
            false,
            [
                Entry(1, 500),
                Entry(2, 600),
                Entry(3, 700),
            ]);
        var live = new Dictionary<WindowId, uint>
        {
            [new(1)] = 500,
            [new(2)] = 999, // HWND reused by another process.
        };

        var plan = RecoveryPlanner.PlanConservativeRestore(snapshot, live);

        Assert.Single(plan);
        Assert.Equal(new WindowId(1), plan[0].WindowId);
    }

    [Fact]
    public void CleanSnapshotStillSupportsExplicitEmergencyRestore()
    {
        var entry = Entry(7, 42);
        var snapshot = new RecoverySnapshot(1, Guid.NewGuid(), 1, true, [entry]);

        var plan = RecoveryPlanner.PlanConservativeRestore(
            snapshot,
            new Dictionary<WindowId, uint> { [entry.WindowId] = entry.ProcessId });

        Assert.Equal(entry, Assert.Single(plan));
    }

    private static RecoveryWindowEntry Entry(long id, uint processId) =>
        new(new(id), processId, new("monitor"), 1, DateTimeOffset.UtcNow, Placement);
}
