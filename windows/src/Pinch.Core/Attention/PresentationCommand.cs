using System.Text.Json.Serialization;

namespace Pinch.Core;

[JsonConverter(typeof(CamelEnum<AlertKind>))]
public enum AlertKind { Done, Waiting }

/// <summary>One bubble line: an unacknowledged session that finished or waits for input.</summary>
public sealed record AttentionLine(
    [property: JsonPropertyName("sessionID")] string SessionId,
    AlertKind Kind,
    DateTimeOffset RaisedAt);

/// <summary>Why Clawd goes back: the farewell differs (Mac spec §5.9).</summary>
[JsonConverter(typeof(CamelEnum<ReturnReason>))]
public enum ReturnReason
{
    /// <summary>Every line was checked (clicked, or the session was looked at).</summary>
    Acknowledged,
    /// <summary>Snooze or screen sharing stopped the jumping.</summary>
    HeldBack,
    /// <summary>"Bounce once" mode: the short stay is over; the badge keeps the count.</summary>
    TimedOut,
}

/// <summary>What the overlay should do. <c>Lines</c> are the visible ones; <c>Overflow</c> is the +N count. Port of the Swift enum.</summary>
public abstract record PresentationCommand
{
    /// <summary>A jump, a hop or a sound: something new to notice (see <see cref="ClawdMood.IsNewAlertCommand"/>).</summary>
    public bool IsNewAlert => ClawdMood.IsNewAlertCommand(this);

    public sealed record JumpOut(IReadOnlyList<AttentionLine> Lines, int Overflow, AlertKind? Sound) : PresentationCommand;

    public sealed record Update(IReadOnlyList<AttentionLine> Lines, int Overflow, bool Hop, AlertKind? Sound) : PresentationCommand;

    /// <summary>Bounce again while waiting; <c>Sound</c> is set only when the user turned on sound-on-rebounce.</summary>
    public sealed record Rebounce(AlertKind? Sound) : PresentationCommand;

    public sealed record ReturnToMenuBar(ReturnReason Reason) : PresentationCommand;

    /// <summary>A new alert while jumping is held back: sound only. (Swift's <c>.sound</c>.)</summary>
    public sealed record SoundCue(AlertKind Kind) : PresentationCommand;

    /// <summary>Usage: a short jump that leaves on its own; notices from one reading come as one, with one sound.</summary>
    public sealed record Notice(IReadOnlyList<UsageNotice> Notices, AlertKind? Sound) : PresentationCommand;
}
