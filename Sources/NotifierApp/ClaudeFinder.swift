import Foundation
import NotifierCore

/// Finds `claude` for the `/usage` refresh: asks the user's login shell (5 s limit), else looks in
/// the places the installers use. A menu-bar app has neither the user's PATH nor their shell setup.
enum ClaudeFinder {
    static var places: [String] {
        let home = FileManager.default.homeDirectoryForCurrentUser.path
        return ["\(home)/.local/bin/claude", "\(home)/.claude/local/claude", "/opt/homebrew/bin/claude", "/usr/local/bin/claude"]
    }

    static func find() -> ClaudeLocator.Found? {
        let files = FileManager.default
        let shell = ProcessInfo.processInfo.environment["SHELL"] ?? "/bin/zsh"
        let output = ClaudeConfigLocator.run(shell, ["-l", "-i", "-c", ClaudeLocator.probeScript], timeout: 5)
        if let output, let found = ClaudeLocator.parseProbe(output), files.isExecutableFile(atPath: found.executable) {
            return found
        }
        // Not found by name (an alias, say): the installers' places, still with the shell's PATH for `node`.
        let home = files.homeDirectoryForCurrentUser.path
        let path = output.flatMap(ClaudeLocator.probedPath)
            ?? ["\(home)/.local/bin", "/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", "/bin", "/usr/sbin", "/sbin"].joined(separator: ":")
        return places.first { files.isExecutableFile(atPath: $0) }.map { ClaudeLocator.Found(executable: $0, path: path) }
    }
}
