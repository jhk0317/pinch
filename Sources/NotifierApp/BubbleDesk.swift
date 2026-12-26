import AppKit
import NotifierCore

/// How big a tool's character is, and where its art is.
struct CharacterLook {
    let landedSize: CGSize
    let menuSize: NSSize
    let skinFolder: String

    init(_ agent: Agent) {
        switch agent {
        case .claude: (landedSize, menuSize, skinFolder) = (OverlayGeometry.landedSize, NSSize(width: 24, height: 15), "clawd")
        case .codex: (landedSize, menuSize, skinFolder) = (OverlayGeometry.codexLandedSize, NSSize(width: 16, height: 16), "codex")
        }
    }

    /// How far the count badge reaches past the menu-bar character: Codex's head is as wide as its body, so a
    /// badge as close as Clawd's had its digit covered.
    var badgeRoom: CGFloat { menuSize.width < 20 ? 11 : 8 }

    /// The menu-bar character as a share of the landed one, where a jump starts.
    var menuScale: CGFloat { menuSize.height / landedSize.height }
}

/// The one speech bubble both characters share: the leftmost character that is out carries it, with every
/// tool's rows in the order they came.
@MainActor
final class BubbleDesk {
    private var stages: [OverlayController] = []

    func add(_ stage: OverlayController) {
        stages = (stages + [stage]).sorted { $0.agent < $1.agent }
    }

    func refresh() {
        let out = stages.filter(\.wantsBubble)
        for stage in stages where stage !== out.first { stage.takeDownBubble() }
        guard let host = out.first, let geometry = host.geometry else { return }
        let all = out.flatMap(\.lines).sorted { $0.raisedAt < $1.raisedAt }
        let shown = Array(all.suffix(AttentionCenter.maxVisibleLines))
        let notices = out.flatMap { stage in
            stage.noticeValues.map { notice in
                let words = UsageFormat.notice(notice, now: Date())
                return (text: out.count > 1 ? "\(L10n.name(stage.agent)) · \(words)" : words, good: notice.event == .limitBack)
            }
        }
        host.hangBubble(lines: shown, overflow: out.map(\.overflow).reduce(0, +) + all.count - shown.count, notices: notices,
                        beside: out.count > 1 ? geometry.pairRect : geometry.spriteRect)
    }

    /// Where the pair stands while the other character is out, as the anchor `OverlayGeometry` lands it from.
    func sharedSpot(for stage: OverlayController, on screen: NSScreen) -> CGRect? {
        guard let other = stages.first(where: { $0 !== stage && $0.isOut }), let geometry = other.geometry,
              screen.frame.intersects(geometry.panel) else { return nil }
        let x = geometry.panel.minX + geometry.landing.x - OverlayGeometry.landingOffset.x
        return CGRect(x: x - (other.agent == .codex ? OverlayGeometry.companionOffset : 0), y: geometry.panel.maxY, width: 0, height: 0)
    }

    /// The character whose session was clicked takes the thanks.
    func clicked(_ sessionID: String) {
        stages.first { stage in stage.lines.contains { $0.sessionID == sessionID } }?.noteClick()
    }

    func dismissNotices() { stages.forEach { $0.dismissNotice() } }
}
