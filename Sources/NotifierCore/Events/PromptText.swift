import Foundation

/// What Claude Code wraps around the words a person typed, taken off so a session's name shows the words.
public enum PromptText {
    static let reminderOpen = "<system-reminder"
    static let reminderClose = "</system-reminder>"

    /// The prompt without the `<system-reminder>…</system-reminder>` blocks before it: context the Desktop
    /// app puts ahead of what was typed. The helper takes them off before it cuts the prompt to 200
    /// characters, or a long block would leave no closing tag to find. An unclosed block stays.
    public static func withoutInjectedContext(_ text: String) -> String {
        var rest = Substring(text)
        var dropped = false
        while true {
            let start = rest.drop(while: \.isWhitespace)
            guard start.hasPrefix(reminderOpen),
                  let next = start.dropFirst(reminderOpen.count).first, next == ">" || next.isWhitespace,
                  let close = start.range(of: reminderClose)
            else { break }
            rest = start[close.upperBound...]
            dropped = true
        }
        return dropped ? String(rest.drop(while: \.isWhitespace)) : text
    }

    /// The words to name a session by: no injected context, no paste tags (`<pasted_content id="…">`, how
    /// the CLI wraps pasted text), and every run of spaces or line breaks as one space.
    static func forName(_ prompt: String) -> String {
        flat(withoutInjectedContext(prompt)
            .replacingOccurrences(of: "</?pasted_content\\b[^>]*>", with: " ", options: .regularExpression))
    }

    /// Every run of whitespace as one space, none at the ends.
    static func flat(_ text: String) -> String {
        text.split(whereSeparator: \.isWhitespace).joined(separator: " ")
    }

    /// At most `limit` characters of a flat text; a cut one ends in "…".
    static func cut(_ text: String, to limit: Int) -> String {
        guard text.count > limit else { return text }
        var start = String(text.prefix(limit))
        while start.last == " " { start.removeLast() }
        return start + "…"
    }
}
