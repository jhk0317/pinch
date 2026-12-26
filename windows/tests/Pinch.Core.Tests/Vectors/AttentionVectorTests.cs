using System.Text.Json.Nodes;
using static Pinch.Core.Tests.Vectors.VectorJson;

namespace Pinch.Core.Tests.Vectors;

/// <summary>Sessions and attention driven step by step, as in the Swift runner (attentionVectors).</summary>
public class AttentionVectorTests
{
    public static TheoryData<string> Cases => VectorFile.Names("attention.json");
    public static TheoryData<string> MoodCases => VectorFile.Names("clawd-mood.json");

    static StoreEffect Effect(JsonNode? node)
    {
        var o = node!.AsObject();
        if (o["retract"] is { } id) return new StoreEffect.Retract(id.GetValue<string>());
        var r = o["raise"]!.AsObject();
        return new StoreEffect.Raise(Str(r["session"])!, Enum.Parse<AlertKind>(Str(r["kind"])!, ignoreCase: true), Time(r["at"]));
    }

    static JsonNode Json(StoreEffect e) => e switch
    {
        StoreEffect.Raise r => new JsonObject { ["raise"] = new JsonObject { ["session"] = r.SessionId, ["kind"] = Camel(r.Kind), ["at"] = Time(r.At) } },
        StoreEffect.Retract x => new JsonObject { ["retract"] = x.SessionId },
        _ => throw new ArgumentOutOfRangeException(nameof(e)),
    };

    static JsonNode Json(Session s, SessionStore store, AppPreferences prefs) => new JsonObject
    {
        ["id"] = s.Id, ["state"] = Camel(s.State), ["since"] = Time(s.StateSince), ["lastEventAt"] = Time(s.LastEventAt), ["cwd"] = s.Cwd,
        ["prompt"] = s.LastPrompt, ["detail"] = s.WaitingDetail, ["activity"] = s.HasActivity,
        ["name"] = store.DisplayName(s.Id, prefs.NameLength.Characters()),
        ["transcript"] = s.TranscriptPath,
    };

    static AttentionLine Line(JsonNode? node)
    {
        var o = node!.AsObject();
        return new AttentionLine(Str(o["session"])!, Enum.Parse<AlertKind>(Str(o["kind"])!, ignoreCase: true), Time(o["raisedAt"]));
    }

