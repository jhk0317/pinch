namespace Pinch.Core;

/// <summary>What happened to a window: a threshold was crossed, or a window that hit its limit reset.</summary>
public abstract record UsageEvent
{
    /// <summary><c>Threshold</c> is the highest one crossed; <c>Percent</c> is the usage that crossed it.</summary>
    public sealed record Crossed(int Threshold, int Percent) : UsageEvent;

    public sealed record LimitBack : UsageEvent
    {
        public static readonly LimitBack Instance = new();
    }
}

/// <summary>Something about usage worth a short jump (Mac spec §5.11).</summary>
public sealed record UsageNotice(UsageWindowKind Kind, UsageEvent Event, DateTimeOffset? ResetsAt);

/// <summary>
/// Decides when usage alerts: each threshold once per window period, only the highest when several are
/// crossed at once, and "the limit is back" once after a window that hit 100% resets. Saved with the app's
/// state, so a relaunch doesn't alert the same threshold again. Port of <c>UsageMonitor.swift</c>.
/// </summary>
public sealed record UsageMonitor
{
    /// <summary>A reset time within this many seconds of the known one is the same window; further off, a new one.</summary>
    public const double SamePeriodTolerance = 120;

    /// <summary>"The limit is back" only makes sense soon after it happened.</summary>
    public const double LiftNoticeWindow = 30 * 60;

    public sealed record Period(DateTimeOffset EndsAt, int? Notified = null, bool ReachedLimit = false);

    public Period? Session { get; set; }
    public Period? Weekly { get; set; }

    Period? Get(UsageWindowKind kind) => kind == UsageWindowKind.Session ? Session : Weekly;

    void Set(UsageWindowKind kind, Period period)
    {
        if (kind == UsageWindowKind.Session) Session = period; else Weekly = period;
    }

    public IReadOnlyList<UsageNotice> Observe(UsageReading reading, IReadOnlyCollection<int> sessionThresholds, IReadOnlyCollection<int> weeklyThresholds)
    {
        var notices = new List<UsageNotice>();
        foreach (var kind in new[] { UsageWindowKind.Session, UsageWindowKind.Weekly })
        {
            var window = reading.Window(kind);
            if (window is null || window.ResetsAt <= reading.ObservedAt) continue;
            var period = Get(kind) ?? new Period(window.ResetsAt);
            if (Math.Abs((window.ResetsAt - period.EndsAt).TotalSeconds) > SamePeriodTolerance) period = new Period(window.ResetsAt);
            period = period with { EndsAt = window.ResetsAt };
            var thresholds = kind == UsageWindowKind.Session ? sessionThresholds : weeklyThresholds;
            var crossed = thresholds.Where(t => window.UsedPercentage >= t).DefaultIfEmpty(int.MinValue).Max();
            if (crossed != int.MinValue && crossed > (period.Notified ?? 0))
            {
                period = period with { Notified = crossed };
                var percent = (int)Math.Floor(window.UsedPercentage);
                notices.Add(new UsageNotice(kind, new UsageEvent.Crossed(crossed, percent), window.ResetsAt));
            }
            if (window.UsedPercentage >= 100) period = period with { ReachedLimit = true };
            Set(kind, period);
        }
        return notices;
    }

    /// <summary>Called every tick: a window that hit its limit has reset once its time passes, with no new reading.</summary>
    public IReadOnlyList<UsageNotice> Tick(DateTimeOffset now, bool limitBack)
    {
        var notices = new List<UsageNotice>();
        foreach (var kind in new[] { UsageWindowKind.Session, UsageWindowKind.Weekly })
        {
            if (Get(kind) is not { ReachedLimit: true } period || period.EndsAt > now) continue;
            Set(kind, period with { ReachedLimit = false });
            if (limitBack && (now - period.EndsAt).TotalSeconds < LiftNoticeWindow)
                notices.Add(new UsageNotice(kind, UsageEvent.LimitBack.Instance, null));
        }
        return notices;
    }

    /// <summary>
    /// Like session alerts: one jump for all of them with the waiting tone (the done tone when it is only
    /// good news), only the sound while jumps are held back, no sound while muted.
    /// </summary>
    public static IReadOnlyList<PresentationCommand> Commands(IReadOnlyList<UsageNotice> notices, AppPreferences prefs, DateTimeOffset now, bool sharing)
    {
        if (notices.Count == 0) return [];
        var tone = notices.All(n => n.Event is UsageEvent.LimitBack) ? AlertKind.Done : AlertKind.Waiting;
        AlertKind? sound = prefs.SoundEnabled && !prefs.MutesSound(now, sharing) ? tone : null;
        if (prefs.StopsJump(now, sharing)) return sound is { } s ? [new PresentationCommand.SoundCue(s)] : [];
        return [new PresentationCommand.Notice(notices, sound)];
    }
}
