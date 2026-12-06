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

    public JsonObject ToJson() => new()
    {
        ["taskbarStyle"] = TaskbarStyle == TaskbarStyle.Compact ? "compact" : "detailed",
        ["wslHookDistros"] = new JsonArray([.. WslHookDistros.Select(d => (JsonNode?)JsonValue.Create(d))]),
    };

    public static WindowsPreferences FromJson(JsonNode? node) => new()
    {
        TaskbarStyle = node?["taskbarStyle"]?.GetValue<string>() == "compact" ? TaskbarStyle.Compact : TaskbarStyle.Detailed,
        WslHookDistros = node?["wslHookDistros"] is JsonArray distros
            ? [.. distros.Select(d => d is JsonValue v && v.TryGetValue<string>(out var name) ? name : null).OfType<string>()]
            : [],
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
