// Renders Resources/AppIcon.icns from the Clawd skin: the pixel sprite, crisp at every size,
// on a warm rounded-square background that follows the macOS icon grid.
//   swift tools/icon/make-icon.swift
import AppKit

let root = URL(fileURLWithPath: CommandLine.arguments.count > 1 ? CommandLine.arguments[1] : FileManager.default.currentDirectoryPath)
let skinURL = root.appendingPathComponent("Resources/Skins/clawd/skin.json")
let skin = try JSONSerialization.jsonObject(with: Data(contentsOf: skinURL)) as! [String: Any]
let size = skin["size"] as! [Int]
let palette = skin["palette"] as! [String: String]
let rows = (skin["frames"] as! [String: [String]])["idle"]!

func color(_ hex: String) -> NSColor {
    let v = UInt32(hex.dropFirst(), radix: 16)!
    return NSColor(srgbRed: CGFloat((v >> 16) & 0xFF) / 255, green: CGFloat((v >> 8) & 0xFF) / 255, blue: CGFloat(v & 0xFF) / 255, alpha: 1)
}

/// One icon image at `pixels` × `pixels`.
func render(_ pixels: Int) -> NSBitmapImageRep {
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: pixels, pixelsHigh: pixels, bitsPerSample: 8,
                               samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
                               bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    let s = CGFloat(pixels) / 1024
    // macOS icon grid: 824×824 body inset 100 pt, corner radius ≈ 185.
    let body = NSRect(x: 100 * s, y: 100 * s, width: 824 * s, height: 824 * s)
    let shape = NSBezierPath(roundedRect: body, xRadius: 185 * s, yRadius: 185 * s)
    NSGradient(starting: color("#FBF1E4"), ending: color("#EFD9C3"))!.draw(in: shape, angle: -90)
    NSColor(white: 0, alpha: 0.08).setStroke()
    shape.lineWidth = max(1, 4 * s)
    shape.stroke()
    // Sprite: integer pixel scale, centred a little below the middle.
    let scale = floor(560 * s / CGFloat(size[0]))
    if scale >= 1 {
        let width = scale * CGFloat(size[0]), height = scale * CGFloat(size[1])
        let origin = NSPoint(x: round((CGFloat(pixels) - width) / 2), y: round((CGFloat(pixels) - height) / 2 - 20 * s))
        for (y, row) in rows.enumerated() {
            for (x, ch) in row.enumerated() where ch != "." {
                color(palette[String(ch)]!).setFill()
                NSRect(x: origin.x + CGFloat(x) * scale, y: origin.y + CGFloat(size[1] - 1 - y) * scale, width: scale, height: scale).fill()
            }
        }
    }
    NSGraphicsContext.restoreGraphicsState()
    return rep
}

let iconset = FileManager.default.temporaryDirectory.appendingPathComponent("AppIcon-\(UUID().uuidString).iconset")
try FileManager.default.createDirectory(at: iconset, withIntermediateDirectories: true)
for base in [16, 32, 128, 256, 512] {
    for factor in [1, 2] {
        let name = factor == 1 ? "icon_\(base)x\(base).png" : "icon_\(base)x\(base)@2x.png"
        try render(base * factor).representation(using: .png, properties: [:])!.write(to: iconset.appendingPathComponent(name))
    }
}
let output = root.appendingPathComponent("Resources/AppIcon.icns")
let iconutil = Process()
iconutil.executableURL = URL(fileURLWithPath: "/usr/bin/iconutil")
iconutil.arguments = ["-c", "icns", iconset.path, "-o", output.path]
try iconutil.run()
iconutil.waitUntilExit()
try render(512).representation(using: .png, properties: [:])!.write(to: root.appendingPathComponent("docs/icon-preview.png"))
try? FileManager.default.removeItem(at: iconset)
print(iconutil.terminationStatus == 0 ? "wrote \(output.path)" : "iconutil failed")
