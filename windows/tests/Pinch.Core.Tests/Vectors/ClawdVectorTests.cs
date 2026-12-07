using System.Text.Json.Nodes;

namespace Pinch.Core.Tests.Vectors;

/// <summary>Clawd's motions, the frame sequencer, the skin and the bubble text, against <c>clawd.json</c>.</summary>
public class ClawdVectorTests
{
    public static TheoryData<string> Cases => VectorFile.Names("clawd.json");

    static string? Str(JsonNode? n) => n?.GetValue<string>();

    static JsonNode MotionJson(FrameMotion m) => new JsonObject
    {
        ["steps"] = new JsonArray(m.Steps.Select(s => (JsonNode)new JsonArray(s.Frame, s.Duration)).ToArray()),
        ["loops"] = m.Loops,
    };

    static FrameMotion Motion(JsonNode? node)
    {
        var o = node!.AsObject();
        var steps = o["steps"]!.AsArray().Select(s => new MotionStep(s![0]!.GetValue<string>(), s[1]!.GetValue<double>())).ToList();
        return new FrameMotion(steps, o["loops"]?.GetValue<bool>() ?? false);
    }

    static Skin VectorSkin(JsonObject input)
    {
        if (Str(input["skinFile"]) is { } file)
            return Skin.Parse(File.ReadAllText(Path.Combine(VectorFile.Directory, "..", "..", file)));
        return Skin.Parse(input["skin"]!.ToJsonString());
    }

    static FrameMotion Named(JsonObject input) => Str(input["name"]) switch
    {
        "menuIdle" => ClawdMotions.MenuIdle,
        "typing" => ClawdMotions.Typing,
        "screenIdle" => ClawdMotions.ScreenIdle,
        "wait" => ClawdMotions.Wait,
        "bow" => ClawdMotions.Bow,
        "doze" => ClawdMotions.Doze,
        "startled" => ClawdMotions.Startled,
        "dance" => ClawdMotions.Dance,
        "cheer" => ClawdMotions.Cheer(input["bounces"]!.GetValue<int>(), input["duration"]!.GetValue<double>()),
        "wave" => ClawdMotions.Wave(Str(input["gaze"]) == "left" ? Gaze.Left : Gaze.Right),
        "resting" => ClawdMotions.Resting(Str(input["mood"]) switch
        {
            "waiting" => RestingMood.Waiting,
            "dozing" => RestingMood.Dozing,
            _ => RestingMood.Content,
        }),
        var name => throw new InvalidOperationException("unknown motion " + name),
    };

    /// <summary>A fake wait that records each delay and keeps the wake until a <c>wake</c> step.</summary>
    static JsonArray Sequence(JsonArray steps)
    {
        var log = new JsonArray();
        var pending = new List<(int Id, Action Wake)>();
        var nextId = 0;
        FrameSequencer? sequencer = null;
        sequencer = new FrameSequencer(
            frame => log.Add(new JsonObject { ["show"] = frame }),
            (delay, wake) =>
            {
                var id = nextId++;
                pending.Add((id, wake));
                log.Add(new JsonObject { ["wait"] = delay });
                return () =>
                {
                    if (pending.RemoveAll(p => p.Id == id) > 0) log.Add(new JsonObject { ["cancel"] = true });
                };
            });
        foreach (var node in steps)
        {
            var step = node!.AsObject();
            if (step["play"] is { } play)
            {
                if (step["completion"]?.GetValue<bool>() != true) { sequencer.Play(Motion(play)); continue; }
                var then = step["thenPlay"] is { } t ? Motion(t) : null;
                sequencer.Play(Motion(play), () =>
                {
                    log.Add(new JsonObject { ["completed"] = true });
                    if (then is not null) sequencer.Play(then);
                });
            }
            else if (step.ContainsKey("wake"))
            {
                var first = pending[0];
                pending.RemoveAt(0);
                first.Wake();
            }
            else if (step.ContainsKey("finish")) sequencer.Finish();
            else if (step.ContainsKey("stop")) sequencer.Stop();
            else if (Str(step["hold"]) is { } frame) sequencer.Hold(frame);
            else if (step["dark"] is { } dark) sequencer.IsDark = dark.GetValue<bool>();
            else if (step.ContainsKey("check")) log.Add(new JsonObject { ["playing"] = sequencer.IsPlaying, ["pending"] = pending.Count });
            else throw new InvalidOperationException("unknown sequence step " + step.ToJsonString());
        }
        return log;
    }

    [Theory, MemberData(nameof(Cases))]
    public void Clawd(string name) => VectorFile.Check("clawd.json", name, input => Str(input["fn"]) switch
    {
        "motion" => MotionJson(Named(input)),
        "frameAt" => Motion(input["motion"]).FrameAt(input["elapsed"]!.GetValue<double>()),
        "wearing" => MotionJson(Motion(input["motion"]).Wearing(
            Str(input["hat"]) is { } hat ? Enum.Parse<Hat>(hat, ignoreCase: true) : null,
            input["available"]!.AsArray().Select(a => a!.GetValue<string>()).ToHashSet().Contains)),
        "sequence" => Sequence(input["steps"]!.AsArray()),
        "validate" => Validate(VectorSkin(input)),
        "stageRows" => new JsonArray(VectorSkin(input).StageRows(Str(input["frame"])!).Select(r => (JsonNode)r).ToArray()),
        "pixel" => Pixel(input),
        "hasStageFrame" => VectorSkin(input).HasStageFrame(Str(input["frame"])!),
        "bubbleParts" => BubbleParts(Str(input["format"])!),
        var op => throw new InvalidOperationException("unknown op " + op),
    });

    static JsonNode Validate(Skin skin)
    {
        try
        {
            skin.Validate();
            return "ok";
        }
        catch (SkinException e)
        {
            return new JsonObject { ["error"] = e.Code };
        }
    }

    static JsonNode Pixel(JsonObject input)
    {
        var skin = VectorSkin(input);
        var frame = Str(input["frame"])!;
        var stage = input["stage"]?.GetValue<bool>() ?? false;
        var bytes = stage ? skin.StageRgba(frame) : skin.Rgba(frame);
        var width = stage ? skin.StageWidth : skin.Width;
        var start = (input["y"]!.GetValue<int>() * width + input["x"]!.GetValue<int>()) * 4;
        return new JsonArray(bytes[start..(start + 4)].Select(b => (JsonNode)(int)b).ToArray());
    }

    static JsonNode BubbleParts(string format)
    {
        var (prefix, suffix) = BubbleText.Parts(format);
        return new JsonObject { ["prefix"] = prefix, ["suffix"] = suffix };
    }
}
