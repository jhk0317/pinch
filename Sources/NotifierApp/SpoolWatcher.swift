import Foundation

/// Calls `onChange` when files land in the spool directory: a vnode watch for immediacy,
/// plus a slow poll in case an event is missed.
@MainActor
final class SpoolWatcher {
    private var source: DispatchSourceFileSystemObject?
    private var timer: Timer?

    init(directory: URL, pollInterval: TimeInterval = 10, onChange: @escaping @MainActor @Sendable () -> Void) {
        let descriptor = open(directory.path, O_EVTONLY)
        if descriptor >= 0 {
            let source = DispatchSource.makeFileSystemObjectSource(fileDescriptor: descriptor, eventMask: .write, queue: .main)
            source.setEventHandler { MainActor.assumeIsolated { onChange() } }
            source.setCancelHandler { close(descriptor) }
            source.resume()
            self.source = source
        }
        let timer = Timer(timeInterval: pollInterval, repeats: true) { _ in
            MainActor.assumeIsolated { onChange() }
        }
        timer.tolerance = pollInterval / 2
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
    }

    func stop() {
        source?.cancel()
        timer?.invalidate()
    }
}
