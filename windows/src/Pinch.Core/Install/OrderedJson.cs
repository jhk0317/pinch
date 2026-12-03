using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pinch.Core;

/// <summary><c>invalidJSON</c>, or <c>unexpectedShape:&lt;path&gt;</c>.</summary>
public sealed class InstallerException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

/// <summary>
/// settings.json as an ordered tree (<see cref="JsonNode"/> keeps key order and a number's raw text) and the
/// Mac app's exact text format: 2-space indent, <c>"key": value</c>, <c>{}</c>/<c>[]</c> when empty, only the
/// characters JSON requires escaped, a final newline. Same bytes as <c>OrderedJSON.serialized()</c> in Swift,
/// so a status line carried inside Pinch's command encodes the same on both systems.
/// </summary>
public static class OrderedJson
{
    /// <summary>The tree, or null when the text isn't a single JSON value (or is just <c>null</c>).</summary>
    public static JsonNode? TryParse(string text) => TryParse(text, out var node) ? node : null;

    /// <summary>
    /// JSON <c>null</c> parses to a null node; this tells it apart from a parse failure. The whole tree is read
    /// here, because <see cref="JsonNode"/> builds objects lazily: a duplicated key or a lone surrogate would
    /// otherwise surface later as a stray exception. A file with either is refused (the Mac keeps duplicates;
    /// Windows won't guess which one Claude Code uses).
    /// </summary>
    public static bool TryParse(string text, out JsonNode? node)
    {
        node = null;
        if (text.Length == 0) return false;
        try
        {
            var parsed = JsonNode.Parse(text);
            Touch(parsed);
            node = parsed;
            return true;
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException) { return false; }
    }

    static void Touch(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (_, value) in o) Touch(value);
                break;
            case JsonArray a:
                foreach (var item in a) Touch(item);
                break;
            case JsonValue v when v.TryGetValue(out JsonElement e) && e.ValueKind == JsonValueKind.String:
                _ = e.GetString();
                break;
        }
    }

    public static string Serialize(JsonNode? node)
    {
        var sb = new StringBuilder();
        Write(sb, node, 0);
        return sb.Append('\n').ToString();
    }

    static void Write(StringBuilder sb, JsonNode? node, int depth)
    {
        string pad = new(' ', 2 * (depth + 1)), closePad = new(' ', 2 * depth);
        switch (node)
        {
            case null:
                sb.Append("null");
                break;
            case JsonObject o:
                if (o.Count == 0) { sb.Append("{}"); break; }
                sb.Append("{\n");
                var i = 0;
                foreach (var (key, value) in o)
                {
                    sb.Append(pad).Append(Quoted(key)).Append(": ");
                    Write(sb, value, depth + 1);
                    sb.Append(++i < o.Count ? ",\n" : "\n");
                }
                sb.Append(closePad).Append('}');
                break;
            case JsonArray a:
                if (a.Count == 0) { sb.Append("[]"); break; }
                sb.Append("[\n");
                for (var j = 0; j < a.Count; j++)
                {
                    sb.Append(pad);
                    Write(sb, a[j], depth + 1);
                    sb.Append(j < a.Count - 1 ? ",\n" : "\n");
                }
                sb.Append(closePad).Append(']');
                break;
            case JsonValue v:
                sb.Append(Scalar(v));
                break;
        }
    }

    static string Scalar(JsonValue v)
    {
        if (v.TryGetValue(out JsonElement e))
        {
            return e.ValueKind switch
            {
                JsonValueKind.String => Quoted(e.GetString()!),
                JsonValueKind.Number => e.GetRawText(),   // "1.50" stays "1.50"
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => "null",
            };
        }
        if (v.TryGetValue(out string? s)) return Quoted(s!);
        if (v.TryGetValue(out bool b)) return b ? "true" : "false";
        return Convert.ToString(v.GetValue<object>(), CultureInfo.InvariantCulture) ?? "null";
    }

    /// <summary>Escapes <c>"</c>, <c>\</c> and control characters only, like the Swift writer.</summary>
    public static string Quoted(string text)
    {
        var sb = new StringBuilder("\"");
        foreach (var rune in text.EnumerateRunes())
        {
            switch (rune.Value)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case < 0x20: sb.Append("\\u").Append(rune.Value.ToString("x4", CultureInfo.InvariantCulture)); break;
                default: sb.Append(rune.ToString()); break;
            }
        }
        return sb.Append('"').ToString();
    }

    /// <summary>The value of <paramref name="key"/> replaced where it stands, or added at the end.</summary>
    public static void Set(JsonObject o, string key, JsonNode? value)
    {
        var index = o.IndexOf(key);
        if (index >= 0) o.SetAt(index, value);
        else o.Add(key, value);
    }
}
