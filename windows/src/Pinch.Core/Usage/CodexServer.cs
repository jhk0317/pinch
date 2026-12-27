using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Pinch.Core;

/// <summary>Whether Codex will run Pinch's hooks. It skips a hook until the person trusts it (<c>/hooks</c>).</summary>
[JsonConverter(typeof(CamelEnum<CodexTrust>))]
public enum CodexTrust
{
    /// <summary>Codex didn't answer, or doesn't list the hooks.</summary>
    Unknown,
    Trusted, Untrusted, Disabled,
}

/// <summary>
/// Asks the person's own Codex, over its app server, how much of the plan is used and whether Pinch's hooks are trusted.
/// No model runs and Pinch reads no credentials. It takes about a second. Port of <c>CodexServer.swift</c>.
/// </summary>
public static class CodexServer
{
    public sealed record Reply(UsageReading? Usage, CodexTrust Trust);

    public const double Timeout = 15;
    const int HooksId = 2, UsageId = 3;

    /// <summary>The hooks of <c>hooks.json</c> apply everywhere: any folder that exists will do.</summary>
    static string AnyFolder => Path.GetPathRoot(Environment.SystemDirectory) is { Length: > 0 } root ? root : "/";

    static string Requests(string version) => string.Join("\n",
        new JsonObject { ["id"] = 1, ["method"] = "initialize", ["params"] = new JsonObject { ["clientInfo"] = new JsonObject { ["name"] = "pinch", ["version"] = version } } }.ToJsonString(),
        new JsonObject { ["method"] = "initialized" }.ToJsonString(),
        new JsonObject { ["id"] = HooksId, ["method"] = "hooks/list", ["params"] = new JsonObject { ["cwds"] = new JsonArray(AnyFolder) } }.ToJsonString(),
        new JsonObject { ["id"] = UsageId, ["method"] = "account/rateLimits/read" }.ToJsonString()) + "\n";

    static JsonElement? Member(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var e) ? e : null;

    static double? Number(JsonElement o, string name) =>
        Member(o, name) is { ValueKind: JsonValueKind.Number } e && e.TryGetDouble(out var value) && double.IsFinite(value) ? value : null;

    /// <summary>The windows are told apart by their length: up to a day is the session, longer is the week.</summary>
    public static UsageReading? ParseUsage(JsonElement message, DateTimeOffset now)
    {
        if (Member(message, "result") is not { } result || Member(result, "rateLimits") is not { } limits) return null;
        UsageWindow? session = null, weekly = null;
        foreach (var key in new[] { "primary", "secondary" })
        {
            if (Member(limits, key) is not { } window || Number(window, "usedPercent") is not { } used || Number(window, "windowDurationMins") is not { } minutes
                || Number(window, "resetsAt") is not { } resets) continue;
            var parsed = new UsageWindow(Math.Clamp(used, 0, 1000), UnixTime.FromSeconds(resets));
            if (minutes <= 24 * 60) session ??= parsed; else weekly ??= parsed;
        }
        return session is null && weekly is null ? null : new UsageReading(session, weekly, now);
    }

    public static CodexTrust ParseTrust(JsonElement message, string command)
    {
        if (Member(message, "result") is not { } result || Member(result, "data") is not { ValueKind: JsonValueKind.Array } data) return CodexTrust.Unknown;
        var ours = data.EnumerateArray().SelectMany(d => Member(d, "hooks") is { ValueKind: JsonValueKind.Array } hooks ? hooks.EnumerateArray().ToArray() : [])
            .Where(h => Member(h, "command") is { ValueKind: JsonValueKind.String } c && c.GetString() == command).ToList();
        if (ours.Count == 0) return CodexTrust.Unknown;
        if (ours.Any(h => !(Member(h, "trustStatus") is { ValueKind: JsonValueKind.String } status && status.GetString() is "trusted" or "managed"))) return CodexTrust.Untrusted;
        return ours.Any(h => Member(h, "enabled") is { ValueKind: JsonValueKind.False }) ? CodexTrust.Disabled : CodexTrust.Trusted;
    }

