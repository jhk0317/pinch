// Renders Resources/AppIcon.icns (and docs/icon-preview.png) from the Clawd skin: the pixel sprite on
// a flat night-brown rounded square that follows the macOS icon grid, with a pixel speech bubble
// holding a "!" (a session needs you). Flat colours only, crisp at every size.
//   swift tools/icon/make-icon.swift
import AppKit

let root = URL(fileURLWithPath: CommandLine.arguments.count > 1 ? CommandLine.arguments[1] : FileManager.default.currentDirectoryPath)
let skinURL = root.appendingPathComponent("Resources/Skins/clawd/skin.json")
let skin = try JSONSerialization.jsonObject(with: Data(contentsOf: skinURL)) as! [String: Any]
let size = skin["size"] as! [Int]
let palette = skin["palette"] as! [String: String]
let rows = (skin["frames"] as! [String: [String]])["idle"]!

func color(_ hex: String, _ alpha: CGFloat = 1) -> NSColor {
    let v = UInt32(hex.dropFirst(), radix: 16)!
    return NSColor(srgbRed: CGFloat((v >> 16) & 0xFF) / 255, green: CGFloat((v >> 8) & 0xFF) / 255, blue: CGFloat(v & 0xFF) / 255, alpha: alpha)
}

let night = color("#211C1A"), cream = color("#FBF1E4")

/// The pixel speech bubble (b) with its "!" (i), drawn on the 1024 grid.
let bubble = [
    ".bbbbbbb.",
    "bbbbibbbb",
    "bbbbibbbb",
    "bbbbibbbb",
    "bbbbbbbbb",
    "bbbbibbbb",
    ".bbbbbbb.",
    "bb.......",
    "b........",
]

/// One icon image at `pixels` × `pixels`. Layout is on a 1024 grid with the origin at the top left.
func render(_ pixels: Int) -> NSBitmapImageRep {
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: pixels, pixelsHigh: pixels, bitsPerSample: 8,
                               samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
                               bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    let s = CGFloat(pixels) / 1024
    let height = CGFloat(pixels)
    /// A square of `side` pixels whose top-left corner sits at (x, y) in pixels from the top left.
    func cell(_ x: CGFloat, _ y: CGFloat, _ side: CGFloat) -> NSRect { NSRect(x: x, y: height - y - side, width: side, height: side) }

    // macOS icon grid: 824×824 body inset 100 pt, corner radius ≈ 185. A faint light edge keeps the
    // dark tile from melting into a dark Dock.
    let body = NSRect(x: 100 * s, y: 100 * s, width: 824 * s, height: 824 * s)
    let shape = NSBezierPath(roundedRect: body, xRadius: 185 * s, yRadius: 185 * s)
    night.setFill()
    shape.fill()
    NSColor(white: 1, alpha: 0.10).setStroke()
    shape.lineWidth = max(1, 4 * s)
    shape.stroke()

    // Clawd: integer pixel scale, lower left of centre. Its eyes take the tile colour.
    let scale = max(1, floor(448 * s / CGFloat(size[0])))
    let spriteWidth = scale * CGFloat(size[0]), spriteHeight = scale * CGFloat(size[1])
    let left = round(440 * s - spriteWidth / 2), top = round(600 * s - spriteHeight / 2)
    for (y, row) in rows.enumerated() {
        for (x, ch) in row.enumerated() where ch != "." {
            (ch == "e" ? night : color(palette[String(ch)]!)).setFill()
            cell(left + CGFloat(x) * scale, top + CGFloat(y) * scale, scale).fill()
        }
    }

    // The bubble, upper right, on its own integer pixel scale.
    let unit = max(1, round(22 * s))
    let bubbleLeft = round(586 * s), bubbleTop = round(228 * s)
    for (y, row) in bubble.enumerated() {
        for (x, ch) in row.enumerated() where ch != "." {
            (ch == "i" ? color(palette["o"]!) : cream).setFill()
            cell(bubbleLeft + CGFloat(x) * unit, bubbleTop + CGFloat(y) * unit, unit).fill()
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
