using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pinch.Core.Tests.Vectors;

/// <summary>
/// The shared test vectors in <c>testdata/vectors/</c> (Windows spec §6.5). The Swift suite writes the
/// <c>expected</c> values; this suite checks the C# port against the same files. Cases for another
/// platform than the ones a test runs are skipped by name.
/// </summary>
public static class VectorFile
{
    public static readonly string Directory = FindDirectory();

    static string FindDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "testdata", "vectors");
            if (System.IO.Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException("testdata/vectors not found above " + AppContext.BaseDirectory);
    }

    static readonly Dictionary<string, JsonArray> Loaded = new();

    public static JsonArray Cases(string file)
    {
        lock (Loaded)
        {
            if (!Loaded.TryGetValue(file, out var cases))
            {
                var root = JsonNode.Parse(File.ReadAllText(Path.Combine(Directory, file)))!.AsObject();
                cases = root["cases"]!.AsArray();
                Loaded[file] = cases;
            }
            return cases;
        }
    }

    /// <summary>xUnit theory data: the names of a file's cases for the given platforms.</summary>
    public static TheoryData<string> Names(string file, params string[] platforms)
    {
        var data = new TheoryData<string>();
        foreach (var c in Cases(file))
        {
            var platform = c!["input"]?["platform"]?.GetValue<string>() ?? "mac";
            if (platforms.Length == 0 || platforms.Contains(platform)) data.Add(c["name"]!.GetValue<string>());
        }
        return data;
    }

    public static (JsonObject Input, JsonNode? Expected) Case(string file, string name)
    {
        foreach (var c in Cases(file))
            if (c!["name"]!.GetValue<string>() == name) return (c["input"]!.AsObject(), c["expected"]);
        throw new KeyNotFoundException($"{file}: no case named {name}");
    }

    /// <summary>Runs one case and fails with both values when the result differs from <c>expected</c>.</summary>
    public static void Check(string file, string name, Func<JsonObject, JsonNode?> run)
    {
        var (input, expected) = Case(file, name);
        // Through text, so values built in C# (int-backed nodes) compare like values read from the file.
        var built = run(input);
        var actual = built is null ? null : JsonNode.Parse(built.ToJsonString());
        if (!JsonEquals(actual, expected))
            Assert.Fail($"{file} › {name}\n  expected {Text(expected)}\n  got      {Text(actual)}");
    }

    /// <summary>Structural equality: numbers within a microsecond (or 1e-9 relative), booleans not numbers, strings in NFC, key order ignored.</summary>
    public static bool JsonEquals(JsonNode? a, JsonNode? b)
    {
        if (a is null || b is null) return a is null && b is null;
        switch (a, b)
        {
            case (JsonObject x, JsonObject y):
                return x.Count == y.Count && x.All(p => y.ContainsKey(p.Key) && JsonEquals(p.Value, y[p.Key]));
            case (JsonArray x, JsonArray y):
                return x.Count == y.Count && x.Zip(y).All(p => JsonEquals(p.First, p.Second));
            case (JsonValue x, JsonValue y):
                var (kx, ky) = (x.GetValueKind(), y.GetValueKind());
                if (kx == JsonValueKind.Number && ky == JsonValueKind.Number)
                {
                    double dx = x.GetValue<double>(), dy = y.GetValue<double>();
                    // A microsecond: Swift's Date keeps seconds since 2001 and loses digits there that ticks keep.
                    return Math.Abs(dx - dy) <= Math.Max(1e-6, 1e-9 * Math.Abs(dx));
                }
                if (kx != ky) return false;
                return kx switch
                {
                    // macOS hands back some names decomposed; the same text in NFC is equal.
                    JsonValueKind.String => x.GetValue<string>().Normalize() == y.GetValue<string>().Normalize(),
                    JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null => true,
                    _ => false,
                };
            default:
                return false;
        }
    }

    public static string Text(JsonNode? node) =>
        node?.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) ?? "null";
}
