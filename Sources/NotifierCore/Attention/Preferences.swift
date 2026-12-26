import Foundation

public enum AlertMode: String, Codable, Sendable {
    /// B-2: Clawd stays on screen and rebounces until every line is acknowledged (default).
    case stayUntilAcknowledged
    /// B-1: Clawd bounces, then returns `notifyOnceHold` after the jump started (~2.6 s of it is the
    /// leap and bounce); the badge keeps the count.
    case notifyOnce
}

public enum SnoozeMode: String, Codable, Sendable {
    case soundOnly
    case soundAndJump
}

/// What to hold back while the screen is shared, recorded or mirrored.
public enum SharingQuietMode: String, Codable, Sendable, CaseIterable {
    case muteSound
    case noJump
    case both
}

/// How much of a session's own name (its title, or the start of its last prompt) the bubble and the
/// menu show: a laptop screen has less room than a large desktop one.
public enum NameLength: String, Codable, Sendable, CaseIterable {
    case short, medium, long

    public var characters: Int {
        switch self {
        case .short: 20
        case .medium: 30
        case .long: 45
        }
    }
}

/// How the menu bar shows the characters when both tools are connected.
public enum MenuBarLayout: String, Codable, Sendable, CaseIterable {
    /// One item, both characters.
    case sideBySide
    /// One item with the character of the tool used last.
    case latest
    /// Always this one. It speaks for both tools; the other still jumps out with its own alerts.
    case claudeOnly, codexOnly
}

/// User settings (spec §5.7). Every key is optional when decoding, so older or partial
/// stored values fall back to the defaults below.
public struct AppPreferences: Codable, Equatable, Sendable {
    public var alertMode: AlertMode = .stayUntilAcknowledged
    public var rebounceInterval: TimeInterval = 20
    public var waitingGrace: TimeInterval = 5
    public var notifyOnceHold: TimeInterval = 5
    public var soundEnabled = true
    /// Play the sound again on every rebounce while a session waits to be checked (off by default).
    public var soundOnRebounce = false
    public var volume = 0.8
    public var soundID = SoundCatalog.defaultID
    public var launchAtLogin = false
    public var onboardingDone = false
    public var snoozeMode: SnoozeMode?
    public var snoozeUntil: Date?
    /// Stay quiet while the screen is shared, recorded or mirrored (on by default).
    public var quietWhileSharing = true
    public var sharingQuietMode: SharingQuietMode = .both
    /// Claude Code settings file to install into, when it isn't `~/.claude/settings.json` (CLAUDE_CONFIG_DIR).
    public var claudeSettingsPath: String?
    /// Global shortcut to the newest session waiting for you.
    public var hotKey: HotKeyChoice = .controlOptionJ
    // Usage (spec §5.11).
    public var usageMenuBar: UsageMenuBarMode = .always
    /// Which figure shows next to Clawd (Settings › Usage shown).
    public var usageMenuBarFigure: UsageMenuBarFigure = .auto
    /// Print "Session 42% · Weekly 18%" in Claude Code's status line.
    public var usageInTerminal = true
    /// With the user's own status line chained: also print Pinch's line under it (off by default).
    public var usageUnderOwnLine = false
    /// Clawd hops and leaves each time one of these is crossed (whole percentages, user-set).
    public var sessionThresholds = UsageThresholds.defaults
    public var weeklyThresholds = UsageThresholds.defaults
    /// A hop when a window that hit its limit resets.
    public var usageLimitBack = true
    /// "Not now" on the menu's "Turn on usage…": stop offering it there (Settings still can).
    public var usageOfferDismissed = false
    /// How often Pinch runs `claude -p /usage` when the numbers are older than this (seconds; 0 = never).
    public var usageRefreshInterval: TimeInterval = UsageRefreshPolicy.defaultInterval
    /// Start the next 5-hour session as soon as one resets (SessionKickoffPolicy). On unless turned off.
    public var startNextSession = true
    public var nameLength: NameLength = .medium

    /// The tools the person uses with Pinch, never empty. Hooks missing for one of these is a problem to show; the
    /// other tool stays out of sight.
    public var agents: [Agent] = [.claude]
    public var menuBarLayout: MenuBarLayout = .sideBySide
    /// `CODEX_HOME`, when it isn't `~/.codex`.
    public var codexHome: String?
    /// Ask Codex for its usage.
    public var codexUsage = true
    /// "Not now" on the menu's offer to connect Codex.
    public var codexOfferDismissed = false

