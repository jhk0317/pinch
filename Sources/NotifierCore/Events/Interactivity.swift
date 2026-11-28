/// Decides whether a session has a person at the keyboard.
/// `claude -p` and SDK runs report `CLAUDE_CODE_ENTRYPOINT=sdk-*` and `CLAUDE_CODE_SESSION_ATTENDED=0`
/// (docs/verification.md); alerting for those would be noise.
public enum Interactivity {
    public static func isInteractive(_ origin: Origin) -> Bool {
        if origin.attended == false { return false }
        if let entrypoint = origin.entrypoint, entrypoint.hasPrefix("sdk") { return false }
        return true
    }
}
