using Microsoft.Win32;
using Pinch.Core;

namespace Pinch.App;

/// <summary>
/// Which Claude Code settings file Pinch uses (Plan 4 Global Constraints, Mac <c>HookSetup.init</c> and
/// <c>ClaudeConfigLocator</c>): <c>NOTIFIER_CLAUDE_SETTINGS</c> &gt; the <c>claudeSettingsPath</c> preference &gt;
/// <c>CLAUDE_CONFIG_DIR</c> (Pinch's own environment, else the user environment) &gt; <c>%USERPROFILE%\.claude\settings.json</c>.
/// </summary>
public static class ClaudeSettingsLocator
{
    public const string OverrideKey = "NOTIFIER_CLAUDE_SETTINGS";

    public static string Path(IReadOnlyDictionary<string, string> env, AppPreferences? prefs) =>
        Path(env, prefs, UserConfigDir());

    public static string Path(IReadOnlyDictionary<string, string> env, AppPreferences? prefs, string? userConfigDir) =>
        ClaudeSettingsPaths.Choose(env.GetValueOrDefault(OverrideKey), prefs?.ClaudeSettingsPath,
            env.GetValueOrDefault("CLAUDE_CONFIG_DIR"), userConfigDir, Home(env));

    /// <summary>Set when <c>NOTIFIER_CLAUDE_SETTINGS</c> points at a test file: then only that file is ever changed.</summary>
    public static bool UsesTestOverride(IReadOnlyDictionary<string, string> env) =>
        !string.IsNullOrWhiteSpace(env.GetValueOrDefault(OverrideKey));

    /// <summary><c>%USERPROFILE%\.claude\settings.json</c>.</summary>
    public static string Standard(IReadOnlyDictionary<string, string> env) => ClaudeConfig.SettingsPath(null, Home(env));

    public static string Home(IReadOnlyDictionary<string, string> env) =>
        env.GetValueOrDefault("USERPROFILE") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>
    /// <c>CLAUDE_CONFIG_DIR</c> as the user set it (<c>HKCU\Environment</c>, expanded): a terminal opened after it was
    /// set sees it, but Pinch, started earlier or by the login item, may not have it in its own environment.
    /// </summary>
    public static string? UserConfigDir() => UserVariable("CLAUDE_CONFIG_DIR");

    /// <summary>A variable of the user environment (as <see cref="UserConfigDir"/>), or null.</summary>
    public static string? UserVariable(string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey("Environment");
            return key?.GetValue(name) is string value && value.Trim().Length > 0
                ? Environment.ExpandEnvironmentVariables(value.Trim())
                : null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            Log.Write("could not read the user environment: " + e.Message);
            return null;
        }
    }
}
