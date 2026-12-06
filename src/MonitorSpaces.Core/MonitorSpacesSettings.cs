namespace MonitorSpaces.Core;

public static class MonitorSpacesShortcutActions
{
    public const string PreviousWorkspace = nameof(PreviousWorkspace);
    public const string NextWorkspace = nameof(NextWorkspace);
    public const string Workspace1 = nameof(Workspace1);
    public const string Workspace2 = nameof(Workspace2);
    public const string Workspace3 = nameof(Workspace3);
    public const string Workspace4 = nameof(Workspace4);
    public const string MoveWindowPrevious = nameof(MoveWindowPrevious);
    public const string MoveWindowNext = nameof(MoveWindowNext);

    public static IReadOnlyList<ShortcutPreference> CreateDefaults() =>
    [
        new(PreviousWorkspace, "Ctrl+Alt+Left"),
        new(NextWorkspace, "Ctrl+Alt+Right"),
        new(Workspace1, "Ctrl+Alt+1"),
        new(Workspace2, "Ctrl+Alt+2"),
        new(Workspace3, "Ctrl+Alt+3"),
        new(Workspace4, "Ctrl+Alt+4"),
        new(MoveWindowPrevious, "Ctrl+Alt+Shift+Left"),
        new(MoveWindowNext, "Ctrl+Alt+Shift+Right"),
    ];
}

public sealed record ShortcutPreference(string Action, string Gesture);

public sealed class MonitorWorkspacePreference
{
    public string MonitorId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public List<string> WorkspaceNames { get; set; } = [];
}

public sealed class MonitorSpacesSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public bool FirstRunCompleted { get; set; }
    public bool StartWithWindows { get; set; }
    public int WorkspaceCount { get; set; } = 4;
    public bool ShowWorkspaceIndicator { get; set; } = true;
    public bool OpenSettingsOnLaunch { get; set; }
    public bool CloseSettingsToTray { get; set; } = true;
    public string Theme { get; set; } = "System";
    public DateTimeOffset TrialStartedUtc { get; set; } = DateTimeOffset.UtcNow;
    public bool IsPurchased { get; set; }
    public List<ShortcutPreference> Shortcuts { get; set; } = MonitorSpacesShortcutActions.CreateDefaults().ToList();
    public List<MonitorWorkspacePreference> Monitors { get; set; } = [];

    public string GetShortcut(string action) =>
        Shortcuts.FirstOrDefault(candidate => candidate.Action.Equals(action, StringComparison.Ordinal))?.Gesture ??
        MonitorSpacesShortcutActions.CreateDefaults()
            .First(candidate => candidate.Action.Equals(action, StringComparison.Ordinal)).Gesture;

    public string GetWorkspaceName(MonitorId monitorId, int workspace)
    {
        var monitor = Monitors.FirstOrDefault(candidate =>
            candidate.MonitorId.Equals(monitorId.Value, StringComparison.Ordinal));
        if (monitor is not null && workspace > 0 && workspace <= monitor.WorkspaceNames.Count)
        {
            var configured = monitor.WorkspaceNames[workspace - 1];
            if (!string.IsNullOrWhiteSpace(configured))
            {
                return configured.Trim();
            }
        }

        return $"Workspace {workspace}";
    }

    public void Normalize()
    {
        SchemaVersion = CurrentSchemaVersion;
        WorkspaceCount = Math.Clamp(WorkspaceCount, 2, 8);
        Theme = Theme is "Light" or "Dark" ? Theme : "System";
        if (TrialStartedUtc == default)
        {
            TrialStartedUtc = DateTimeOffset.UtcNow;
        }

        Shortcuts ??= [];
        var configured = Shortcuts
            .Where(binding => binding is not null &&
                              !string.IsNullOrWhiteSpace(binding.Action) &&
                              !string.IsNullOrWhiteSpace(binding.Gesture))
            .GroupBy(binding => binding.Action, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Last(), StringComparer.Ordinal);
        Shortcuts = MonitorSpacesShortcutActions.CreateDefaults()
            .Select(binding => configured.GetValueOrDefault(binding.Action, binding))
            .ToList();

        Monitors ??= [];
        Monitors = Monitors
            .Where(monitor => monitor is not null && !string.IsNullOrWhiteSpace(monitor.MonitorId))
            .GroupBy(monitor => monitor.MonitorId, StringComparer.Ordinal)
            .Select(group => group.Last())
            .ToList();
        foreach (var monitor in Monitors)
        {
            monitor.WorkspaceNames ??= [];
            while (monitor.WorkspaceNames.Count < WorkspaceCount)
            {
                monitor.WorkspaceNames.Add($"Workspace {monitor.WorkspaceNames.Count + 1}");
            }

            if (monitor.WorkspaceNames.Count > WorkspaceCount)
            {
                monitor.WorkspaceNames.RemoveRange(WorkspaceCount, monitor.WorkspaceNames.Count - WorkspaceCount);
            }
        }
    }
}
