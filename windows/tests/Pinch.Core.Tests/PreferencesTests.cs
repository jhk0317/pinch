using System.Text;

namespace Pinch.Core.Tests;

/// <summary>Port of PreferencesTests.swift and QuietInstallTests.swift.</summary>
public class PreferencesTests
{
    static AppPreferences Decode(string json) => AppPreferences.FromJson(Encoding.UTF8.GetBytes(json));
    static AppPreferences RoundTrip(AppPreferences p) => Decode(p.ToJson());
    static readonly DateTimeOffset Now = UnixTime.FromSeconds(100);

    /// <summary>The default sound leads the list (Mac 2026-12-07, user request).</summary>
    [Fact]
    public void SoundListStartsWithTheDefault() =>
        Assert.Equal(["babble", "thock", "marble", "clicky", "typewriter", "chip", "kalimba", "drop", "knock", "pen"], SoundCatalog.All);

    [Fact]
    public void EmptyJsonDecodesToDefaults()
    {
        var p = Decode("{}");
        Assert.Equal(AlertMode.StayUntilAcknowledged, p.AlertMode);
        Assert.True(p.RebounceInterval == 20 && p.WaitingGrace == 5 && p.NotifyOnceHold == 5);
        Assert.True(p.SoundEnabled && p.Volume == 0.8 && p.SoundId == "babble" && p.SoundId == SoundCatalog.DefaultId);
        Assert.False(p.SoundOnRebounce);
        Assert.True(p.QuietWhileSharing && p.SharingQuietMode == SharingQuietMode.Both);
        Assert.Null(p.ClaudeSettingsPath);
        Assert.False(p.LaunchAtLogin || p.OnboardingDone);
        Assert.True(p.SnoozeMode is null && p.SnoozeUntil is null);
    }

    [Fact]
    public void PartialJsonKeepsOtherDefaults()
    {
        var p = Decode("""{"soundID":"pen","alertMode":"notifyOnce"}""");
        Assert.True(p.SoundId == "pen" && p.AlertMode == AlertMode.NotifyOnce && p.RebounceInterval == 20);
    }

    [Fact]
    public void PreferencesRoundTrip()
    {
        var p = new AppPreferences
        {
            AlertMode = AlertMode.NotifyOnce, Volume = 0.3, SoundOnRebounce = true, ClaudeSettingsPath = @"C:\Users\me\cfg\settings.json",
            SnoozeMode = SnoozeMode.SoundAndJump, SnoozeUntil = UnixTime.FromSeconds(1234),
        };
        Assert.Equal(p.ToJson(), RoundTrip(p).ToJson());
        Assert.Equal(UnixTime.FromSeconds(1234), RoundTrip(p).SnoozeUntil);
    }

    [Fact]
    public void DatesAreWrittenTheWayTheMacWritesThem() =>
        Assert.Contains("\"snoozeUntil\":-978305966", new AppPreferences { SnoozeMode = SnoozeMode.SoundOnly, SnoozeUntil = UnixTime.FromSeconds(1234) }.ToJson());

    [Fact]
    public void QuietRulesCombineSnoozeAndSharing()
    {
        var p = new AppPreferences();
        Assert.True(!p.MutesSound(Now, false) && !p.StopsJump(Now, false));
        Assert.True(p.MutesSound(Now, true) && p.StopsJump(Now, true));
        p.SharingQuietMode = SharingQuietMode.MuteSound;
        Assert.True(p.MutesSound(Now, true) && !p.StopsJump(Now, true));
        p.SharingQuietMode = SharingQuietMode.NoJump;
        Assert.True(!p.MutesSound(Now, true) && p.StopsJump(Now, true));
        p.QuietWhileSharing = false;
        Assert.True(!p.MutesSound(Now, true) && !p.StopsJump(Now, true));
        p.SnoozeMode = SnoozeMode.SoundOnly;
        p.SnoozeUntil = UnixTime.FromSeconds(200);
        Assert.True(p.MutesSound(Now, false) && !p.StopsJump(Now, false));
        p.SnoozeMode = SnoozeMode.SoundAndJump;
        Assert.True(p.MutesSound(Now, false) && p.StopsJump(Now, false));
    }

