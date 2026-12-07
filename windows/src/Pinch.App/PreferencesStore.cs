using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pinch.Core;

namespace Pinch.App;

/// <summary>Windows-only preferences (the Mac has no taskbar).</summary>
public sealed class WindowsPreferences
{
    public TaskbarStyle TaskbarStyle { get; set; } = TaskbarStyle.Detailed;
    /// <summary>The WSL distros with Pinch's hooks as last looked at (<see cref="WslStatus.RememberHookDistros"/>).</summary>
    public IReadOnlyList<string> WslHookDistros { get; set; } = [];
    /// <summary>Updates (Settings › About › Updates; the Mac keeps these in Sparkle's defaults): both on by default.</summary>
    public bool ChecksForUpdates { get; set; } = true;
    public bool InstallsUpdates { get; set; } = true;
    /// <summary>The last update check, done or failed (the next automatic one is a day after it).</summary>
    public DateTimeOffset? LastUpdateCheck { get; set; }
    /// <summary>Set right before Pinch runs an update's installer (the Mac's <c>updateRelaunchMarkedAt</c>).</summary>
    public DateTimeOffset? UpdateRelaunchMarkedAt { get; set; }
    /// <summary>
    /// The update last downloaded and verified, and since when (its day's patience, <c>QuietInstall.Patience</c>, counts
    /// across relaunches); cleared once that version is installed or nothing newer is offered, replaced by a newer one.
    /// </summary>
    public string? UpdateReadyVersion { get; set; }
    public DateTimeOffset? UpdateReadySince { get; set; }

    public JsonObject ToJson()
    {
        var json = new JsonObject
        {
            ["taskbarStyle"] = TaskbarStyle switch { TaskbarStyle.Compact => "compact", TaskbarStyle.TrayOnly => "trayOnly", _ => "detailed" },
            ["wslHookDistros"] = new JsonArray([.. WslHookDistros.Select(d => (JsonNode?)JsonValue.Create(d))]),
            ["checksForUpdates"] = ChecksForUpdates,
            ["installsUpdates"] = InstallsUpdates,
        };
        if (LastUpdateCheck is { } checkedAt) json["lastUpdateCheck"] = checkedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        if (UpdateRelaunchMarkedAt is { } mark) json["updateRelaunchMarkedAt"] = mark.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        if (UpdateReadyVersion is { } ready && UpdateReadySince is { } since)
        {
            json["updateReadyVersion"] = ready;
            json["updateReadySince"] = since.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        }
        return json;
    }

    static bool Flag(JsonNode? node, bool fallback) => node is JsonValue v && v.TryGetValue<bool>(out var b) ? b : fallback;

    static DateTimeOffset? Date(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var text)
        && DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var at)
            ? at : null;

    public static WindowsPreferences FromJson(JsonNode? node) => new()
    {
        TaskbarStyle = (node?["taskbarStyle"] as JsonValue)?.TryGetValue<string>(out var style) == true
            ? style switch { "compact" => TaskbarStyle.Compact, "trayOnly" => TaskbarStyle.TrayOnly, _ => TaskbarStyle.Detailed }
            : TaskbarStyle.Detailed,
        WslHookDistros = node?["wslHookDistros"] is JsonArray distros
            ? [.. distros.Select(d => d is JsonValue v && v.TryGetValue<string>(out var name) ? name : null).OfType<string>()]
            : [],
        ChecksForUpdates = Flag(node?["checksForUpdates"], true),
        InstallsUpdates = Flag(node?["installsUpdates"], true),
        LastUpdateCheck = Date(node?["lastUpdateCheck"]),
        UpdateRelaunchMarkedAt = Date(node?["updateRelaunchMarkedAt"]),
        UpdateReadyVersion = node?["updateReadyVersion"] is JsonValue rv && rv.TryGetValue<string>(out var readyVersion) ? readyVersion : null,
        UpdateReadySince = Date(node?["updateReadySince"]),
    };
}

/// <summary>
/// <c>&lt;root&gt;\preferences.json</c> = <c>{"app": &lt;AppPreferences, the Mac's keys&gt;, "windows": {...}}</c>.
/// A broken or missing file gives the defaults. Written atomically on every change.
/// </summary>
public sealed class PreferencesStore
{
    readonly string path;

    /// <summary>preferences.json (uninstall deletes it).</summary>
    public string FilePath => path;
    public AppPreferences Value { get; private set; } = new();
    public WindowsPreferences Windows { get; private set; } = new();
    public event Action? Changed;

    public PreferencesStore(string path)
    {
        this.path = path;
        try
        {
            if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject root)
            {
                if (root["app"] is JsonObject app) Value = AppPreferences.FromJson(Encoding.UTF8.GetBytes(app.ToJsonString()));
                Windows = WindowsPreferences.FromJson(root["windows"]);
            }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Write("preferences unreadable, using defaults: " + e.Message);
        }
    }

    public void Update(Action<AppPreferences> change)
    {
        change(Value);
        Save();
    }

    public void UpdateWindows(Action<WindowsPreferences> change)
    {
        change(Windows);
        Save();
    }

    void Save()
    {
        try
        {
            var root = new JsonObject { ["app"] = JsonNode.Parse(Value.ToJson()), ["windows"] = Windows.ToJson() };
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.Write(path, Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("could not save preferences: " + e.Message);
        }
        Changed?.Invoke();
    }
}
