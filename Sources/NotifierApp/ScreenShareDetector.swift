import CoreGraphics
import Darwin

/// Whether the screen is being shared, recorded or mirrored right now.
///
/// macOS has no public API for "another app is capturing the screen", so this asks SkyLight's
/// `CGSIsScreenWatcherPresent`, which flips while Zoom/Meet/OBS/the screenshot tool capture the screen
/// (checked on macOS 27 with a ScreenCaptureKit probe). It is looked up at runtime: if a future macOS
/// removes it, sharing simply reads as "not sharing". Display mirroring (presenting to a projector) uses
/// the public `CGDisplayIsInMirrorSet`.
enum ScreenShareDetector {
    private typealias WatcherFunction = @convention(c) () -> Bool

    private static let watcher: WatcherFunction? = {
        _ = dlopen("/System/Library/PrivateFrameworks/SkyLight.framework/SkyLight", RTLD_LAZY)
        guard let symbol = dlsym(UnsafeMutableRawPointer(bitPattern: -2), "CGSIsScreenWatcherPresent") else { return nil }
        return unsafeBitCast(symbol, to: WatcherFunction.self)
    }()

    static var isActive: Bool {
        if watcher?() == true { return true }
        var count: UInt32 = 0
        guard CGGetOnlineDisplayList(0, nil, &count) == .success, count > 0 else { return false }
        var displays = [CGDirectDisplayID](repeating: 0, count: Int(count))
        guard CGGetOnlineDisplayList(count, &displays, &count) == .success else { return false }
        return displays.contains { CGDisplayIsInMirrorSet($0) != 0 }
    }
}
