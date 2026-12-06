using System.Text;
using System.Text.Json;

namespace MonitorSpaces.Core;

public sealed class MonitorSpacesRuntimeState
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public int EngineProcessId { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; }
    public List<MonitorRuntimeState> Monitors { get; set; } = [];
}

public sealed class MonitorRuntimeState
{
    public string MonitorId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool IsPrimary { get; set; }
    public int Left { get; set; }
    public int Top { get; set; }
    public int Right { get; set; }
    public int Bottom { get; set; }
    public int ActiveWorkspace { get; set; }
    public List<string> WorkspaceNames { get; set; } = [];
}

public static class MonitorSpacesRuntimeStateStore
{
    public static MonitorSpacesRuntimeState? TryLoad(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var state = JsonSerializer.Deserialize(
                stream,
                MonitorSpacesSettingsJsonContext.Default.MonitorSpacesRuntimeState);
            return state is { SchemaVersion: MonitorSpacesRuntimeState.CurrentSchemaVersion }
                ? state
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static void Save(string path, MonitorSpacesRuntimeState state)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(state);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        var temporary = path + ".tmp";
        using (var stream = new FileStream(
                   temporary,
                   FileMode.Create,
                   FileAccess.Write,
                   FileShare.None,
                   4096,
                   FileOptions.WriteThrough))
        {
            JsonSerializer.Serialize(
                stream,
                state,
                MonitorSpacesSettingsJsonContext.Default.MonitorSpacesRuntimeState);
            stream.Flush(flushToDisk: true);
        }

        if (File.Exists(path))
        {
            File.Move(temporary, path, overwrite: true);
        }
        else
        {
            File.Move(temporary, path);
        }
    }

    public static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            File.Delete(path + ".tmp");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}

public sealed record WorkspaceSwitchCommand(string MonitorId, int Workspace);

public static class MonitorSpacesControlProtocol
{
    public const string PipeNamePrefix = "MonitorSpaces.Control.v1";

    public static string GetPipeName(int sessionId) => $"{PipeNamePrefix}.{sessionId}";

    public static string FormatSwitchCommand(string monitorId, int workspace)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(monitorId);
        return $"switch|{Convert.ToBase64String(Encoding.UTF8.GetBytes(monitorId))}|{workspace}";
    }

    public static bool TryParseSwitchCommand(string? value, out WorkspaceSwitchCommand command)
    {
        command = new(string.Empty, 0);
        if (string.IsNullOrWhiteSpace(value) || value.Length > 4096)
        {
            return false;
        }

        var parts = value.Split('|');
        if (parts.Length != 3 || !parts[0].Equals("switch", StringComparison.Ordinal) ||
            !int.TryParse(parts[2], out var workspace) || workspace is < 1 or > 32)
        {
            return false;
        }

        try
        {
            var monitorId = Encoding.UTF8.GetString(Convert.FromBase64String(parts[1]));
            if (string.IsNullOrWhiteSpace(monitorId) || monitorId.Length > 2048)
            {
                return false;
            }

            command = new(monitorId, workspace);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
