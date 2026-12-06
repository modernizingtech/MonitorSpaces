using System.Text.Json.Serialization;
using MonitorSpaces.Core;

namespace MonitorSpaces.App;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(RecoverySnapshot))]
internal sealed partial class RecoveryJsonContext : JsonSerializerContext;

