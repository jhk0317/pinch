using Pinch.Core;

namespace Pinch.App;

/// <summary>What Pinch keeps for one tool: its alerts, and whether its hooks are alive (the Mac's <c>HealthMonitor</c>).</summary>
public sealed class ToolState
{
    public AttentionCenter Attention { get; set; } = new();
    public HookHealth Health { get; set; } = HookHealth.Ok;
    public DateTimeOffset? LastEventAt { get; set; }
    /// <summary>
    /// The last drained event from a real, interactive session (not the helper self-test, not an SDK run): the first-run
    /// window's "Got a signal".
    /// </summary>
    public DateTimeOffset? LastInteractiveEventAt { get; private set; }
    public HelperSelfTest SelfTest { get; } = new();

    /// <summary>Hooks waiting for the person's trust aren't broken: there is a step left.</summary>
    public bool IsHealthy => Health is HookHealth.Ok or HookHealth.Untrusted;

    /// <summary>This tool's drained events.</summary>
    public void Record(IReadOnlyList<HookEvent> events, DateTimeOffset now)
    {
        if (events.Count == 0) return;
        LastEventAt = now;
        if (events.Any(e => e.SessionId != HelperSelfTest.SessionId && Interactivity.IsInteractive(e.Origin))) LastInteractiveEventAt = now;
        SelfTest.Record(events);
    }
}

/// <summary>What each tool's character should do, in order.</summary>
public sealed class ToolCommands
{
    readonly List<PresentationCommand>[] lists = [[], []];

    public List<PresentationCommand> this[Agent agent] => lists[(int)agent];

    public void Add(ToolCommands more)
    {
        for (var i = 0; i < lists.Length; i++) lists[i].AddRange(more.lists[i]);
    }
}
