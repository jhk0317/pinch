using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pinch.Core;

/// <summary>Unix seconds (hook event times, Claude Code's <c>resets_at</c>, the test vectors).</summary>
public static class UnixTime
{
    public static DateTimeOffset FromSeconds(double seconds) => Seconds.From(DateTimeOffset.UnixEpoch, seconds);

    public static double ToSeconds(DateTimeOffset time) => (time - DateTimeOffset.UnixEpoch).Ticks / (double)TimeSpan.TicksPerSecond;
}

/// <summary>
/// Seconds since 2001-01-01T00:00:00Z: how Swift encodes a <c>Date</c> by default. Pinch's files keep
/// the Mac app's format (state.json, usage.json, preferences), so the two apps' files read the same.
/// </summary>
public static class AppleDate
{
    public static readonly DateTimeOffset Epoch = new(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static DateTimeOffset FromSeconds(double seconds) => Seconds.From(Epoch, seconds);

    public static double ToSeconds(DateTimeOffset time) => (time - Epoch).Ticks / (double)TimeSpan.TicksPerSecond;
}

static class Seconds
{
    /// <summary>Out-of-range values clamp instead of throwing: a helper fed odd input must never crash.</summary>
    public static DateTimeOffset From(DateTimeOffset epoch, double seconds)
    {
        if (double.IsNaN(seconds)) return epoch;
        double min = (DateTimeOffset.MinValue - epoch).Ticks, max = (DateTimeOffset.MaxValue - epoch).Ticks;
        var ticks = Math.Clamp(Math.Round(seconds * TimeSpan.TicksPerSecond), min, max);
        return epoch.AddTicks((long)ticks);
    }
}

/// <summary>JSON for <see cref="DateTimeOffset"/> as <see cref="AppleDate"/> seconds (nullable handled by System.Text.Json).</summary>
public sealed class AppleDateConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        AppleDate.FromSeconds(reader.GetDouble());

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(AppleDate.ToSeconds(value));
}