    [Theory, MemberData(nameof(Cases))]
    public void Attention(string name) => VectorFile.Check("attention.json", name, input =>
    {
        switch (Str(input["fn"]))
        {
            case "scenario":
                var prefs = AppPreferences.FromJson(Bytes(input["prefs"]!));
                var store = new SessionStore();
                var center = new AttentionCenter();
                var results = new JsonArray();
                foreach (var node in input["steps"]!.AsArray())
                {
                    var step = node!.AsObject();
                    var sharing = Bool(step["sharing"]);
                    var looking = step["looking"]?.AsArray().Select(n => n!.GetValue<string>()).ToHashSet() ?? [];
                    bool IsLookingAt(string id) => looking.Contains(id);
                    IReadOnlyList<StoreEffect> effects = [];
                    IReadOnlyList<PresentationCommand> commands = [];
                    JsonNode? taken = null;
                    void Handle(DateTimeOffset now, bool quiet = false) => commands = center.Handle(effects, prefs, now, quiet, sharing, IsLookingAt);
                    if (step["handle"] is JsonArray list)
                    {
                        effects = list.Select(Effect).ToList();
                        Handle(Time(step["now"]), Bool(step["quiet"]));
                        effects = [];
                    }
                    else if (step["event"] is JsonObject ev)
                    {
                        var e = HookEvent.FromJson(Bytes(ev))!;
                        effects = store.Apply(e, prefs.WaitingGrace);
                        Handle(UnixTime.FromSeconds(e.Ts));
                    }
                    else if (step["tick"] is { } tick) commands = center.Tick(prefs, Time(tick), sharing, IsLookingAt);
                    else if (step["acknowledge"] is { } ack) commands = center.Acknowledge(Str(ack)!, prefs, Time(step["now"]), sharing);
                    else if (step["storeAcknowledge"] is { } sack)
                    {
                        effects = store.Acknowledge(Str(sack)!, Time(step["now"]));
                        Handle(Time(step["now"]));
                    }
                    else if (step["resume"] is { } resume) commands = center.Resume(prefs, Time(resume), sharing);
                    else if (step["prune"] is { } prune)
                    {
                        var alive = (step["alive"]?.AsArray().Select(n => n!.GetValue<int>()) ?? []).ToHashSet();
                        effects = store.Prune(Time(prune), alive.Contains, step["idleTimeout"]?.GetValue<double>() ?? 86_400);
                        Handle(Time(prune));
                    }
                    else if (step["interrupt"] is { } interrupt)
                    {
                        effects = store.MarkInterrupted(Str(interrupt)!, Time(step["now"]));
                        Handle(Time(step["now"]));
                    }
                    else if (step["continued"] is { } continued)
                    {
                        effects = store.MarkContinued(Str(continued)!);
                        Handle(Time(step["now"]));
                    }
                    else if (step["settleBackground"] is { } settle)
                    {
                        var settleAlive = step["alive"]?.AsArray().Select(n => n!.GetValue<int>()).ToHashSet();
                        effects = store.SettleBackgroundWaits(Time(settle), pid => settleAlive?.Contains(pid) ?? true);
                        Handle(Time(settle), Bool(step["quiet"]));
                    }
                    else if (step["take"] is not null) taken = new JsonArray(center.TakeAcknowledged().Select(id => (JsonNode)id).ToArray());
                    else if (step["restore"] is not null) center = AttentionCenter.FromJson(center.ToJson());
                    else if (step["prefs"] is { } next) prefs = AppPreferences.FromJson(Bytes(next));
                    else throw new InvalidOperationException("bad step " + step.ToJsonString());

                    results.Add(new JsonObject
                    {
                        ["effects"] = new JsonArray(effects.Select(Json).ToArray()),
                        ["commands"] = new JsonArray(commands.Select(VectorJson.Json).ToArray()),
                        ["taken"] = taken,
                        ["out"] = center.IsOut, ["badge"] = center.BadgeCount, ["overflow"] = center.Overflow, ["pending"] = center.HasPendingWork,
                        ["lines"] = new JsonArray(center.Lines.Select(VectorJson.Json).ToArray()),
                        ["visible"] = new JsonArray(center.VisibleLines.Select(l => (JsonNode)l.SessionId).ToArray()),
                        ["sessions"] = new JsonArray(store.Sessions.Values.OrderBy(s => s.Id, StringComparer.Ordinal).Select(s => Json(s, store, prefs)).ToArray()),
                        ["menu"] = new JsonArray(store.OrderedForMenu.Select(s => (JsonNode)s.Id).ToArray()),
                    });
                }
                return results;
            case "names":
            {
                // Events and titles in order; then every session's name at the prefs' length.
                var namePrefs = AppPreferences.FromJson(Bytes(input["prefs"]!));
                var named = new SessionStore();
                foreach (var node in input["steps"]!.AsArray())
                {
                    var step = node!.AsObject();
                    if (step["event"] is JsonObject ev) named.Apply(HookEvent.FromJson(Bytes(ev))!, namePrefs.WaitingGrace);
                    else if (step["title"] is { } title && Str(step["session"]) is { } id) named.SetTitle(Str(title)!, id);
                    else if (step["aiTitle"] is { } aiTitle && Str(step["session"]) is { } aiId) named.SetAiTitle(Str(aiTitle)!, aiId);
                    else throw new InvalidOperationException("bad step " + step.ToJsonString());
                }
                var names = new JsonObject();
                foreach (var id in named.Sessions.Keys) names[id] = named.DisplayName(id, namePrefs.NameLength.Characters());
                return names;
            }
            case "customTitle":
                return TranscriptProbe.CustomTitle(Str(input["tail"]) ?? "") is { } customTitle ? JsonValue.Create(customTitle) : null;
            case "aiTitle":
                return TranscriptProbe.AiTitle(Str(input["tail"]) ?? "") is { } aiTitleFound ? JsonValue.Create(aiTitleFound) : null;
            case "transcript":
                return JsonValue.Create(TranscriptProbe.WasInterrupted(Str(input["tail"]) ?? ""));
            case "continuedIn":
                return TranscriptProbe.ContinuedIn(Str(input["tail"]) ?? "") is { } target ? JsonValue.Create(target) : null;
            case var op:
                throw new InvalidOperationException("unknown op " + op);
        }
    });

    [Theory, MemberData(nameof(MoodCases))]
    public void Mood(string name) => VectorFile.Check("clawd-mood.json", name, input => Str(input["fn"]) switch
    {
        "resting" => Camel(ClawdMood.Resting(input["lines"]!.AsArray().Select(Line).ToList(), Time(input["now"]))),
        "farewell" => Camel(ClawdMood.FarewellFor(Enum.Parse<ReturnReason>(Str(input["reason"])!, ignoreCase: true), Bool(input["clicked"]), Bool(input["anyoneWorking"]))),
        "hat" => ClawdMood.HatAt(Time(input["at"]), TimeSpan.FromSeconds(input["utcOffset"]!.GetValue<int>())) is { } hat ? Camel(hat) : null,
        "gaze" => Camel(ClawdMood.GazeAt(input["pointerX"]!.GetValue<double>(), input["spriteMidX"]!.GetValue<double>())),
        "isNewAlert" => JsonValue.Create(Command(input["command"]!.AsObject()).IsNewAlert),
        var op => throw new InvalidOperationException("unknown op " + op),
    });

    static PresentationCommand Command(JsonObject c)
    {
        AlertKind? Sound(JsonNode? n) => Str(n) is { } s ? Enum.Parse<AlertKind>(s, ignoreCase: true) : null;
        if (c["jumpOut"] is JsonObject j) return new PresentationCommand.JumpOut([], 0, Sound(j["sound"]));
        if (c["update"] is JsonObject u) return new PresentationCommand.Update([], 0, Bool(u["hop"]), Sound(u["sound"]));
        if (c["rebounce"] is JsonObject r) return new PresentationCommand.Rebounce(Sound(r["sound"]));
        if (c["returnToMenuBar"] is not null) return new PresentationCommand.ReturnToMenuBar(ReturnReason.Acknowledged);
        if (c["sound"] is { } s) return new PresentationCommand.SoundCue(Sound(s)!.Value);
        return new PresentationCommand.Notice([], null);
    }
}
