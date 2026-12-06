namespace Pinch.Core.Tests;

public sealed class SoundFilesTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "pinch-sounds-" + Guid.NewGuid().ToString("N"));

    public SoundFilesTests()
    {
        foreach (var id in new[] { "babble", "thock" })
        {
            Directory.CreateDirectory(Path.Combine(dir, id));
            foreach (var kind in new[] { "done", "wait" })
                for (var n = 4; n >= 1; n--) File.WriteAllBytes(Path.Combine(dir, id, $"{kind}-{n}.wav"), [0]);
        }
        File.WriteAllBytes(Path.Combine(dir, "thock", "done-1.caf"), [0]);
    }

    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Fact]
    public void DoneVariantsAreTheDoneWavsInOrder()
    {
        var files = SoundFiles.Variants(dir, "thock", AlertKind.Done);
        Assert.Equal(["done-1.wav", "done-2.wav", "done-3.wav", "done-4.wav"], files.Select(Path.GetFileName));
    }

    [Fact]
    public void WaitingUsesTheWaitFiles() =>
        Assert.All(SoundFiles.Variants(dir, "thock", AlertKind.Waiting), f => Assert.StartsWith("wait-", Path.GetFileName(f)));

    [Fact]
    public void UnknownSoundFallsBackToTheDefault() =>
        Assert.All(SoundFiles.Variants(dir, "no-such-sound", AlertKind.Done), f => Assert.Equal("babble", Path.GetFileName(Path.GetDirectoryName(f))));

    [Fact]
    public void MissingFolderGivesNothing() =>
        Assert.Empty(SoundFiles.Variants(Path.Combine(dir, "nowhere"), "babble", AlertKind.Done));
}
