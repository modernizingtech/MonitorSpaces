using System.Text.Json;

namespace MonitorSpaces.Core;

public sealed record SettingsLoadResult(MonitorSpacesSettings Settings, string? Warning);

public static class MonitorSpacesSettingsStore
{
    public static SettingsLoadResult Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
        {
            return new(new MonitorSpacesSettings(), null);
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var settings = JsonSerializer.Deserialize(
                stream,
                MonitorSpacesSettingsJsonContext.Default.MonitorSpacesSettings);
            if (settings is null || settings.SchemaVersion > MonitorSpacesSettings.CurrentSchemaVersion)
            {
                return new(new MonitorSpacesSettings(), "Settings use an unsupported schema and were left unchanged.");
            }

            settings.Normalize();
            return new(settings, null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new(new MonitorSpacesSettings(), $"Settings could not be read and were left unchanged: {exception.Message}");
        }
    }

    public static void Save(string path, MonitorSpacesSettings settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(settings);
        settings.Normalize();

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
                settings,
                MonitorSpacesSettingsJsonContext.Default.MonitorSpacesSettings);
            stream.Flush(flushToDisk: true);
        }

        if (File.Exists(path))
        {
            File.Replace(temporary, path, path + ".bak", ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(temporary, path);
        }
    }
}
