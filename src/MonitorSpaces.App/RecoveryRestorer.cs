using MonitorSpaces.Core;
using MonitorSpaces.Windows;

namespace MonitorSpaces.App;

internal static class RecoveryRestorer
{
    public static IReadOnlyList<RecoveryWindowEntry> Restore(
        RecoverySnapshot? snapshot,
        WindowVisibilityService visibility,
        IDesktopLogger logger)
    {
        if (snapshot is null || snapshot.HiddenWindows.Count == 0)
        {
            return [];
        }

        var live = new Dictionary<WindowId, uint>();
        foreach (var entry in snapshot.HiddenWindows)
        {
            if (NativeWindowApi.IsWindow(entry.WindowId) && visibility.HasRecoveryMarker(entry.WindowId))
            {
                live[entry.WindowId] = NativeWindowApi.GetProcessId(entry.WindowId);
            }
        }

        var restorePlan = RecoveryPlanner.PlanConservativeRestore(snapshot, live);
        var failed = new List<RecoveryWindowEntry>();
        foreach (var entry in restorePlan)
        {
            if (visibility.TryRestore(entry.WindowId, entry.Placement))
            {
                visibility.ClearRecoveryMarker(entry.WindowId);
                logger.Info($"Recovered window {entry.WindowId} from session {snapshot.SessionId}.");
            }
            else
            {
                failed.Add(entry);
                logger.Warning($"Could not recover window {entry.WindowId}; keeping its recovery entry.");
            }
        }

        return failed;
    }
}
