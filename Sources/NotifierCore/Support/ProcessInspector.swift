import Darwin
import Foundation

/// Process facts via `sysctl(KERN_PROC_PID)`. Fast enough to call from the hook helper.
public enum ProcessInspector {
    /// The claude process that ran the hook. Claude Code exports `CLAUDE_PID`, and the hook's
    /// direct parent is the claude process (docs/verification.md). The kernel name is the
    /// version number (e.g. `2.1.332`), so matching ancestors by name would not work.
    public static func claudePID(environment: [String: String], parentPID: Int32) -> Int32 {
        if let raw = environment["CLAUDE_PID"], let pid = Int32(raw), pid > 1 { return pid }
        return parentPID
    }

    /// The `codex` process that ran the hook: the parent, or the one above the shell Codex ran the command with.
    public static func codexPID(parentPID: Int32) -> Int32 {
        ([parentPID] + ancestors(of: parentPID).prefix(3)).first { name(of: $0) == "codex" } ?? parentPID
    }

    /// `codex app-server`: a background server, or the one VS Code or the ChatGPT app starts.
    public static func isCodexServer(_ pid: Int32) -> Bool {
        arguments(of: pid)?.arguments.contains("app-server") ?? false
    }

    /// The `codex` programs running in a terminal, with what tells their tab.
    public static func codexTerminals() -> [TerminalProcess] {
        userProcesses().compactMap { pid in
            guard name(of: pid) == "codex", let tty = ttyPath(of: pid), let details = arguments(of: pid),
                  !details.arguments.contains(where: { ["app-server", "exec", "e", "mcp-server"].contains($0) }),
                  let cwd = workingDirectory(of: pid) else { return nil }
            return TerminalProcess(pid: pid, tty: tty, cwd: cwd, environment: details.environment)
        }
    }

    private static func userProcesses() -> [Int32] {
        var mib: [Int32] = [CTL_KERN, KERN_PROC, KERN_PROC_UID, Int32(bitPattern: getuid())]
        var size = 0
        guard sysctl(&mib, u_int(mib.count), nil, &size, nil, 0) == 0 else { return [] }
        size += 32 * MemoryLayout<kinfo_proc>.stride   // some may start meanwhile
        var list = [kinfo_proc](repeating: kinfo_proc(), count: size / MemoryLayout<kinfo_proc>.stride)
        guard sysctl(&mib, u_int(mib.count), &list, &size, nil, 0) == 0 else { return [] }
        return list.prefix(size / MemoryLayout<kinfo_proc>.stride).map(\.kp_proc.p_pid)
    }

    static func workingDirectory(of pid: Int32) -> String? {
        var info = proc_vnodepathinfo()
        let size = Int32(MemoryLayout<proc_vnodepathinfo>.stride)
        guard proc_pidinfo(pid, PROC_PIDVNODEPATHINFO, 0, &info, size) == size else { return nil }
        return withUnsafeBytes(of: &info.pvi_cdir.vip_path) { String(decoding: $0.prefix { $0 != 0 }, as: UTF8.self) }
    }

    /// A process's arguments and environment (`KERN_PROCARGS2`: argc, the path, padding, then both lists).
    static func arguments(of pid: Int32) -> (arguments: [String], environment: [String: String])? {
        var mib: [Int32] = [CTL_KERN, KERN_PROCARGS2, pid]
        var size = 0
        guard sysctl(&mib, 3, nil, &size, nil, 0) == 0, size > 4 else { return nil }
        var buffer = [UInt8](repeating: 0, count: size)
        guard sysctl(&mib, 3, &buffer, &size, nil, 0) == 0, size > 4 else { return nil }
        return parseArguments(Array(buffer.prefix(size)))
    }

    static func parseArguments(_ buffer: [UInt8]) -> (arguments: [String], environment: [String: String])? {
        guard buffer.count > 4 else { return nil }
        let count = Int(buffer[0]) | Int(buffer[1]) << 8 | Int(buffer[2]) << 16 | Int(buffer[3]) << 24
        var rest = buffer[4...].drop { $0 != 0 }.drop { $0 == 0 }
        var words: [String] = []
        while !rest.isEmpty {
            let word = rest.prefix { $0 != 0 }
            if word.isEmpty && words.count >= count { break }   // the end of the environment
            words.append(String(decoding: word, as: UTF8.self))
            rest = rest.dropFirst(word.count + 1)
        }
        guard words.count >= count else { return nil }
        var environment: [String: String] = [:]
        for word in words.dropFirst(count) {
            guard let equals = word.firstIndex(of: "=") else { continue }
            environment[String(word[..<equals])] = String(word[word.index(after: equals)...])
        }
        return (Array(words.prefix(count)), environment)
    }

    public static func parentPID(of pid: Int32) -> Int32? {
        info(pid).map { $0.kp_eproc.e_ppid }
    }

    /// The parent chain above `pid`, nearest first, ending before launchd.
    public static func ancestors(of pid: Int32) -> [Int32] {
        var chain: [Int32] = []
        var current = pid
        while chain.count < 64, let parent = parentPID(of: current), parent > 1, parent != current {
            chain.append(parent)
            current = parent
        }
        return chain
    }

    public static func name(of pid: Int32) -> String? {
        guard var info = info(pid) else { return nil }
        return withUnsafeBytes(of: &info.kp_proc.p_comm) { raw in
            String(decoding: raw.prefix(while: { $0 != 0 }), as: UTF8.self)
        }
    }

    /// `/dev/ttysNNN` for the process's controlling terminal, or nil when it has none.
    public static func ttyPath(of pid: Int32) -> String? {
        guard let info = info(pid) else { return nil }
        let device = info.kp_eproc.e_tdev
        guard device != -1, let name = devname(device, S_IFCHR) else { return nil }
        return "/dev/" + String(cString: name)
    }

    private static func info(_ pid: Int32) -> kinfo_proc? {
        var info = kinfo_proc()
        var size = MemoryLayout<kinfo_proc>.stride
        var mib: [Int32] = [CTL_KERN, KERN_PROC, KERN_PROC_PID, pid]
        guard sysctl(&mib, u_int(mib.count), &info, &size, nil, 0) == 0, size > 0 else { return nil }
        return info
    }
}
