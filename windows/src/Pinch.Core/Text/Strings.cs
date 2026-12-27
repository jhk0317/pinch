using System.Globalization;
using System.Text;

namespace Pinch.Core;

/// <summary>
/// The app's words, read from the Mac's <c>Resources/&lt;lang&gt;.lproj/Localizable.strings</c> (the single
/// source, Windows spec §6.6). Korean when the UI language is Korean, else English; a key missing in Korean
/// falls back to English, then to the key itself. Formats use the Mac's specifiers (<c>%@</c>, <c>%d</c>,
/// <c>%1$@</c>, <c>%%</c>).
/// </summary>
public sealed class Strings
{
    readonly IReadOnlyDictionary<string, string> primary;
    readonly IReadOnlyDictionary<string, string> english;

    public string Language { get; }

    Strings(IReadOnlyDictionary<string, string> primary, IReadOnlyDictionary<string, string> english, string language)
    {
        this.primary = primary;
        this.english = english;
        Language = language;
    }

    public static Strings Load(string resourcesDir, CultureInfo uiCulture)
    {
        var language = uiCulture.TwoLetterISOLanguageName == "ko" ? "ko" : "en";
        string Read(string lang)
        {
            var path = Path.Combine(resourcesDir, lang + ".lproj", "Localizable.strings");
            return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "";
        }
        return Parse(Read(language), language == "en" ? "" : Read("en"), language);
    }

    /// <summary>From the text of the chosen language's file and of the English one.</summary>
    public static Strings Parse(string primaryText, string englishText, string language) =>
        new(ParseTable(primaryText), ParseTable(englishText), language);

    public string T(string key) =>
        primary.TryGetValue(key, out var value) ? value : english.TryGetValue(key, out var en) ? en : key;

    public string F(string key, params object[] args) => Format(T(key), args);

    /// <summary>The words for a tool: Codex has its own under <c>&lt;key&gt;.codex</c>.</summary>
    public static string Key(string key, Agent agent) => agent == Agent.Codex ? key + ".codex" : key;

    public string T(string key, Agent agent) => T(Key(key, agent));

    /// <summary>The words for the tools in use: Claude Code's, Codex's, or both's (<c>&lt;key&gt;.both</c>).</summary>
    public string T(string key, IReadOnlyList<Agent> tools) => tools.Count > 1 ? T(key + ".both") : T(key, tools[0]);

    /// <summary>A product name, the same in every language.</summary>
    public static string Name(Agent agent) => agent == Agent.Codex ? "Codex" : "Claude Code";

    /// <summary>Fills a Mac format: <c>%@</c> and <c>%d</c> (also <c>%ld</c>) take the next argument, <c>%2$@</c> a numbered one.</summary>
    public static string Format(string format, params object[] args)
    {
        var sb = new StringBuilder();
        var next = 0;
        for (var i = 0; i < format.Length; i++)
        {
            if (format[i] != '%' || i + 1 >= format.Length)
            {
                sb.Append(format[i]);
                continue;
            }
            var j = i + 1;
            if (format[j] == '%') { sb.Append('%'); i = j; continue; }
            int? position = null;
            var digits = j;
            while (digits < format.Length && char.IsAsciiDigit(format[digits])) digits++;
            if (digits > j && digits < format.Length && format[digits] == '$')
            {
                position = int.Parse(format.AsSpan(j, digits - j), CultureInfo.InvariantCulture) - 1;
                j = digits + 1;
            }
            while (j < format.Length && format[j] == 'l') j++;
            if (j >= format.Length || (format[j] != '@' && format[j] != 'd'))
            {
                sb.Append(format[i]);
                continue;
            }
            var index = position ?? next++;
            if (index >= 0 && index < args.Length) sb.Append(Convert.ToString(args[index], CultureInfo.CurrentCulture));
            i = j;
        }
        return sb.ToString();
    }

    /// <summary>Reads <c>"key" = "value";</c> pairs, skipping <c>/* */</c> and <c>//</c> comments.</summary>
    static Dictionary<string, string> ParseTable(string text)
    {
        var table = new Dictionary<string, string>(StringComparer.Ordinal);
        var i = 0;
        string? key = null;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? text.Length : end + 2;
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                var end = text.IndexOf('\n', i);
                i = end < 0 ? text.Length : end + 1;
            }
            else if (c == '"')
            {
                var value = ReadQuoted(text, ref i);
                if (key is null) key = value;
                else
                {
                    table[key] = value;
                    key = null;
                }
            }
            else if (c == ';')
            {
                key = null;
                i++;
            }
            else i++;
        }
        return table;
    }

    static string ReadQuoted(string text, ref int i)
    {
        var sb = new StringBuilder();
        i++;
        while (i < text.Length && text[i] != '"')
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i++;
                sb.Append(text[i] switch { 'n' => '\n', 't' => '\t', 'r' => '\r', var other => other });
            }
            else sb.Append(text[i]);
            i++;
        }
        i++;
        return sb.ToString();
    }
}
