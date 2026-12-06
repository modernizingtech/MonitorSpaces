using MonitorSpaces.Core;
using MonitorSpaces.Windows;
using Xunit;

namespace MonitorSpaces.Core.Tests;

public sealed class MonitorDiscoveryTests
{
    [Fact]
    public void DuplicateHardwareIdentifiersCannotCollapseTwoPhysicalOutputs()
    {
        var duplicate = new MonitorId("same-edid-and-driver-key");
        var monitors = new[]
        {
            Physical(duplicate, "\\\\.\\DISPLAY1", 1),
            Physical(duplicate, "\\\\.\\DISPLAY2", 2),
            Physical(new("unique"), "\\\\.\\DISPLAY3", 3),
        };

        var resolved = MonitorDiscovery.EnsureUniqueIds(monitors);

        Assert.Equal(3, resolved.Select(monitor => monitor.Id).Distinct().Count());
        Assert.Contains("OUTPUT:\\\\.\\DISPLAY1", resolved[0].Id.Value, StringComparison.Ordinal);
        Assert.Contains("OUTPUT:\\\\.\\DISPLAY2", resolved[1].Id.Value, StringComparison.Ordinal);
        Assert.Equal(new MonitorId("unique"), resolved[2].Id);
    }

    private static PhysicalMonitor Physical(MonitorId id, string device, int handle) =>
        new(id, device, new nint(handle), new(0, 0, 100, 100), new(0, 0, 100, 90), false, device);
}
