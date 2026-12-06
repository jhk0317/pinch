namespace Pinch.Core;

/// <summary>
/// The rendered variants of a sound on Windows: <c>&lt;Sounds&gt;/&lt;id&gt;/done-N.wav</c> and <c>wait-N.wav</c>
/// (built by <c>tools/sounds/render.mjs --wav</c>). Playback picks one at random. The Windows counterpart of
/// <c>SoundCatalog.variants</c>, which lists the Mac's <c>.caf</c> files.
/// </summary>
public static class SoundFiles
{
    public static IReadOnlyList<string> Variants(string soundsDir, string soundId, AlertKind kind)
    {
        var id = SoundCatalog.All.Contains(soundId) ? soundId : SoundCatalog.DefaultId;
        var folder = Path.Combine(soundsDir, id);
        if (!Directory.Exists(folder)) return [];
        var prefix = kind == AlertKind.Done ? "done-" : "wait-";
        return Directory.EnumerateFiles(folder, "*.wav")
            .Where(f => Path.GetFileName(f).StartsWith(prefix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();
    }
}
