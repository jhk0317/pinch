namespace Pinch.Core;

/// <summary>Which characters the taskbar shows. Port of <c>MenuBarPlan.swift</c>; Windows has one item, so one list.</summary>
public static class MenuBarPlan
{
    /// <param name="latest">The tool to show when only one fits (<see cref="Latest"/>).</param>
    public static IReadOnlyList<Agent> Shown(MenuBarLayout layout, IReadOnlyList<Agent> agents, Agent? latest)
    {
        var used = AgentListConverter.Normalized(agents);
        if (used.Count < 2) return used;
        return layout switch
        {
            MenuBarLayout.ClaudeOnly => [Agent.Claude],
            MenuBarLayout.CodexOnly => [Agent.Codex],
            MenuBarLayout.Latest => [latest is { } one && used.Contains(one) ? one : used[0]],
            _ => used,
        };
    }

    /// <summary>The tool of the newest pending alert, else of the session that did something last.</summary>
    public static Agent? Latest(Agent? newestAlert, IEnumerable<Session> sessions) =>
        newestAlert ?? sessions.Where(s => s.HasActivity).MaxBy(s => s.LastEventAt)?.Agent;
}
