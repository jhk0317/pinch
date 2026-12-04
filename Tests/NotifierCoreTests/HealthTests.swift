import Foundation
import Testing
@testable import NotifierCore

private let cmd = HookInstaller.command(for: URL(fileURLWithPath: "/Users/me/Library/Application Support/Pinch/bin/notifier-hook"))

// MARK: hook health

@Test func healthOfMissingFileIsNotInstalled() {
    #expect(HealthCheck.evaluate(settings: nil, command: cmd) == .notInstalled)
}

@Test func healthOfInstalledHooksIsOK() throws {
    let installed = try HookInstaller.install(into: nil, command: cmd)
    #expect(HealthCheck.evaluate(settings: installed, command: cmd) == .ok)
}

@Test func healthNoticesRemovedOrDisabledHooks() throws {
    #expect(HealthCheck.evaluate(settings: Data(#"{"hooks":{}}"#.utf8), command: cmd) == .notInstalled)
    let installed = try HookInstaller.install(into: Data(#"{"disableAllHooks": true}"#.utf8), command: cmd)
    #expect(HealthCheck.evaluate(settings: installed, command: cmd) == .disabled)
    #expect(HealthCheck.evaluate(settings: Data("{ nope".utf8), command: cmd) == .unreadable)
}

// MARK: CLAUDE_CONFIG_DIR

@Test func settingsPathFollowsClaudeConfigDir() {
    #expect(ClaudeConfig.settingsPath(configDir: nil, home: "/Users/me") == "/Users/me/.claude/settings.json")
    #expect(ClaudeConfig.settingsPath(configDir: "", home: "/Users/me") == "/Users/me/.claude/settings.json")
    #expect(ClaudeConfig.settingsPath(configDir: "/Users/me/dotfiles/claude", home: "/Users/me") == "/Users/me/dotfiles/claude/settings.json")
    #expect(ClaudeConfig.settingsPath(configDir: "~/cfg/", home: "/Users/me") == "/Users/me/cfg/settings.json")
}

@Test func shellProbeOutputIsParsedAfterTheMarker() {
    #expect(ClaudeConfig.parseProbe("Welcome to zsh!\n\(ClaudeConfig.probeMarker)/Users/me/cfg") == "/Users/me/cfg")
    #expect(ClaudeConfig.parseProbe("banner\n\(ClaudeConfig.probeMarker)") == nil)
    #expect(ClaudeConfig.parseProbe("no marker here") == nil)
}

// MARK: single instance

@Test func instanceLockAllowsOnlyOneHolder() throws {
    let url = FileManager.default.temporaryDirectory.appendingPathComponent("lock-\(UUID().uuidString)")
    let first = try #require(InstanceLock.acquire(at: url))
    #expect(InstanceLock.acquire(at: url) == nil)
    first.release()
    let again = InstanceLock.acquire(at: url)
    #expect(again != nil)
    again?.release()
}

@Test func theInstanceLockIsNotInheritedByChildProcesses() throws {
    // A child still running when Pinch quits would otherwise hold the lock, and the next launch would say "already running".
    let url = FileManager.default.temporaryDirectory.appendingPathComponent("pinch-lock-\(UUID().uuidString)/.lock")
    let lock = try #require(InstanceLock.acquire(at: url))
    defer { lock.release() }
    #expect(lock.closesOnExec)
}
