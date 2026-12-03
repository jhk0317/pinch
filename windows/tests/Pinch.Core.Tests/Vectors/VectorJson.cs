using System.Text;
using System.Text.Json.Nodes;

namespace Pinch.Core.Tests.Vectors;

/// <summary>Conversions between vector JSON and Pinch.Core values (the C# twin of Swift's <c>V</c>). Times are Unix seconds.</summary>
public static class VectorJson
{
    public static DateTimeOffset Time(JsonNode? node) => UnixTime.FromSeconds(node!.GetValue<double>());

    public static JsonNode? Time(DateTimeOffset? time) => time is { } t ? JsonValue.Create(UnixTime.ToSeconds(t)) : null;

    public static int[] Ints(JsonNode? node) => node!.AsArray().Select(n => n!.GetValue<int>()).ToArray();

    public static string? Str(JsonNode? node) => node?.GetValue<string>();

    public static bool Bool(JsonNode? node) => node?.GetValue<bool>() ?? false;

    /// <summary>A string is used as raw bytes; anything else is serialized.</summary>
    public static byte[] Bytes(JsonNode node) =>
        node is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.String
            ? Encoding.UTF8.GetBytes(v.GetValue<string>())
            : Encoding.UTF8.GetBytes(node.ToJsonString());

    // usage

    public static UsageWindow? Window(JsonNode? node) =>
        node is JsonObject o ? new UsageWindow(o["usedPercentage"]!.GetValue<double>(), Time(o["resetsAt"])) : null;

    public static UsageReading? Reading(JsonNode? node) =>
        node is JsonObject o ? new UsageReading(Window(o["session"]), Window(o["weekly"]), Time(o["observedAt"])) : null;

    public static JsonNode? Json(UsageWindow? w) =>
        w is null ? null : new JsonObject { ["usedPercentage"] = w.UsedPercentage, ["resetsAt"] = Time(w.ResetsAt) };

    public static JsonNode? Json(UsageReading? r) =>
        r is null ? null : new JsonObject { ["session"] = Json(r.Session), ["weekly"] = Json(r.Weekly), ["observedAt"] = Time(r.ObservedAt) };

    public static UsageNotice Notice(JsonNode? node)
    {
        var o = node!.AsObject();
        var kind = Enum.Parse<UsageWindowKind>(Str(o["kind"])!, ignoreCase: true);
        UsageEvent ev = o["event"] is JsonObject e && e["crossed"] is JsonObject c
            ? new UsageEvent.Crossed(c["threshold"]!.GetValue<int>(), c["percent"]!.GetValue<int>())
            : Str(o["event"]) == "limitBack" ? UsageEvent.LimitBack.Instance : throw new FormatException("notice event");
        return new UsageNotice(kind, ev, o["resetsAt"] is null ? null : Time(o["resetsAt"]));
    }

    public static JsonNode Json(UsageNotice n) => new JsonObject
    {
        ["kind"] = Camel(n.Kind),
        ["event"] = n.Event switch
        {
            UsageEvent.Crossed c => new JsonObject { ["crossed"] = new JsonObject { ["threshold"] = c.Threshold, ["percent"] = c.Percent } },
            _ => "limitBack",
        },
        ["resetsAt"] = Time(n.ResetsAt),
    };

    // presentation commands

    public static JsonNode Json(AttentionLine l) =>
        new JsonObject { ["session"] = l.SessionId, ["kind"] = Camel(l.Kind), ["raisedAt"] = Time(l.RaisedAt) };

    public static JsonNode? Json(AlertKind? k) => k is { } kind ? JsonValue.Create(Camel(kind)) : null;

    public static JsonNode Json(PresentationCommand command) => command switch
    {
        PresentationCommand.JumpOut j => new JsonObject { ["jumpOut"] = new JsonObject { ["lines"] = Lines(j.Lines), ["overflow"] = j.Overflow, ["sound"] = Json(j.Sound) } },
        PresentationCommand.Update u => new JsonObject { ["update"] = new JsonObject { ["lines"] = Lines(u.Lines), ["overflow"] = u.Overflow, ["hop"] = u.Hop, ["sound"] = Json(u.Sound) } },
        PresentationCommand.Rebounce r => new JsonObject { ["rebounce"] = new JsonObject { ["sound"] = Json(r.Sound) } },
        PresentationCommand.ReturnToMenuBar m => new JsonObject { ["returnToMenuBar"] = Camel(m.Reason) },
        PresentationCommand.SoundCue s => new JsonObject { ["sound"] = Camel(s.Kind) },
        PresentationCommand.Notice n => new JsonObject { ["notice"] = new JsonObject { ["notices"] = new JsonArray(n.Notices.Select(Json).ToArray()), ["sound"] = Json(n.Sound) } },
        _ => throw new ArgumentOutOfRangeException(nameof(command)),
    };

    static JsonArray Lines(IEnumerable<AttentionLine> lines) => new(lines.Select(Json).ToArray());

    public static string Camel<T>(T value) where T : struct, Enum
    {
        var name = value.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }
}
