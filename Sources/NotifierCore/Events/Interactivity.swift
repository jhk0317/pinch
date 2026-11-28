/// Decides whether a session has a person at the keyboard.
/// `claude -p` and SDK runs report `CLAUDE_CODE_ENTRYPOINT=sdk-*` (docs/verification.md); alerting for
/// those would be noise. `CLAUDE_CODE_SESSION_ATTENDED` is deliberately not used: Claude Code's
/// background-hosted interactive sessions report `0` too.
public enum Interactivity {
    public static func isInteractive(_ origin: Origin) -> Bool {
        guard let entrypoint = origin.entrypoint else { return true }
        return !entrypoint.hasPrefix("sdk")
    }
}
