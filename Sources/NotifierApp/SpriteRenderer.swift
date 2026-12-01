import AppKit
import NotifierCore

/// Turns skin frames into crisp, nearest-neighbour scaled images.
enum SpriteRenderer {
    static func cgImage(skin: Skin, frame: String) -> CGImage? {
        guard let bytes = try? skin.rgba(frame: frame) else { return nil }
        return cgImage(bytes: bytes, width: skin.width, height: skin.height)
    }

    /// An on-screen frame (stage size), falling back to the body frame as `Skin.stageRows` does.
    static func cgImage(skin: Skin, stageFrame: String) -> CGImage? {
        guard let bytes = try? skin.rgba(stageFrame: stageFrame) else { return nil }
        return cgImage(bytes: bytes, width: skin.stageWidth, height: skin.stageHeight)
    }

    private static func cgImage(bytes: [UInt8], width: Int, height: Int) -> CGImage? {
        guard let provider = CGDataProvider(data: Data(bytes) as CFData) else { return nil }
        return CGImage(
            width: width, height: height, bitsPerComponent: 8, bitsPerPixel: 32,
            bytesPerRow: width * 4, space: CGColorSpace(name: CGColorSpace.sRGB)!,
            bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedLast.rawValue),
            provider: provider, decode: nil, shouldInterpolate: false, intent: .defaultIntent)
    }

    /// An NSImage of `size` points that redraws the pixels without smoothing at any resolution.
    static func image(skin: Skin, frame: String, size: NSSize) -> NSImage {
        let cg = cgImage(skin: skin, frame: frame)
        return NSImage(size: size, flipped: false) { rect in
            guard let cg, let context = NSGraphicsContext.current?.cgContext else { return false }
            context.interpolationQuality = .none
            context.draw(cg, in: rect)
            return true
        }
    }
}
