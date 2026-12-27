namespace Pinch.Core.Tests;

/// <summary>
/// Alerts of sessions in VS Code and the Claude desktop app always show, and go once the person has used that window
/// after they appeared (the desktop app's with the session's chat on screen: <see cref="DesktopChatsTests"/>).
/// </summary>
public class UsedWindowTests
{
    static readonly DateTimeOffset T0 = DateTimeOffset.FromUnixTimeSeconds(1_000_000);
    static readonly Func<string, bool> NotLooking = _ => false;

    static AttentionCenter Alerting(AppPreferences prefs)
    {
        var center = new AttentionCenter();
        center.Handle([new StoreEffect.Raise("s", AlertKind.Done, T0)], prefs, T0, false, false, NotLooking);
        return center;
    }

    [Fact]
    public void AnAlertGoesOnceItsWindowWasUsed()
    {
        var prefs = new AppPreferences();
        var center = Alerting(prefs);
        Assert.True(center.IsOut);
        var commands = center.Tick(prefs, T0.AddSeconds(5), false, NotLooking, (id, _) => id == "s");
        Assert.Equal([new PresentationCommand.ReturnToMenuBar(ReturnReason.Acknowledged)], commands);
        Assert.Empty(center.Lines);
        Assert.Equal(["s"], center.TakeAcknowledged());
    }

    [Fact]
    public void OnlyTheUsedWindowsAlertGoes()
    {
        var prefs = new AppPreferences();
        var center = Alerting(prefs);
        center.Handle([new StoreEffect.Raise("t", AlertKind.Done, T0)], prefs, T0, false, false, NotLooking);
        center.Tick(prefs, T0.AddSeconds(5), false, NotLooking, (id, _) => id == "s");
        Assert.Equal(["t"], center.Lines.Select(l => l.SessionId));
    }

    /// <summary>The time to compare the input with is when Clawd showed it, not when the turn ended.</summary>
    [Fact]
    public void TheAlertCountsFromWhenItWasShown()
    {
        var prefs = new AppPreferences();
        var center = new AttentionCenter();
        center.Handle([new StoreEffect.Raise("s", AlertKind.Done, T0)], prefs, T0.AddSeconds(8), false, false, NotLooking);
        DateTimeOffset? shown = null;
        center.Tick(prefs, T0.AddSeconds(9), false, NotLooking, (_, at) => { shown = at; return false; });
        Assert.Equal(T0.AddSeconds(8), shown);
    }

    /// <summary>An alert held back by a snooze hasn't been seen, however much its window is used meanwhile.</summary>
    [Fact]
    public void AHeldBackAlertWaitsUntilItWasShown()
    {
        var snoozed = new AppPreferences { SnoozeMode = SnoozeMode.SoundAndJump, SnoozeUntil = T0.AddSeconds(60) };
        var center = Alerting(snoozed);
        Assert.Empty(center.Tick(snoozed, T0.AddSeconds(30), false, NotLooking, (_, _) => true));
        Assert.Single(center.Lines);
        var shown = center.Tick(snoozed, T0.AddSeconds(61), false, NotLooking, (_, _) => true);
        Assert.IsType<PresentationCommand.JumpOut>(Assert.Single(shown));
        center.Tick(snoozed, T0.AddSeconds(66), false, NotLooking, (_, _) => true);
        Assert.Empty(center.Lines);
    }
}
