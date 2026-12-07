using System.Text.Json.Nodes;
using static Pinch.Core.Tests.Vectors.VectorJson;

namespace Pinch.Core.Tests.Vectors;

/// <summary>settings.json install/uninstall, compared as the exact text written (mac and windows cases).</summary>
public class InstallVectorTests
{
    public static TheoryData<string> Cases => VectorFile.Names("install.json", "mac", "windows");

    [Theory, MemberData(nameof(Cases))]
    public void Install(string name) => VectorFile.Check("install.json", name, Run);

    static JsonNode? SettingsText(Func<string> body)
    {
        try { return JsonValue.Create(body()); }
        catch (InstallerException e) { return new JsonObject { ["error"] = e.Code }; }
    }

    static JsonNode? Run(JsonObject input)
    {
        var windows = Str(input["platform"]) == "windows";
        var settings = input["settings"] switch
        {
            JsonObject nested => Run(nested)!.GetValue<string>(),
            JsonValue v => v.GetValue<string>(),
            _ => null,
        };
        var helper = Str(input["helper"]);
        var command = Str(input["command"]) ?? (helper is null ? null : windows ? HookInstaller.WindowsCommand(helper) : HookInstaller.MacCommand(helper));
        var marker = Str(input["marker"]) ?? (helper is null ? null : windows ? HookInstaller.WindowsCommand(helper) : HookInstaller.MacMarker(helper));
        JsonObject Entry() => windows ? HookInstaller.WindowsEntry(helper!) : HookInstaller.MacEntry(command!);
        var windowsLine = new WindowsStatusLineCommand(Str(input["userProfile"]) ?? "C:/Users/홍 길동");
        IStatusLineCommand line = windows ? windowsLine : new MacStatusLineCommand();
        var lineMarker = Str(input["marker"]) ?? (helper is null ? null : windows ? windowsLine.Marker(helper) : HookInstaller.MacMarker(helper));

        return Str(input["fn"]) switch
        {
            "roundTrip" => SettingsText(() => OrderedJson.Serialize(OrderedJson.TryParse(settings ?? "") ?? throw new InstallerException("invalidJSON"))),
            "installHooks" => SettingsText(() => HookInstaller.Install(settings, Entry())),
            "uninstallHooks" => SettingsText(() => HookInstaller.Uninstall(settings ?? "", marker ?? HookInstaller.Marker)),
            "hooksInstalled" => JsonValue.Create(HookInstaller.IsInstalled(settings ?? "", command ?? "")),
            "needsUpgrade" => JsonValue.Create(HookInstaller.NeedsUpgrade(settings ?? "", HookInstaller.MacMarker(helper!), HookInstaller.MacCommand(helper!))),
            "hookCommand" => JsonValue.Create(command),
            "installStatusLine" => SettingsText(() => StatusLineInstaller.Install(settings, helper!, line)),
            "uninstallStatusLine" => SettingsText(() => StatusLineInstaller.Uninstall(settings ?? "", lineMarker ?? "", line)),
            "statusLineInstalled" => JsonValue.Create(StatusLineInstaller.IsInstalled(settings ?? "", lineMarker ?? "", line)),
            "previousStatusLine" => StatusLineInstaller.Previous(settings ?? "", line) is { } p ? JsonValue.Create(p) : null,
            "previousCommand" => StatusLineInstaller.PreviousCommand(Str(input["argument"]) ?? "") is { } c ? JsonValue.Create(c) : null,
            "statusLineCommand" => JsonValue.Create(line.Build(helper!, Str(input["previous"]))),
            "health" => Camel(HealthCheck.Evaluate(settings, command ?? "")),
            var op => throw new InvalidOperationException("unknown op " + op),
        };
    }
}
