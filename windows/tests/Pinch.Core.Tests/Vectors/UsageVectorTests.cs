using System.Text.Json;
using System.Text.Json.Nodes;
using static Pinch.Core.Tests.Vectors.VectorJson;

namespace Pinch.Core.Tests.Vectors;

public class UsageVectorTests
{
    public static TheoryData<string> UsageCases => VectorFile.Names("usage.json");
    public static TheoryData<string> MonitorCases => VectorFile.Names("usage-monitor.json");
    public static TheoryData<string> StatusLineCases => VectorFile.Names("statusline.json");

    [Theory, MemberData(nameof(UsageCases))]
    public void Usage(string name) => VectorFile.Check("usage.json", name, input => Str(input["fn"]) switch
    {
        "parse" => Json(UsageReading.Parse(Bytes(input["statusLine"]!), Time(input["now"]))),
        "merge" => Json(Reading(input["fresh"])!.MergedInto(Reading(input["saved"]), Time(input["now"]))),
        "newest" => Json(UsageReading.Newest(Reading(input["a"]), Reading(input["b"]))),
        "claudeState" => Json(UsageReading.ParseClaudeState(System.Text.Encoding.UTF8.GetBytes(Str(input["text"]) ?? ""))),
        "current" => Json(Reading(input["reading"])!.Current(Time(input["now"]))),
        "level" => Camel(UsageLevels.Level(input["percent"]!.GetValue<double>(), Ints(input["thresholds"]))),
        "menuBar" => UsageDisplay.MenuBar(Reading(input["reading"]), Ints(input["session"]), Ints(input["weekly"]),
                Enum.Parse<UsageMenuBarMode>(Str(input["mode"])!, ignoreCase: true), Time(input["now"])) is { } shown
            ? new JsonObject { ["weekly"] = shown.Weekly, ["percent"] = shown.Percent, ["level"] = Camel(shown.Level) }
            : null,
        "normalized" => new JsonArray(UsageThresholds.Normalized(Ints(input["values"])).Select(v => (JsonNode)v).ToArray()),
        var op => throw new InvalidOperationException("unknown op " + op),
    });

    [Theory, MemberData(nameof(MonitorCases))]
    public void Monitor(string name) => VectorFile.Check("usage-monitor.json", name, input =>
    {
        switch (Str(input["fn"]))
        {
            case "scenario":
                int[] session = Ints(input["session"]), weekly = Ints(input["weekly"]);
                var monitor = new UsageMonitor();
                var results = new JsonArray();
                foreach (var step in input["steps"]!.AsArray())
                {
                    var notices = step!["observe"] is JsonObject observed
                        ? monitor.Observe(Reading(observed)!, session, weekly)
                        : monitor.Tick(Time(step["tick"]!["now"]), Bool(step["tick"]!["limitBack"]));
                    results.Add(new JsonArray(notices.Select(Json).ToArray()));
                }
                return results;
            case "commands":
                var prefs = AppPreferences.FromJson(Bytes(input["prefs"]!));
                var commands = UsageMonitor.Commands(input["notices"]!.AsArray().Select(Notice).ToList(), prefs,
                    Time(input["now"]), Bool(input["sharing"]));
                return new JsonArray(commands.Select(Json).ToArray());
            case var op:
                throw new InvalidOperationException("unknown op " + op);
        }
    });

    [Theory, MemberData(nameof(StatusLineCases))]
    public void StatusLine(string name) => VectorFile.Check("statusline.json", name, input => Str(input["fn"]) switch
    {
        "render" => StatusLineText.Render(Reading(input["reading"])!, StatusLineConfig.FromJson(Bytes(input["config"]!)), Time(input["now"])) is { } line
            ? JsonValue.Create(line)
            : null,
        "compose" => JsonValue.Create(StatusLineText.Compose(Str(input["previous"]), Str(input["ours"]), Bool(input["append"]))),
        "config" => JsonNode.Parse(StatusLineConfig.FromJson(Bytes(input["json"]!)).ToJson()),
        var op => throw new InvalidOperationException("unknown op " + op),
    });
}
