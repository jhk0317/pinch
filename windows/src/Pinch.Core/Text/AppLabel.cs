namespace Pinch.Core;

/// <summary>Where a session runs, for the menu's right-hand column (the Windows counterpart of the Mac's <c>KnownApp.label</c>).</summary>
public static class AppLabel
{
    public static string For(Origin origin)
    {
        if (!string.IsNullOrEmpty(origin.WslDistro)) return "WSL · " + origin.WslDistro;
        if (!string.IsNullOrEmpty(origin.WtSession)) return "Windows Terminal";
        if (origin.TermProgram == "vscode") return "VS Code";
        return "Claude Code";
    }
}
