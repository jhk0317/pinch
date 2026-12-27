using System.Runtime.InteropServices;
using System.Windows;
using Pinch.Core;

namespace Pinch.App;

/// <summary>What only the person can do: tell Codex to trust Pinch's hooks (the Mac's <c>TrustSteps</c>).</summary>
public static class CodexTrustSteps
{
    public const string Command = "/hooks";

    public static string Text(Strings s) =>
        string.Join("\n", new[] { s.T("codex.trust.step1"), s.T("codex.trust.step2.windows"), s.T("codex.trust.step3") }.Select((step, i) => $"{i + 1}. {step}"));

    /// <summary>False while another program holds the clipboard.</summary>
    public static bool Copy()
    {
        try
        {
            Clipboard.SetText(Command);
            return true;
        }
        catch (ExternalException) { return false; }
    }
}
