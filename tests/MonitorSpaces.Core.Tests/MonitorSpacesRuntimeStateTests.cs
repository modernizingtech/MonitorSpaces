using MonitorSpaces.Core;
using Xunit;

namespace MonitorSpaces.Core.Tests;

public sealed class MonitorSpacesRuntimeStateTests
{
    [Fact]
    public void ControlProtocolRoundTripsStableMonitorIdentity()
    {
        const string monitorId = @"MONITOR\DEL40A9\{4d36e96e-e325-11ce-bfc1-08002be10318}\0007_日本語";

        var encoded = MonitorSpacesControlProtocol.FormatSwitchCommand(monitorId, 4);
        var parsed = MonitorSpacesControlProtocol.TryParseSwitchCommand(encoded, out var command);

        Assert.True(parsed);
        Assert.Equal(monitorId, command.MonitorId);
        Assert.Equal(4, command.Workspace);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("show|bW9uaXRvcg==|2")]
    [InlineData("switch|not-base64|2")]
    [InlineData("switch|bW9uaXRvcg==|0")]
    [InlineData("switch|bW9uaXRvcg==|33")]
    public void ControlProtocolRejectsMalformedOrOutOfRangeCommands(string? value)
    {
        Assert.False(MonitorSpacesControlProtocol.TryParseSwitchCommand(value, out _));
    }

    [Fact]
    public void RuntimeStateStoreRoundTripsMonitorWorkspaceAndBounds()
    {
        var directory = Path.Combine(Path.GetTempPath(), "MonitorSpaces.Tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "runtime-state.json");
        try
        {
            var state = new MonitorSpacesRuntimeState
            {
                EngineProcessId = 1234,
                UpdatedUtc = DateTimeOffset.Parse("2026-12-06T15:30:00Z"),
                Monitors =
                [
                    new()
                    {
                        MonitorId = "monitor-left",
                        DisplayName = "Studio display",
                        IsPrimary = false,
                        Left = -2560,
                        Top = 0,
                        Right = 0,
                        Bottom = 1440,
                        ActiveWorkspace = 3,
                        WorkspaceNames = ["Focus", "Mail", "Review", "Media"],
                    },
                ],
            };

            MonitorSpacesRuntimeStateStore.Save(path, state);
            var loaded = MonitorSpacesRuntimeStateStore.TryLoad(path);

            Assert.NotNull(loaded);
            var monitor = Assert.Single(loaded.Monitors);
            Assert.Equal("monitor-left", monitor.MonitorId);
            Assert.Equal((-2560, 0, 0, 1440), (monitor.Left, monitor.Top, monitor.Right, monitor.Bottom));
            Assert.Equal(3, monitor.ActiveWorkspace);
            Assert.Equal(["Focus", "Mail", "Review", "Media"], monitor.WorkspaceNames);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void RuntimeStateStoreRejectsUnsupportedSchema()
    {
        var directory = Path.Combine(Path.GetTempPath(), "MonitorSpaces.Tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "runtime-state.json");
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(path, """
                { "schemaVersion": 99, "engineProcessId": 1234, "monitors": [] }
                """);

            Assert.Null(MonitorSpacesRuntimeStateStore.TryLoad(path));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
