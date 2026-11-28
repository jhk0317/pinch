import AppKit
import NotifierCore

/// Turns skin frames into crisp, nearest-neighbour scaled images.
enum SpriteRenderer {
    static func cgImage(skin: Skin, frame: String) -> CGImage? {
        guard let bytes = try? skin.rgba(frame: frame),
              let provider = CGDataProvider(data: Data(bytes) as CFData)
        else { return nil }
        return CGImage(
            width: skin.width, height: skin.height, bitsPerComponent: 8, bitsPerPixel: 32,
            bytesPerRow: skin.width * 4, space: CGColorSpace(name: CGColorSpace.sRGB)!,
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
