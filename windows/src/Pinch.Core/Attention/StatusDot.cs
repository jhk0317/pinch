namespace Pinch.Core;

/// <summary>
/// The dot at the start of a bubble line (Mac spec §5.3, 2026-12-07; port of StatusDot.swift). Drawn, never a glyph.
/// Its colour says what the line is about.
/// </summary>
public enum StatusDot
{
    /// <summary>Green: a session finished, or a usage limit reset.</summary>
    Good,
    /// <summary>Orange: a session waits for approval.</summary>
    Waiting,
    /// <summary>Red: a usage warning (and the menu's hook warning row, §5.5).</summary>
    Warning,
}

public static class StatusDots
{
    public static StatusDot For(AlertKind kind) => kind == AlertKind.Done ? StatusDot.Good : StatusDot.Waiting;

    public static StatusDot ForNotice(bool good) => good ? StatusDot.Good : StatusDot.Warning;
}
