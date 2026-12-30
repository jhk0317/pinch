using System.Text.Json;
using System.Text.Json.Nodes;
using static Pinch.Core.Tests.Vectors.VectorJson;

namespace Pinch.Core.Tests.Vectors;

public class UsageVectorTests
{
    public static TheoryData<string> UsageCases => VectorFile.Names("usage.json");
    public static TheoryData<string> MonitorCases => VectorFile.Names("usage-monitor.json");
    public static TheoryData<string> StatusLineCases => VectorFile.Names("statusline.json");

    static HashSet<string> Existing(JsonNode input) =>
        input["existing"] is JsonArray paths ? paths.Select(p => p!.GetValue<string>()).ToHashSet() : [];

    static JsonNode Refresh(JsonArray steps)
    {
        var policy = new UsageRefreshPolicy();
        var results = new JsonArray();
        foreach (var step in steps)
        {
            var result = new JsonObject();
            if (step!["due"] is JsonObject due)
                result["due"] = policy.IsDue(Time(due["now"]), due["newest"] is null ? null : Time(due["newest"]),
                    due["interval"]!.GetValue<double>(), due["idle"]!.GetValue<double>(), due["locked"]!.GetValue<bool>());
            else if (step["begin"] is { } begin) result["began"] = policy.Begin(Time(begin));
            else if (Str(step["finish"]) is { } finish) policy.Finish(Enum.Parse<UsageRefreshOutcome>(finish, ignoreCase: true), Time(step["now"]));
            else throw new InvalidOperationException("bad refresh step " + step.ToJsonString());
            result["running"] = policy.Running;
            result["failures"] = policy.Failures;
            result["stopped"] = policy.Stopped;
            results.Add(result);
        }
        return results;
    }

    static JsonNode Fold(UsageReading? saved, JsonArray steps)
    {
        var usage = saved is null ? null : new StatusLineUsage(saved.Session, saved.Weekly, saved.ObservedAt);
        var results = new JsonArray();
        foreach (var step in steps)
        {
            var next = StatusLineUsage.Folding(Reading(step!["report"])!, Str(step["from"])!, usage, Time(step["now"]));
            usage = next ?? usage;
            results.Add(Json(next?.Reading));
        }
        return results;
    }

    static JsonNode Kickoff(JsonArray steps)
    {
        var policy = new SessionKickoffPolicy();
        var results = new JsonArray();
        foreach (var step in steps)
        {
            var result = new JsonObject();
            if (step!["due"] is JsonObject due)
                result["due"] = policy.IsDue(Time(due["now"]), Reading(due["reading"]), due["enabled"]?.GetValue<bool>() ?? false);
            else if (step["begin"] is { } begin) result["began"] = policy.Begin(Time(begin));
            else if (Str(step["finish"]) is "sent" or "failed") policy.Finish(Str(step["finish"]) == "sent", Time(step["now"]));
            else throw new InvalidOperationException("bad kickoff step " + step.ToJsonString());
            result["running"] = policy.Running;
            result["failures"] = policy.Failures;
            results.Add(result);
        }
        return results;
    }

    [Theory, MemberData(nameof(UsageCases))]
    public void Usage(string name) => VectorFile.Check("usage.json", name, input => Str(input["fn"]) switch
    {
        "parse" => Json(UsageReading.Parse(Bytes(input["statusLine"]!), Time(input["now"]))),
        "fold" => Fold(Reading(input["saved"]), input["steps"]!.AsArray()),
        "refresh" => Refresh(input["steps"]!.AsArray()),
        "kickoff" => Kickoff(input["steps"]!.AsArray()),
        "kickoffCommand" => new JsonObject
        {
            ["arguments"] = JsonSerializer.SerializeToNode(SessionKickoffCommand.Arguments()),
            ["environment"] = JsonSerializer.SerializeToNode(SessionKickoffCommand.EnvironmentFor(Str(input["settingsPath"])!, Str(input["home"])!, Existing(input).Contains)),
        },
        "refreshOutcome" => JsonValue.Create(UsageCommand.Outcome(input["exitCode"]!.GetValue<int>(), Str(input["output"]) ?? "",
            Reading(input["saved"]), Time(input["startedAt"])).ToString().ToLowerInvariant()),
        "refreshEnvironment" => JsonSerializer.SerializeToNode(UsageCommand.EnvironmentFor(Str(input["settingsPath"])!, Str(input["home"])!, Existing(input).Contains)),
        "statePath" => JsonValue.Create(ClaudeConfig.StatePath(Str(input["settingsPath"])!, Str(input["home"])!, Existing(input).Contains)),
        "refreshInterval" => JsonValue.Create(UsageRefreshPolicy.NormalizedInterval(input["seconds"]!.GetValue<double>())),
        "newest" => Json(UsageReading.Newest(Reading(input["a"]), Reading(input["b"]))),
        "claudeState" => Json(UsageReading.ParseClaudeState(System.Text.Encoding.UTF8.GetBytes(Str(input["text"]) ?? ""))),
        "current" => Json(Reading(input["reading"])!.Current(Time(input["now"]))),
        "level" => Camel(UsageLevels.Level(input["percent"]!.GetValue<double>(), Ints(input["thresholds"]))),
        "menuBar" => UsageDisplay.MenuBar(Reading(input["reading"]), Enum.Parse<UsageMenuBarMode>(Str(input["mode"])!, ignoreCase: true),
                Time(input["now"])) is { } shown
            ? new JsonObject { ["weekly"] = shown.Weekly, ["percent"] = shown.Percent, ["pace"] = Camel(shown.Pace) }
            : null,
        "menuBarItems" => new JsonArray(UsageDisplay.MenuBarItems(Reading(input["reading"]),
                Enum.Parse<UsageMenuBarMode>(Str(input["mode"])!, ignoreCase: true),
                Enum.Parse<UsageMenuBarFigure>(Str(input["figure"])!, ignoreCase: true), Time(input["now"]))
            .Select(i => (JsonNode)new JsonObject { ["weekly"] = i.Weekly, ["percent"] = i.Percent, ["pace"] = Camel(i.Pace) }).ToArray()),
        // Rounded here, not in Pinch: the two languages print doubles differently.
        "pace" => UsagePace.Of(Reading(new JsonObject { ["session"] = input["window"]!.DeepClone(), ["weekly"] = null, ["observedAt"] = 0.0 })!.Session!,
                Enum.Parse<UsageWindowKind>(Str(input["kind"])!, ignoreCase: true), Time(input["now"])) is { } pace
            ? new JsonObject { ["allowance"] = Math.Round(pace.Allowance * 1000, MidpointRounding.AwayFromZero) / 1000,
                ["elapsed"] = Math.Round(pace.Elapsed * 1000, MidpointRounding.AwayFromZero) / 1000, ["status"] = Camel(pace.Status) }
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
