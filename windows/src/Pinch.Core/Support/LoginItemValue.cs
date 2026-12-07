namespace Pinch.Core;

/// <summary>The <c>HKCU\...\Run</c> value that starts Pinch at sign-in.</summary>
public static class LoginItemValue
{
    public static string For(string exePath) => $"\"{exePath}\" --login";

    /// <summary>True when <paramref name="value"/> starts this exe (any case: Windows paths are case-insensitive).</summary>
    public static bool IsOurs(string? value, string exePath) =>
        value is not null && value.Equals(For(exePath), StringComparison.OrdinalIgnoreCase);
}
