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
