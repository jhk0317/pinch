namespace Pinch.Core.Tests;

/// <summary>The saved state (state.json): the Mac app's format, so its fixture loads here too.</summary>
public sealed class SnapshotTests : IDisposable
{
    readonly string path = Path.Combine(Path.GetTempPath(), $"pinch-snap-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(path);

    static string Fixture(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "Tests", "NotifierCoreTests", "Fixtures", name);
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException(name);
    }

    [Fact]
    public void AStateFileFromVersion010StillLoads()
    {
        var loaded = Snapshot.Load(Fixture("state-v0.1.0.json"))!;
        Assert.Equal(SessionState.Done, loaded.Store.Sessions["s1"].State);
        Assert.Equal(4242, loaded.Store.Sessions["s1"].Origin.ClaudePid);
        Assert.Equal(SessionState.Waiting, loaded.Store.Sessions["s2"].State);
        Assert.Equal(["s1"], loaded.Attention.Lines.Select(l => l.SessionId));
        Assert.True(loaded.Attention.HasPendingWork && loaded.LastEventAt is not null);
        Assert.Equal(new UsageMonitor(), loaded.Usage);
    }

    [Fact]
    public void RoundTripsWithoutOverlayState()
    {
        var store = new SessionStore();
        store.Apply(new HookEvent { Ts = 1, Event = "Stop", SessionId = "s1", Cwd = "/a", Origin = new Origin { Entrypoint = "cli" } }, 5);
        var center = new AttentionCenter();
        center.Handle([new StoreEffect.Raise("s1", AlertKind.Done, UnixTime.FromSeconds(1))], new AppPreferences(), UnixTime.FromSeconds(2), false, false, _ => false);
        var usage = new UsageMonitor();
        usage.Observe(new UsageReading(new UsageWindow(85, UnixTime.FromSeconds(18_000)), null, UnixTime.FromSeconds(100)), [80, 100], [80, 100]);
        new Snapshot(store, center, UnixTime.FromSeconds(123), usage).Save(path);
        var loaded = Snapshot.Load(path)!;
        Assert.Equal(store.ToJson(), loaded.Store.ToJson());
        Assert.Equal(center.Lines, loaded.Attention.Lines);
        Assert.False(loaded.Attention.IsOut);
        Assert.Equal(UnixTime.FromSeconds(123), loaded.LastEventAt);
        Assert.Equal(usage, loaded.Usage);
    }

    /// <summary>The background task ids, and those at the user's last prompt, survive a restart, so a dev server
    /// running before it still counts as carried over (Mac spec §3, 2026-12-07).</summary>
    [Fact]
    public void BackgroundTaskIdsSurviveARestart()
    {
        var origin = new Origin { Entrypoint = "cli" };
        HookEvent Prompt(double ts) => new() { Ts = ts, Event = "UserPromptSubmit", SessionId = "s1", Cwd = "/a", Prompt = "go", Origin = origin };
        HookEvent Stop(double ts) => new() { Ts = ts, Event = "Stop", SessionId = "s1", Cwd = "/a", BackgroundTaskCount = 1, BackgroundTaskIds = ["S"], SessionCronCount = 0, Origin = origin };
        var store = new SessionStore();
        store.Apply(Prompt(1000), 5);
        store.Apply(Stop(1010), 5);
        store.Apply(Prompt(1100), 5);
        new Snapshot(store, new AttentionCenter()).Save(path);
        var loaded = Snapshot.Load(path)!.Store;
        Assert.Equal([new StoreEffect.Raise("s1", AlertKind.Done, UnixTime.FromSeconds(1110))], loaded.Apply(Stop(1110), 5));
    }

    [Fact]
    public void GarbageOrMissingIsNull()
    {
        File.WriteAllText(path, "garbage");
        Assert.Null(Snapshot.Load(path));
        Assert.Null(Snapshot.Load(path + ".missing"));
    }
}
