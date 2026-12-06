using System.Text.Json.Serialization;

namespace MonitorSpaces.Core;

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(MonitorSpacesSettings))]
[JsonSerializable(typeof(MonitorSpacesRuntimeState))]
public sealed partial class MonitorSpacesSettingsJsonContext : JsonSerializerContext;
