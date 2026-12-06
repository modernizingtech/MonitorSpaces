using MonitorSpaces.Core;
using Xunit;

namespace MonitorSpaces.Core.Tests;

public sealed class MonitorSpacesSettingsTests
{
    [Fact]
    public void NormalizeClampsValuesAndCompletesPerMonitorNames()
    {
        var settings = new MonitorSpacesSettings
        {
            WorkspaceCount = 99,
            Theme = "Unexpected",
            Shortcuts = [new(MonitorSpacesShortcutActions.NextWorkspace, "Ctrl+Shift+N")],
            Monitors =
            [
                new()
                {
                    MonitorId = "stable-monitor-a",
                    DisplayName = "Display 1",
                    WorkspaceNames = ["Focus"],
                },
            ],
        };

        settings.Normalize();

        Assert.Equal(8, settings.WorkspaceCount);
        Assert.Equal("System", settings.Theme);
        Assert.Equal(8, settings.Monitors[0].WorkspaceNames.Count);
        Assert.Equal("Focus", settings.GetWorkspaceName(new("stable-monitor-a"), 1));
        Assert.Equal("Workspace 8", settings.GetWorkspaceName(new("stable-monitor-a"), 8));
        Assert.Equal("Ctrl+Shift+N", settings.GetShortcut(MonitorSpacesShortcutActions.NextWorkspace));
        Assert.Equal(8, settings.Shortcuts.Count);
    }

    [Fact]
    public void StoreRoundTripsAotSourceGeneratedModel()
    {
        var directory = Path.Combine(Path.GetTempPath(), "MonitorSpaces.Tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "settings.json");
        try
        {
            var settings = new MonitorSpacesSettings
            {
                FirstRunCompleted = true,
                WorkspaceCount = 5,
                Theme = "Dark",
                Monitors =
                [
                    new()
                    {
                        MonitorId = "monitor-b",
                        DisplayName = "Studio display",
                        WorkspaceNames = ["Main", "Mail", "Code", "Media", "Review"],
                    },
                ],
            };

            MonitorSpacesSettingsStore.Save(path, settings);
            var result = MonitorSpacesSettingsStore.Load(path);

            Assert.Null(result.Warning);
            Assert.True(result.Settings.FirstRunCompleted);
            Assert.Equal(5, result.Settings.WorkspaceCount);
            Assert.Equal("Dark", result.Settings.Theme);
            Assert.Equal("Media", result.Settings.GetWorkspaceName(new("monitor-b"), 4));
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
    public void ExplicitNullCollectionsFallBackToSafeDefaults()
    {
        var directory = Path.Combine(Path.GetTempPath(), "MonitorSpaces.Tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "settings.json");
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(path, """
                {
                  "schemaVersion": 1,
                  "workspaceCount": 4,
                  "shortcuts": null,
                  "monitors": null
                }
                """);

            var result = MonitorSpacesSettingsStore.Load(path);

            Assert.Null(result.Warning);
            Assert.Equal(8, result.Settings.Shortcuts.Count);
            Assert.Empty(result.Settings.Monitors);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
