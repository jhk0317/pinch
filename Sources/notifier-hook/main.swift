// Claude Code hook helper. Claude Code runs it (async) for every hooked event with the event JSON
// on stdin. It drops one slim event file into the spool and exits. It must never fail a session,
// so every path ends in exit(0).
import Foundation
import NotifierCore

func run() throws {
    let input = FileHandle.standardInput.readDataToEndOfFile()
    let environment = ProcessInfo.processInfo.environment
    let paths: AppPaths
    if let override = environment[AppPaths.rootOverrideKey], !override.isEmpty {
        paths = AppPaths(root: URL(fileURLWithPath: override, isDirectory: true))
    } else if let executable = Bundle.main.executableURL?.resolvingSymlinksInPath() {
        paths = AppPaths(helperExecutable: executable)
    } else {
        return
    }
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

do { try run() } catch {}
exit(0)
