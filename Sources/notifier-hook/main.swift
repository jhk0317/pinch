// Claude Code hook helper. Claude Code runs it (async) for every hooked event with the event JSON
// on stdin. It drops one slim event file into the spool and exits. It must never fail a session,
// so every path ends in exit(0).
//
// `notifier-hook codex` is the same for a Codex hook.
//
// `notifier-hook statusline [previous]` is Pinch's status line instead (spec §5.11): it folds the
// usage Claude Code passes in into the saved reading, runs the status line it replaced (carried in
// the argument) on the same input, and prints that output and/or Pinch's usage line.
import Darwin
import Foundation
import NotifierCore

func helperPaths() -> AppPaths? {
    guard let executable = Bundle.main.executableURL?.resolvingSymlinksInPath() else { return nil }
    return AppPaths.forHelper(executable: executable, environment: ProcessInfo.processInfo.environment)
}

func runHook(agent: Agent) throws {
    let input = FileHandle.standardInput.readDataToEndOfFile()
    let environment = ProcessInfo.processInfo.environment
    guard let paths = helperPaths() else { return }
    // Codex's hooks run under a shell, or under `codex` itself: the nearest `codex` above is the session's process.
    let claudePID = agent == .codex ? ProcessInspector.codexPID(parentPID: getppid())
        : ProcessInspector.claudePID(environment: environment, parentPID: getppid())
    let event = try HookPayload.makeEvent(
        agent: agent,
        viaServer: agent == .codex && ProcessInspector.isCodexServer(claudePID),
        payload: input,
        environment: environment,
        claudePID: claudePID,
        tty: ProcessInspector.ttyPath(of: claudePID),
        now: Date()
    )
    try FileManager.default.createDirectory(at: paths.events, withIntermediateDirectories: true)
    try EventSpool(directory: paths.events).write(event)
}

func runStatusLine(previousArgument: String?) {
    let input = FileHandle.standardInput.readDataToEndOfFile()
    guard let paths = helperPaths() else { return }
    let now = Date()
    let config = StatusLineConfig.load(from: paths.statusLineConfig) ?? StatusLineConfig()
    let saved = (try? Data(contentsOf: paths.usageFile)).flatMap { try? JSONDecoder().decode(StatusLineUsage.self, from: $0) }
    var reading = saved?.reading
    if let fresh = UsageReading.parse(statusLineInput: input, now: now),
       let folded = StatusLineUsage.folding(fresh, from: StatusLineUsage.sessionID(statusLineInput: input), into: saved, now: now),
       let data = try? JSONEncoder().encode(folded) {
        try? FileManager.default.createDirectory(at: paths.root, withIntermediateDirectories: true)
        try? data.write(to: paths.usageFile, options: .atomic)
        reading = folded.reading
    }
    let previous = previousArgument.flatMap(StatusLineInstaller.previousCommand(argument:)).map { runShell($0, input: input) }
    // Alone, Pinch's line shows unless turned off; under someone else's, only when asked for.
    let wantsOurs = previous == nil ? config.showInTerminal : config.appendToPrevious
    let ours = wantsOurs ? reading.flatMap { StatusLineText.render($0, config: config, now: now) } : nil
    let text = StatusLineText.compose(previous: previous, ours: ours, append: config.appendToPrevious)
    FileHandle.standardOutput.write(Data(text.utf8))
}

/// The replaced status line, as Claude Code would have run it: through a shell, with the same input.
/// It runs in its own process group and gets 10 seconds; then the whole group is killed (a script's
/// background children included) and whatever it printed so far is used.
func runShell(_ command: String, input: Data) -> String {
    signal(SIGPIPE, SIG_IGN)   // a command that exits before reading its input must not kill the helper
    var toChild: [Int32] = [0, 0], fromChild: [Int32] = [0, 0]
    guard pipe(&toChild) == 0, pipe(&fromChild) == 0 else { return "" }
    var actions: posix_spawn_file_actions_t?
    var attributes: posix_spawnattr_t?
    posix_spawn_file_actions_init(&actions)
    posix_spawnattr_init(&attributes)
    defer {
        posix_spawn_file_actions_destroy(&actions)
        posix_spawnattr_destroy(&attributes)
    }
    posix_spawn_file_actions_adddup2(&actions, toChild[0], 0)
    posix_spawn_file_actions_adddup2(&actions, fromChild[1], 1)
    posix_spawn_file_actions_addopen(&actions, 2, "/dev/null", O_WRONLY, 0)
    for fd in [toChild[0], toChild[1], fromChild[0], fromChild[1]] { posix_spawn_file_actions_addclose(&actions, fd) }
    posix_spawnattr_setflags(&attributes, Int16(POSIX_SPAWN_SETPGROUP))
    posix_spawnattr_setpgroup(&attributes, 0)
    // Typed out: Xcode 26's Swift otherwise reads the literal's words as C pointers and won't build.
    let words: [String] = ["/bin/sh", "-c", command]
    let arguments: [UnsafeMutablePointer<CChar>?] = words.map { strdup($0) }
    defer { arguments.forEach { free($0) } }
    var pid: pid_t = 0
    let spawned = posix_spawn(&pid, "/bin/sh", &actions, &attributes, arguments + [nil], environ)
    close(toChild[0])
    close(fromChild[1])
    guard spawned == 0 else {
        close(toChild[1])
        close(fromChild[0])
        return ""
    }
    input.withUnsafeBytes { buffer in
        var offset = 0
        while offset < buffer.count {
            let written = write(toChild[1], buffer.baseAddress! + offset, buffer.count - offset)
            if written <= 0 { break }
            offset += written
        }
    }
    close(toChild[1])

    var output = Data()
    var chunk = [UInt8](repeating: 0, count: 4096)
    let deadline = Date().addingTimeInterval(10)
    while true {
        let remaining = Int32(deadline.timeIntervalSinceNow * 1000)
        guard remaining > 0 else { killpg(pid, SIGKILL); break }
        var poller = pollfd(fd: fromChild[0], events: Int16(POLLIN), revents: 0)
        let ready = poll(&poller, 1, remaining)
        if ready < 0, errno == EINTR { continue }
        if ready == 0 { killpg(pid, SIGKILL); break }
        let count = read(fromChild[0], &chunk, chunk.count)
        if count <= 0 { break }
        output.append(chunk, count: count)
    }
    close(fromChild[0])
    var status: Int32 = 0
    waitpid(pid, &status, 0)
    return String(decoding: output, as: UTF8.self)
}

let arguments = CommandLine.arguments.dropFirst()
if arguments.first == "statusline" {
    runStatusLine(previousArgument: arguments.dropFirst().first)
} else {
    do { try runHook(agent: arguments.first == "codex" ? .codex : .claude) } catch {}
}
exit(0)