    public init() {}

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let d = AppPreferences()
        alertMode = try c.decodeIfPresent(AlertMode.self, forKey: .alertMode) ?? d.alertMode
        rebounceInterval = try c.decodeIfPresent(TimeInterval.self, forKey: .rebounceInterval) ?? d.rebounceInterval
        waitingGrace = try c.decodeIfPresent(TimeInterval.self, forKey: .waitingGrace) ?? d.waitingGrace
        notifyOnceHold = try c.decodeIfPresent(TimeInterval.self, forKey: .notifyOnceHold) ?? d.notifyOnceHold
        soundEnabled = try c.decodeIfPresent(Bool.self, forKey: .soundEnabled) ?? d.soundEnabled
        soundOnRebounce = try c.decodeIfPresent(Bool.self, forKey: .soundOnRebounce) ?? d.soundOnRebounce
        volume = try c.decodeIfPresent(Double.self, forKey: .volume) ?? d.volume
        soundID = try c.decodeIfPresent(String.self, forKey: .soundID) ?? d.soundID
        launchAtLogin = try c.decodeIfPresent(Bool.self, forKey: .launchAtLogin) ?? d.launchAtLogin
        onboardingDone = try c.decodeIfPresent(Bool.self, forKey: .onboardingDone) ?? d.onboardingDone
        snoozeMode = try c.decodeIfPresent(SnoozeMode.self, forKey: .snoozeMode)
        snoozeUntil = try c.decodeIfPresent(Date.self, forKey: .snoozeUntil)
        quietWhileSharing = try c.decodeIfPresent(Bool.self, forKey: .quietWhileSharing) ?? d.quietWhileSharing
        sharingQuietMode = try c.decodeIfPresent(SharingQuietMode.self, forKey: .sharingQuietMode) ?? d.sharingQuietMode
        claudeSettingsPath = try c.decodeIfPresent(String.self, forKey: .claudeSettingsPath)
        hotKey = try c.decodeIfPresent(HotKeyChoice.self, forKey: .hotKey) ?? d.hotKey
        usageMenuBar = try c.decodeIfPresent(UsageMenuBarMode.self, forKey: .usageMenuBar) ?? d.usageMenuBar
        usageMenuBarFigure = try c.decodeIfPresent(UsageMenuBarFigure.self, forKey: .usageMenuBarFigure) ?? d.usageMenuBarFigure
        usageInTerminal = try c.decodeIfPresent(Bool.self, forKey: .usageInTerminal) ?? d.usageInTerminal
        usageUnderOwnLine = try c.decodeIfPresent(Bool.self, forKey: .usageUnderOwnLine) ?? d.usageUnderOwnLine
        sessionThresholds = try c.decodeIfPresent([Int].self, forKey: .sessionThresholds) ?? d.sessionThresholds
        weeklyThresholds = try c.decodeIfPresent([Int].self, forKey: .weeklyThresholds) ?? d.weeklyThresholds
        usageLimitBack = try c.decodeIfPresent(Bool.self, forKey: .usageLimitBack) ?? d.usageLimitBack
        usageOfferDismissed = try c.decodeIfPresent(Bool.self, forKey: .usageOfferDismissed) ?? d.usageOfferDismissed
        usageRefreshInterval = UsageRefreshPolicy.normalizedInterval(
            try c.decodeIfPresent(TimeInterval.self, forKey: .usageRefreshInterval) ?? d.usageRefreshInterval)
        startNextSession = try c.decodeIfPresent(Bool.self, forKey: .startNextSession) ?? d.startNextSession
        nameLength = try c.decodeIfPresent(NameLength.self, forKey: .nameLength) ?? d.nameLength
        let known = try c.decodeIfPresent([String].self, forKey: .agents)?.compactMap(Agent.init(rawValue:)) ?? []
        agents = known.isEmpty ? d.agents : Array(Set(known)).sorted()
        // A layout this version doesn't have is only the default one, not the loss of every other setting.
        menuBarLayout = try c.decodeIfPresent(String.self, forKey: .menuBarLayout).flatMap(MenuBarLayout.init(rawValue:)) ?? d.menuBarLayout
        codexHome = try c.decodeIfPresent(String.self, forKey: .codexHome)
        codexUsage = try c.decodeIfPresent(Bool.self, forKey: .codexUsage) ?? d.codexUsage
        codexOfferDismissed = try c.decodeIfPresent(Bool.self, forKey: .codexOfferDismissed) ?? d.codexOfferDismissed
    }

    /// Adds or takes out a tool. The last one stays: Pinch always shows a character.
    public mutating func setAgent(_ agent: Agent, used: Bool) {
        if used { agents = Array(Set(agents + [agent])).sorted() } else if agents.count > 1 { agents.removeAll { $0 == agent } }
    }

    public func isSnoozed(at now: Date) -> Bool {
        guard snoozeMode != nil, let until = snoozeUntil else { return false }
        return now < until
    }

    public func suppressesJump(at now: Date) -> Bool {
        isSnoozed(at: now) && snoozeMode == .soundAndJump
    }

    /// Sound is held back by any snooze, or by screen sharing unless the mode is `.noJump`.
    public func mutesSound(at now: Date, sharing: Bool) -> Bool {
        if isSnoozed(at: now) { return true }
        return sharing && quietWhileSharing && sharingQuietMode != .noJump
    }

    /// Jumping is held back by a sound-and-jump snooze, or by screen sharing unless the mode is `.muteSound`.
    public func stopsJump(at now: Date, sharing: Bool) -> Bool {
        if suppressesJump(at: now) { return true }
        return sharing && quietWhileSharing && sharingQuietMode != .muteSound
    }
}
