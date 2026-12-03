using System.Text.Json.Nodes;
using static Pinch.Core.Tests.Vectors.VectorJson;

namespace Pinch.Core.Tests.Vectors;

public class EventVectorTests
{
    public static TheoryData<string> Cases => VectorFile.Names("hook-payload.json");

    [Theory, MemberData(nameof(Cases))]
    public void HookPayloadCase(string name) => VectorFile.Check("hook-payload.json", name, input =>
    {
        switch (Str(input["fn"]))
        {
            case "make":
                var env = input["env"]!.AsObject().ToDictionary(p => p.Key, p => p.Value!.GetValue<string>());
                try
                {
                    var e = HookPayload.MakeEvent(Bytes(input["payload"]!), env, input["claudePID"]?.GetValue<int>(),
                        Str(input["tty"]), Time(input["now"]));
                    return JsonNode.Parse(e.ToJson());
                }
                catch (HookPayloadException error)
                {
                    return new JsonObject { ["error"] = error.Code };
                }
            case "decode":
                return JsonNode.Parse(HookEvent.FromJson(Bytes(input["json"]!))!.ToJson());
            case "interactive":
                return JsonValue.Create(Interactivity.IsInteractive(Origin.FromJson(Bytes(input["origin"]!))));
            case var op:
                throw new InvalidOperationException("unknown op " + op);
        }
    });
}
