namespace Pinch.Core.Tests;

public sealed class EventSpoolTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("pinch-spool-").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    static HookEvent Event(double ts, string session) =>
        new() { Ts = ts, Event = "Stop", SessionId = session, Origin = new Origin { Entrypoint = "cli" } };

    [Fact]
    public void RoundTripsThroughSpool()
    {
        var spool = new EventSpool(dir);
        spool.Write(Event(20, "b"));
        spool.Write(Event(10, "a"));
        var drained = spool.Drain();
        Assert.Equal(["a", "b"], drained.Select(e => e.SessionId));
        Assert.Equal("cli", drained[0].Origin.Entrypoint);
        Assert.Empty(spool.Drain());
    }

    [Fact]
    public void DrainSkipsTemporaryFiles()
    {
        var spool = new EventSpool(dir);
        File.WriteAllText(Path.Combine(dir, ".tmp-00000000000000000001-0000000001-000001.json"), "{\"v\":1,");
        File.WriteAllText(Path.Combine(dir, "00000000000000000002-0000000001-000002.json"), "{ not an event");
        spool.Write(Event(30, "c"));
        Assert.Equal(["c"], spool.Drain().Select(e => e.SessionId));
        Assert.True(File.Exists(Path.Combine(dir, ".tmp-00000000000000000001-0000000001-000001.json")), "a file still being written stays");
        Assert.False(File.Exists(Path.Combine(dir, "00000000000000000002-0000000001-000002.json")), "an undecodable event is dropped");
    }

    [Fact]
    public void AFullSpoolRefusesNewEvents()
    {
        var spool = new EventSpool(dir, capacity: 2);
        spool.Write(Event(1, "a"));
        spool.Write(Event(2, "b"));
        Assert.Throws<SpoolFullException>(() => spool.Write(Event(3, "c")));
    }

    [Fact]
    public void FileNamesSortInWriteOrder()
    {
        var a = EventSpool.FileName(Event(1795877716.25, "a"));
        var b = EventSpool.FileName(Event(1795877716.5, "b"));
        Assert.Matches(@"^\d{20}-\d{10}-\d{6}\.json$", a);
        Assert.True(string.CompareOrdinal(a, b) < 0);
    }
}

public class AppPathsTests
{
    [Fact]
    public void PathsFromHelperLocation()
    {
        var helper = Path.Combine(Path.GetTempPath(), "r oot", "bin", AppPaths.HelperFileName);
        var p = AppPaths.FromHelper(helper);
        Assert.Equal(Path.Combine(Path.GetTempPath(), "r oot"), p.Root);
        Assert.Equal(Path.Combine(p.Root, "events"), p.Events);
        Assert.Equal(helper, p.HelperExecutable);
        Assert.Equal("state.json", Path.GetFileName(p.StateFile));
        Assert.Equal("usage.json", Path.GetFileName(p.UsageFile));
        Assert.Equal("statusline.json", Path.GetFileName(p.StatusLineConfig));
    }

    [Fact]
    public void RootOverride() =>
        Assert.Equal("/tmp/x", AppPaths.Default(new Dictionary<string, string> { ["NOTIFIER_ROOT"] = "/tmp/x" }).Root);

    [Fact]
    public void DefaultRootIsLocalAppData() =>
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pinch"),
            AppPaths.Default(new Dictionary<string, string>()).Root);
}

public sealed class RemoveOwnedItemsTests : IDisposable
{
    readonly string root = Path.Combine(Directory.CreateTempSubdirectory("pinch-root-").FullName, "Pinch");

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(root)!, recursive: true);

    AppPaths Populated()
    {
        var p = new AppPaths(root);
        Directory.CreateDirectory(p.Bin);
        Directory.CreateDirectory(p.Events);
        foreach (var f in new[] { p.HelperExecutable, p.StateFile, p.LockFile, p.UsageFile, p.StatusLineConfig, Path.Combine(p.Events, "x.json") })
            File.WriteAllText(f, "x");
        return p;
    }

    [Fact]
    public void RemovingDataDeletesWhatPinchWroteAndTheEmptyFolder()
    {
        Populated().RemoveOwnedItems();
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void RemovingDataNeverTouchesFilesPinchDidNotWrite()
    {
        var p = Populated();
        var mine = Path.Combine(root, "notes.txt");
        File.WriteAllText(mine, "keep");
        p.RemoveOwnedItems();
        Assert.True(File.Exists(mine));
        Assert.Equal(["notes.txt"], Directory.GetFileSystemEntries(root).Select(Path.GetFileName));
    }

    [Fact]
    public void RemovingDataThatIsAlreadyGoneIsFine() => new AppPaths(root).RemoveOwnedItems();
}