    [Fact]
    public void UsageSettingsDefaultForPeopleUpdatingFromOlderVersions()
    {
        var p = Decode("""{"soundID":"pen"}""");
        Assert.True(p.UsageMenuBar == UsageMenuBarMode.Always && p.UsageInTerminal && p.UsageLimitBack && !p.UsageOfferDismissed && !p.UsageUnderOwnLine);
        Assert.Equal(UsageMenuBarFigure.Auto, p.UsageMenuBarFigure);
        Assert.Equal([80, 100], p.SessionThresholds);
        Assert.Equal([80, 100], p.WeeklyThresholds);
    }

    [Fact]
    public void UsageSettingsRoundTrip()
    {
        var p = new AppPreferences
        {
            UsageMenuBar = UsageMenuBarMode.WhenWarning, UsageMenuBarFigure = UsageMenuBarFigure.Both, UsageInTerminal = false,
            SessionThresholds = [50, 90], WeeklyThresholds = [],
            UsageLimitBack = false, UsageOfferDismissed = true, UsageUnderOwnLine = true,
        };
        var back = RoundTrip(p);
        Assert.Equal(p.ToJson(), back.ToJson());
        Assert.Empty(back.WeeklyThresholds);
        Assert.Equal(UsageMenuBarFigure.Both, back.UsageMenuBarFigure);
    }

    [Fact]
    public void AnUnknownValueIsRejectedLikeOnTheMac()
    {
        // The Mac app throws too; the app then starts from the defaults.
        Assert.Throws<System.Text.Json.JsonException>(() => Decode("""{"alertMode":"somethingNew"}"""));
    }
}

public class QuietInstallTests
{
    [Fact]
    public void AnUpdateInstallsOnceTheUserIsAwayAndClawdHasNothingToShow() =>
        Assert.True(QuietInstall.IsQuiet(600, false, 0));

    [Fact]
    public void AnUpdateWaitsWhileTheUserIsAtTheKeyboard()
    {
        Assert.False(QuietInstall.IsQuiet(599, false, 0));
        Assert.False(QuietInstall.IsQuiet(0, false, 3 * 86_400));
    }

    [Fact]
    public void AnUpdateWaitsWhileAnAlertIsShownOrDue()
    {
        Assert.False(QuietInstall.IsQuiet(3600, true, 0));
        Assert.False(QuietInstall.IsQuiet(3600, true, 86_399));
    }

    [Fact]
    public void AfterADayAnUpdateStopsWaitingForAlertsButStillWaitsForTheUserToBeAway()
    {
        Assert.True(QuietInstall.IsQuiet(1800, true, 86_400));
        Assert.False(QuietInstall.IsQuiet(1799, true, 86_400));
    }

    [Fact]
    public void ARelaunchMarkCountsForTwoMinutes()
    {
        var now = UnixTime.FromSeconds(1_000_000);
        Assert.True(QuietInstall.IsRelaunchAfterUpdate(now.AddSeconds(-5), now));
        Assert.True(QuietInstall.IsRelaunchAfterUpdate(now.AddSeconds(-119), now));
        Assert.False(QuietInstall.IsRelaunchAfterUpdate(null, now));
        Assert.False(QuietInstall.IsRelaunchAfterUpdate(now.AddSeconds(-120), now));
        Assert.False(QuietInstall.IsRelaunchAfterUpdate(now.AddSeconds(60), now));
    }
}

public class UsageRefreshPreferenceTests
{
    [Fact]
    public void UsageRefreshDefaultsToEveryMinuteAndReadsTheMacKey()
    {
        Assert.Equal(60, AppPreferences.FromJson("""{"soundID":"pen"}"""u8).UsageRefreshInterval);
        Assert.Equal(0, AppPreferences.FromJson("""{"usageRefreshInterval":0}"""u8).UsageRefreshInterval);
        Assert.Equal(60, AppPreferences.FromJson("""{"usageRefreshInterval":5}"""u8).UsageRefreshInterval);   // snapped to a choice in Settings
    }

    [Fact]
    public void StartNextSessionIsOnForEveryoneAndRoundTrips()
    {
        Assert.True(new AppPreferences().StartNextSession);
        Assert.True(AppPreferences.FromJson("""{"soundID":"pen"}"""u8).StartNextSession);   // people updating from a version without it get it on
        var off = AppPreferences.FromJson("""{"startNextSession":false}"""u8);
        Assert.False(off.StartNextSession);
        Assert.False(AppPreferences.FromJson(System.Text.Encoding.UTF8.GetBytes(off.ToJson())).StartNextSession);
    }
}
