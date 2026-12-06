namespace Pinch.Core;

/// <summary>The ten sounds (Mac spec §5.6). Each has <c>done</c> and <c>wait</c> variants; playback picks one at random.</summary>
public static class SoundCatalog
{
    public static readonly IReadOnlyList<string> All =
        ["babble", "thock", "marble", "clicky", "typewriter", "chip", "kalimba", "drop", "knock", "pen"];

    public const string DefaultId = "babble";

    /// <summary>Localizable.strings key of a sound's display name.</summary>
    public static string NameKey(string id) => "sound." + id;
}
