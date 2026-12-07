using Microsoft.Win32;
using Pinch.Core;

namespace Pinch.App;

/// <summary>
/// "Open at login" (Mac <c>LoginItem.swift</c>): a value under <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>
/// that starts this exe with <c>--login</c>. A development copy (<c>NOTIFIER_ROOT</c> set) uses its own value name, so
/// it never touches the real one.
/// </summary>
public sealed class LoginItem(string valueName, string exePath)
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string RealName = "Pinch";
    public const string DevName = "Pinch (dev)";

    public string ValueName { get; } = valueName;
    public string ExePath { get; } = exePath;

    public static LoginItem For(IReadOnlyDictionary<string, string> env, string exePath) =>
        new(string.IsNullOrEmpty(env.GetValueOrDefault(AppPaths.RootOverrideKey)) ? RealName : DevName, exePath);

    /// <summary>The value is there and starts this exe.</summary>
    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return LoginItemValue.IsOurs(key?.GetValue(ValueName) as string, ExePath);
        }
    }

    public void Set(bool enabled)
    {
        if (enabled) Enable();
        else Disable();
    }

    public void Enable()
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        key.SetValue(ValueName, LoginItemValue.For(ExePath), RegistryValueKind.String);
    }

    /// <summary>Removes the value if it is there (also an old one pointing at a moved exe): "Open at login" off, and uninstall.</summary>
    public void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key?.GetValue(ValueName) is not null) key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