    /// <summary>null when Codex couldn't be run or didn't answer in time.</summary>
    /// <param name="codexHome"><c>CODEX_HOME</c> for it, when it isn't the default one.</param>
    /// <param name="command">Pinch's hook command (<see cref="HookInstaller.CodexCommand"/>).</param>
    public static async Task<Reply?> QueryAsync(string executable, string? codexHome, string command, string version, double timeoutSeconds = Timeout)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = AnyFolder,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        start.ArgumentList.Add("app-server");
        if (codexHome is null) start.Environment.Remove("CODEX_HOME"); else start.Environment["CODEX_HOME"] = codexHome;
        Process process;
        try { process = Process.Start(start) ?? throw new InvalidOperationException(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { return null; }
        using (process)
        using (var limit = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds)))
        {
            UsageReading? usage = null;
            var trust = CodexTrust.Unknown;
            var answered = new HashSet<int>();
            try
            {
                process.BeginErrorReadLine();   // drained, or a chatty Codex would block
                await process.StandardInput.WriteAsync(Requests(version).AsMemory(), limit.Token).ConfigureAwait(false);
                await process.StandardInput.FlushAsync(limit.Token).ConfigureAwait(false);
                while (answered.Count < 2 && await process.StandardOutput.ReadLineAsync(limit.Token).ConfigureAwait(false) is { } line)
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        var message = doc.RootElement;
                        if (Member(message, "method") is not null || Number(message, "id") is not { } id) continue;
                        if (id == HooksId) trust = ParseTrust(message, command);
                        if (id == UsageId) usage = ParseUsage(message, DateTimeOffset.Now);
                        if (id is HooksId or UsageId) answered.Add((int)id);
                    }
                    catch (JsonException) { }
                }
            }
            catch (Exception e) when (e is OperationCanceledException or IOException) { }
            finally
            {
                try { process.Kill(entireProcessTree: true); process.WaitForExit(2000); }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { }
            }
            return answered.Count == 0 ? null : new Reply(usage, trust);
        }
    }
}

/// <summary>
/// Where <c>codex</c> is on Windows: PATH, OpenAI's installer, npm, else the copy inside the VS Code extension (newest first).
/// </summary>
public static partial class CodexLocator
{
    /// <param name="extensions">The folders matching <c>&lt;an editor's extensions folder&gt;\openai.chatgpt-*</c>.</param>
    public static string? Find(IReadOnlyDictionary<string, string> environment, Func<string, bool> exists, Func<string, IReadOnlyList<string>> extensions)
    {
        string? Env(string name) => environment.TryGetValue(name, out var v) && v.Length > 0 ? v : null;
        var candidates = (Env("PATH") ?? Env("Path") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(dir => new[] { Join(dir.Trim('"'), "codex.exe"), Join(dir.Trim('"'), "codex.cmd") }).ToList();
        if (Env("LOCALAPPDATA") is { } local) candidates.Add(Join(local, @"Programs\OpenAI\Codex\bin\codex.exe"));
        if (Env("APPDATA") is { } roaming) candidates.Add(Join(roaming, @"npm\codex.cmd"));
        if (candidates.FirstOrDefault(exists) is { } installed) return installed;
        if (Env("USERPROFILE") is not { } profile) return null;
        return new[] { ".vscode", ".vscode-insiders", ".cursor", ".windsurf" }.SelectMany(editor => extensions(Join(profile, editor + @"\extensions")))
            .OrderByDescending(Version, Comparer<IReadOnlyList<int>>.Create(Compare))
            .SelectMany(dir => new[] { Join(dir, @"bin\windows-x86_64\codex.exe"), Join(dir, @"bin\windows-aarch64\codex.exe") })
            .FirstOrDefault(exists);
    }

    /// <summary>The Codex extensions installed in one editor's extensions folder.</summary>
    public static IReadOnlyList<string> Extensions(string folder)
    {
        try { return Directory.Exists(folder) ? Directory.GetDirectories(folder, "openai.chatgpt-*") : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Always with <c>\</c>: these are Windows paths, whatever runs the tests.</summary>
    static string Join(string folder, string rest) => folder.TrimEnd('\\') + "\\" + rest;

    static IReadOnlyList<int> Version(string folder) =>
        VersionPattern().Match(folder) is { Success: true } m ? m.Groups[1].Value.Split('.').Select(n => int.TryParse(n, out var v) ? v : 0).ToArray() : [];

    static int Compare(IReadOnlyList<int>? a, IReadOnlyList<int>? b)
    {
        foreach (var (x, y) in (a ?? []).Zip(b ?? []))
            if (x != y) return x.CompareTo(y);
        return (a?.Count ?? 0).CompareTo(b?.Count ?? 0);
    }

    [GeneratedRegex(@"openai\.chatgpt-([0-9.]+)")]
    private static partial Regex VersionPattern();
}
