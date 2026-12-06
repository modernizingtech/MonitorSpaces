using MonitorSpaces.Core;
using MonitorSpaces.Windows;
using Xunit;

namespace MonitorSpaces.Core.Tests;

public sealed class NativeMutationTrackerTests
{
    [Fact]
    public void CorrelatesOnlyExpectedEventsForTheMutatedHwndAndTimeRange()
    {
        var tracker = new NativeMutationTracker();
        var start = unchecked((uint)Environment.TickCount);
        var target = new WindowId(100);
        tracker.Record(
            target,
            NativeMutationEffects.Visibility | NativeMutationEffects.Placement,
            start,
            unchecked(start + 100));

        Assert.True(tracker.IsSelfGenerated(new(
            DesktopMessages.EventWindowShow, target.ToIntPtr(), 7, unchecked(start + 2))));
        Assert.True(tracker.IsSelfGenerated(new(
            DesktopMessages.EventWindowLocationChange, target.ToIntPtr(), 7, unchecked(start + 3))));
        Assert.False(tracker.IsSelfGenerated(new(
            DesktopMessages.EventForeground, target.ToIntPtr(), 7, unchecked(start + 4))));
        Assert.False(tracker.IsSelfGenerated(new(
            DesktopMessages.EventMoveSizeEnd, new WindowId(200).ToIntPtr(), 7, unchecked(start + 5))));
        Assert.False(tracker.IsSelfGenerated(new(
            DesktopMessages.EventMoveSizeEnd, target.ToIntPtr(), 7, unchecked(start + 101))));
    }

    [Fact]
    public void VisibilityMutationCanSuppressIndirectForegroundBookkeepingOnAnotherHwnd()
    {
        var tracker = new NativeMutationTracker();
        var start = unchecked((uint)Environment.TickCount);
        tracker.Record(
            new WindowId(100),
            NativeMutationEffects.Visibility | NativeMutationEffects.IndirectFocus,
            start,
            unchecked(start + 100));

        Assert.True(tracker.IsSelfGenerated(new(
            DesktopMessages.EventForeground,
            new WindowId(200).ToIntPtr(),
            4,
            unchecked(start + 5))));
    }

    [Fact]
    public void TickRangeComparisonSurvivesThirtyTwoBitWraparound()
    {
        var tracker = new NativeMutationTracker();
        var target = new WindowId(300);
        tracker.Record(target, NativeMutationEffects.Focus, uint.MaxValue - 5, 10);

        Assert.True(tracker.IsSelfGenerated(new(
            DesktopMessages.EventForeground, target.ToIntPtr(), 1, 2)));
    }
}
