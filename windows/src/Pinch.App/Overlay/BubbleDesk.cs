using Pinch.Core;

namespace Pinch.App.Overlay;

/// <summary>
/// The one speech bubble both characters share: the leftmost character that is out carries it, with every tool's rows in
/// the order they came. Port of the Mac's <c>BubbleDesk.swift</c>.
/// </summary>
public sealed class BubbleDesk(AppModel model)
{
    readonly List<OverlayController> stages = [];

    public void Add(OverlayController stage)
    {
        stages.Add(stage);
        stages.Sort((a, b) => a.Agent.CompareTo(b.Agent));
    }

    public void Refresh()
    {
        var shown = stages.Where(s => s.WantsBubble).ToList();
        foreach (var stage in stages)
            if (shown.Count == 0 || stage != shown[0]) stage.TakeDownBubble();
        if (shown.Count == 0 || shown[0].Geometry is not { } geometry) return;
        var now = DateTimeOffset.Now;
        var all = shown.SelectMany(s => s.Lines).OrderBy(l => l.RaisedAt).ToList();
        var lines = all.TakeLast(AttentionCenter.MaxVisibleLines).ToList();
        var notices = shown.SelectMany(s => s.Notices.Select(n =>
        {
            var words = UsageText.Notice(n, now, model.Strings, model.Culture);
            return (shown.Count > 1 ? $"{Strings.Name(s.Agent)} · {words}" : words, n.Event is UsageEvent.LimitBack);
        })).ToList();
        shown[0].HangBubble(lines, shown.Sum(s => s.Overflow) + all.Count - lines.Count, notices, shown.Count > 1 ? geometry.PairRect : geometry.SpriteRect);
    }

    /// <summary>Where the pair stands while the other character is out, as the taskbar spot <see cref="TaskbarGeometry"/> lands it from.</summary>
    public RectD? SharedSpot(OverlayController stage, IntPtr monitor)
    {
        if (stages.FirstOrDefault(s => s != stage && s.IsOut) is not { Geometry: { } geometry } other || other.Monitor != monitor) return null;
        var x = geometry.Panel.X + geometry.Landing.X + TaskbarGeometry.LandingLeft - (other.Agent == Agent.Codex ? TaskbarGeometry.CompanionOffset : 0);
        return new RectD(x, geometry.Panel.Bottom, 0, 0);
    }

    /// <summary>The character whose session was clicked takes the thanks.</summary>
    public void Clicked(string sessionId) => stages.FirstOrDefault(s => s.Lines.Any(l => l.SessionId == sessionId))?.NoteClick();

    public void DismissNotices()
    {
        foreach (var stage in stages) stage.DismissNotice();
    }
}
