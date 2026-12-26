import Foundation
import NotifierCore

/// Localized UI copy from Resources/{en,ko}.lproj/Localizable.strings.
enum L10n {
    static func t(_ key: String) -> String {
        NSLocalizedString(key, bundle: .main, comment: "")
    }

    static func f(_ key: String, _ arguments: CVarArg...) -> String {
        String(format: t(key), arguments: arguments)
    }
}

extension L10n {
    /// The words for a tool: Codex has its own under `<key>.codex`.
    static func key(_ key: String, _ agent: Agent) -> String { agent == .codex ? key + ".codex" : key }

    static func t(_ key: String, _ agent: Agent) -> String { t(self.key(key, agent)) }

    /// A product name, the same in every language.
    static func name(_ agent: Agent) -> String { agent == .codex ? "Codex" : "Claude Code" }
}
