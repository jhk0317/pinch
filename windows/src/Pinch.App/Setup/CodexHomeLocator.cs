using System.IO;
using Pinch.Core;

namespace Pinch.App;

/// <summary>
/// Which folder Codex keeps its files in: <c>NOTIFIER_CODEX_HOME</c> (tests) &gt; the user's choice in Settings &gt;
/// <c>CODEX_HOME</c> (Pinch's own environment, else the user environment) &gt; <c>%USERPROFILE%\.codex</c>. Pinch's hooks go
/// into its <c>hooks.json</c>; <c>config.toml</c> is never changed and <c>auth.json</c> never read.
/// </summary>
public static class CodexHomeLocator
{
    public const string OverrideKey = "NOTIFIER_CODEX_HOME";
    public const string HooksFile = "hooks.json";

    /// <param name="userVariable"><c>CODEX_HOME</c> in the user environment (<see cref="ClaudeSettingsLocator.UserVariable"/>).</param>
    public static string Folder(IReadOnlyDictionary<string, string> env, AppPreferences? prefs, string? userVariable) =>
        CodexConfig.Home(new[] { env.GetValueOrDefault(OverrideKey), prefs?.CodexHome, env.GetValueOrDefault("CODEX_HOME"), userVariable }
            .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)), ClaudeSettingsLocator.Home(env));

    public static string Standard(IReadOnlyDictionary<string, string> env) => CodexConfig.Home(null, ClaudeSettingsLocator.Home(env));

    /// <summary>Set when <c>NOTIFIER_CODEX_HOME</c> points at a test folder: then only that one is ever changed.</summary>
    public static bool UsesTestOverride(IReadOnlyDictionary<string, string> env) => !string.IsNullOrWhiteSpace(env.GetValueOrDefault(OverrideKey));

    /// <summary>The <c>codex</c> program, or null. Reads folders: not for the UI thread every second.</summary>
    public static string? Program(IReadOnlyDictionary<string, string> env) => CodexLocator.Find(env, File.Exists, CodexLocator.Extensions);
}
