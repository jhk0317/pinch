using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pinch.Core;

[JsonConverter(typeof(CamelEnum<AlertMode>))]
public enum AlertMode
{
    /// <summary>B-2: Clawd stays out and rebounces until every line is acknowledged (default).</summary>
    StayUntilAcknowledged,
    /// <summary>B-1: Clawd bounces, then returns after <c>NotifyOnceHold</c>; the badge keeps the count.</summary>
    NotifyOnce,
}

[JsonConverter(typeof(CamelEnum<SnoozeMode>))]
public enum SnoozeMode { SoundOnly, SoundAndJump }

/// <summary>What to hold back while the screen is shared, presented or duplicated.</summary>
[JsonConverter(typeof(CamelEnum<SharingQuietMode>))]
public enum SharingQuietMode { MuteSound, NoJump, Both }

/// <summary>The global shortcut to the newest waiting session. Names are the Mac's (Control/Option/Command); Windows maps them to Ctrl/Alt/Win.</summary>
[JsonConverter(typeof(CamelEnum<HotKeyChoice>))]
public enum HotKeyChoice { ControlOptionSpace, ControlOptionJ, CommandShiftJ, Off }

/// <summary>
/// How much of a session's own name (its title, or the start of its last prompt) the bubble and the menu show:
/// a laptop screen has less room than a large desktop one.
/// </summary>
[JsonConverter(typeof(CamelEnum<NameLength>))]
public enum NameLength { Short, Medium, Long }

public static class NameLengths
{
    public static int Characters(this NameLength length) => length switch
    {
        NameLength.Short => 20,
        NameLength.Long => 45,
        _ => 30,
    };
}

/// <summary>
/// User settings (Mac spec §5.7, §5.11). Every key is optional when decoding, so older or partial stored
/// values fall back to the defaults below. Port of <c>Preferences.swift</c>; same JSON.
/// </summary>
public sealed class AppPreferences
{
    public AlertMode AlertMode { get; set; } = AlertMode.StayUntilAcknowledged;
    public double RebounceInterval { get; set; } = 20;
    public double WaitingGrace { get; set; } = 5;
    public double NotifyOnceHold { get; set; } = 5;
    public bool SoundEnabled { get; set; } = true;
    public bool SoundOnRebounce { get; set; }
    public double Volume { get; set; } = 0.8;
    [JsonPropertyName("soundID")] public string SoundId { get; set; } = SoundCatalog.DefaultId;
    public bool LaunchAtLogin { get; set; }
    public bool OnboardingDone { get; set; }
    public SnoozeMode? SnoozeMode { get; set; }
    public DateTimeOffset? SnoozeUntil { get; set; }
    public bool QuietWhileSharing { get; set; } = true;
    public SharingQuietMode SharingQuietMode { get; set; } = SharingQuietMode.Both;
    /// <summary>Claude Code settings file to install into, when it isn't the default (CLAUDE_CONFIG_DIR).</summary>
    public string? ClaudeSettingsPath { get; set; }
    public HotKeyChoice HotKey { get; set; } = HotKeyChoice.ControlOptionJ;
    public UsageMenuBarMode UsageMenuBar { get; set; } = UsageMenuBarMode.Always;
    /// <summary>Which figure shows next to Clawd (the Mac's Settings › Usage shown).</summary>
    public UsageMenuBarFigure UsageMenuBarFigure { get; set; } = UsageMenuBarFigure.Auto;
    public bool UsageInTerminal { get; set; } = true;
    public bool UsageUnderOwnLine { get; set; }
    public int[] SessionThresholds { get; set; } = [.. UsageThresholds.Defaults];
    public int[] WeeklyThresholds { get; set; } = [.. UsageThresholds.Defaults];
    public bool UsageLimitBack { get; set; } = true;
    public bool UsageOfferDismissed { get; set; }
    /// <summary>How often Pinch runs <c>claude -p /usage</c> when the numbers are older than this (seconds; 0 = never).</summary>
    public double UsageRefreshInterval
    {
        get => usageRefreshInterval;
        set => usageRefreshInterval = UsageRefreshPolicy.NormalizedInterval(value);
    }
    double usageRefreshInterval = UsageRefreshPolicy.DefaultInterval;
    /// <summary>Start the next 5-hour session as soon as one resets (<see cref="SessionKickoffPolicy"/>). On unless turned off.</summary>
    public bool StartNextSession { get; set; } = true;
    public NameLength NameLength { get; set; } = NameLength.Medium;

    public static AppPreferences FromJson(ReadOnlySpan<byte> json) =>
        JsonSerializer.Deserialize(json, PinchJsonContext.Default.AppPreferences) ?? new AppPreferences();

    public string ToJson() => JsonSerializer.Serialize(this, PinchJsonContext.Default.AppPreferences);

    public bool IsSnoozed(DateTimeOffset now) => SnoozeMode is not null && SnoozeUntil is { } until && now < until;

    public bool SuppressesJump(DateTimeOffset now) => IsSnoozed(now) && SnoozeMode == Core.SnoozeMode.SoundAndJump;

    /// <summary>Sound is held back by any snooze, or by screen sharing unless the mode is <c>NoJump</c>.</summary>
    public bool MutesSound(DateTimeOffset now, bool sharing) =>
        IsSnoozed(now) || (sharing && QuietWhileSharing && SharingQuietMode != SharingQuietMode.NoJump);

    /// <summary>Jumping is held back by a sound-and-jump snooze, or by screen sharing unless the mode is <c>MuteSound</c>.</summary>
    public bool StopsJump(DateTimeOffset now, bool sharing) =>
        SuppressesJump(now) || (sharing && QuietWhileSharing && SharingQuietMode != SharingQuietMode.MuteSound);
}
