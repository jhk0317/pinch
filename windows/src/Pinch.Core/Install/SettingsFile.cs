using System.Globalization;
using System.Text;

namespace Pinch.Core;

/// <summary>A settings.json as read: its text with <c>\n</c> line ends, and how the file itself was written.</summary>
public sealed record SettingsText(string Text, string NewLine, bool HadBom);

/// <summary>
/// Claude Code's settings.json on disk (Mac spec §6.4, Windows spec §6.3). Reads a UTF-8 BOM and CRLF line
/// ends; writes back the same line ends, no BOM, after a timestamped backup, through an atomic replace.
/// </summary>
public sealed class SettingsFile(string path)
{
    public string Path { get; } = path;

    /// <summary>Where the file really is: a symlinked settings.json is written through, not replaced (like the Mac).</summary>
    string Target => File.Exists(Path) && File.ResolveLinkTarget(Path, returnFinalTarget: true) is { } target ? target.FullName : Path;

    static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>null when there is no file.</summary>
    public SettingsText? Read()
    {
        if (!File.Exists(Path)) return null;
        var bytes = File.ReadAllBytes(Target);
        var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        string text;
        try { text = Utf8.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0)); }
        catch (DecoderFallbackException) { throw new InstallerException("invalidJSON"); }
        var crlf = text.Contains("\r\n", StringComparison.Ordinal);
        return new SettingsText(crlf ? text.Replace("\r\n", "\n") : text, crlf ? "\r\n" : "\n", bom);
    }

    /// <summary>Writes <paramref name="text"/> (with <c>\n</c> line ends) in the file's own line ends; returns the backup, if any.</summary>
    public string? Write(string text, SettingsText? previous, DateTimeOffset now)
    {
        var target = Target;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(target))!);
        string? backup = null;
        if (File.Exists(target))
        {
            backup = UniqueBackupPath(target, now);
            File.Copy(target, backup);
        }
        var newLine = previous?.NewLine ?? "\n";
        var output = newLine == "\n" ? text : text.Replace("\n", newLine);
        AtomicFile.Write(target, Utf8.GetBytes(output));
        return backup;
    }

    static string UniqueBackupPath(string target, DateTimeOffset now)
    {
        var stamp = now.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var baseName = $"{target}.bak-{stamp}";
        var candidate = baseName;
        for (var n = 2; File.Exists(candidate); n++) candidate = $"{baseName}-{n}";
        return candidate;
    }
}
