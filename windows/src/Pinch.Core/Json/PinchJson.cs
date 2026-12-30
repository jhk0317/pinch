using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pinch.Core;

/// <summary>Enums as the Mac app writes them: Swift raw values, which are the camelCased C# names.</summary>
public sealed class CamelEnum<T> : JsonStringEnumConverter<T> where T : struct, Enum
{
    public CamelEnum() : base(JsonNamingPolicy.CamelCase, allowIntegerValues: false) { }
}

/// <summary>
/// Source-generated JSON for every file Pinch writes (NativeAOT-safe). Keys and value formats match the
/// Mac app's Codable output: camelCase keys, missing optionals omitted, dates as <see cref="AppleDate"/>.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    Converters = [typeof(AppleDateConverter)])]
[JsonSerializable(typeof(UsageReading))]
[JsonSerializable(typeof(StatusLineUsage))]
[JsonSerializable(typeof(StatusLineConfig))]
[JsonSerializable(typeof(AppPreferences))]
[JsonSerializable(typeof(HookEvent))]
[JsonSerializable(typeof(Origin))]
[JsonSerializable(typeof(SessionStore))]
[JsonSerializable(typeof(AttentionState))]
[JsonSerializable(typeof(SnapshotFile))]
[JsonSerializable(typeof(UsageMonitor))]
public partial class PinchJsonContext : JsonSerializerContext;
