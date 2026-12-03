// Claude Code hook helper. Claude Code runs it (async) for every hooked event with the event JSON
// on stdin. It drops one slim event file into the spool and exits. It must never fail a session,
// so every path ends in exit(0).
//
// `notifier-hook statusline` is Pinch's status line instead (spec §5.11): it saves the usage Claude
// Code passes in, runs the status line it replaced (if any) on the same input, and prints that
// output and/or Pinch's usage line.
import Foundation
import NotifierCore

func helperPaths() -> AppPaths? {
    let environment = ProcessInfo.processInfo.environment
    if let override = environment[AppPaths.rootOverrideKey], !override.isEmpty {
        return AppPaths(root: URL(fileURLWithPath: override, isDirectory: true))
    }
    guard let executable = Bundle.main.executableURL?.resolvingSymlinksInPath() else { return nil }
    return AppPaths(helperExecutable: executable)
}

func runHook() throws {
    let input = FileHandle.standardInput.readDataToEndOfFile()
    let environment = ProcessInfo.processInfo.environment
    guard let paths = helperPaths() else { return }
    let claudePID = ProcessInspector.claudePID(environment: environment, parentPID: getppid())
    let event = try HookPayload.makeEvent(
        payload: input,
        environment: environment,
        claudePID: claudePID,
        tty: ProcessInspector.ttyPath(of: claudePID),
        now: Date()
    )
    try FileManager.default.createDirectory(at: paths.events, withIntermediateDirectories: true)
    try EventSpool(directory: paths.events).write(event)
}

func runStatusLine() {
    let input = FileHandle.standardInput.readDataToEndOfFile()
    guard let paths = helperPaths() else { return }
    let now = Date()
    let config = StatusLineConfig.load(from: paths.statusLineConfig) ?? StatusLineConfig()
    var reading = UsageReading.parse(statusLineInput: input, now: now)
    if let reading, let data = try? JSONEncoder().encode(reading) {
        try? FileManager.default.createDirectory(at: paths.root, withIntermediateDirectories: true)
        try? data.write(to: paths.usageFile, options: .atomic)
    } else if let data = try? Data(contentsOf: paths.usageFile) {
        // No usage in this input (no response yet in this session): show what another session saw.
        reading = try? JSONDecoder().decode(UsageReading.self, from: data)
    }
    let previous = config.previousCommand.map { runShell($0, input: input) }
    let ours = config.showInTerminal ? reading.flatMap { StatusLineText.render($0, config: config, now: now) } : nil
    let text = StatusLineText.compose(previous: previous, ours: ours, append: config.appendToPrevious)
    FileHandle.standardOutput.write(Data(text.utf8))
}

/// The replaced status line, as Claude Code would have run it: through a shell, with the same input.
/// It gets 10 seconds; Claude Code cancels a status line that is still running anyway.
func runShell(_ command: String, input: Data) -> String {
    let process = Process()
    process.executableURL = URL(fileURLWithPath: "/bin/sh")
    process.arguments = ["-c", command]
    let stdin = Pipe(), stdout = Pipe()
    process.standardInput = stdin
    process.standardOutput = stdout
    process.standardError = FileHandle.nullDevice
    do { try process.run() } catch { return "" }
    let pid = process.processIdentifier
    let watchdog = DispatchSource.makeTimerSource(queue: .global())
    watchdog.schedule(deadline: .now() + 10)
    watchdog.setEventHandler { kill(pid, SIGTERM) }
    watchdog.resume()
    try? stdin.fileHandleForWriting.write(contentsOf: input)
    try? stdin.fileHandleForWriting.close()
    let output = stdout.fileHandleForReading.readDataToEndOfFile()
    process.waitUntilExit()
    watchdog.cancel()
    return String(decoding: output, as: UTF8.self)
}

if CommandLine.arguments.dropFirst().first == "statusline" {
    runStatusLine()
} else {
    do { try runHook() } catch {}
}
exit(0)
