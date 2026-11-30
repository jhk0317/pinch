// Renders the DMG window background (drag Pinch → Applications) from the Clawd skin, at 1x and 2x,
// into one Retina-aware TIFF. No words: the picture carries the instruction.
//   swift tools/dmg/make-background.swift [repo root] [output dir, default Resources/DMG]
// Layout matches scripts/dmg-settings.py: a 640×400 window, 128 pt icons centred at (170, 190) and
// (470, 190), labels just below them, and Finder's status bar over the bottom ~28 pt.
import AppKit

let args = CommandLine.arguments
let root = URL(fileURLWithPath: args.count > 1 ? args[1] : FileManager.default.currentDirectoryPath)
let outDir = URL(fileURLWithPath: args.count > 2 ? args[2] : root.appendingPathComponent("Resources/DMG").path)

let skin = try JSONSerialization.jsonObject(with: Data(contentsOf: root.appendingPathComponent("Resources/Skins/clawd/skin.json"))) as! [String: Any]
let spriteSize = skin["size"] as! [Int]
let palette = skin["palette"] as! [String: String]
let frames = skin["frames"] as! [String: [String]]

let canvas = CGSize(width: 640, height: 400)
let iconY: CGFloat = 190

func color(_ hex: String, _ alpha: CGFloat = 1) -> NSColor {
    let v = UInt32(hex.dropFirst(), radix: 16)!
    return NSColor(srgbRed: CGFloat((v >> 16) & 0xFF) / 255, green: CGFloat((v >> 8) & 0xFF) / 255, blue: CGFloat(v & 0xFF) / 255, alpha: alpha)
}

let terracotta = color("#D97757")

/// Pixel art from rows of "X" and ".", top-left at `origin`, `unit` points per pixel.
func pixels(_ rows: [String], at origin: CGPoint, unit: CGFloat, color fill: NSColor) {
    fill.setFill()
    for (y, row) in rows.enumerated() {
        for (x, ch) in row.enumerated() where ch == "X" {
            CGRect(x: origin.x + CGFloat(x) * unit, y: origin.y + CGFloat(y) * unit, width: unit, height: unit).fill()
        }
    }
}

/// A chunky pixel ">" (5 × 7 pixels), centred on `center`.
let chevron = ["XX...", ".XX..", "..XX.", "...XX", "..XX.", ".XX..", "XX..."]
func pixelChevron(center: CGPoint, unit: CGFloat, color fill: NSColor = terracotta) {
    pixels(chevron, at: CGPoint(x: (center.x - 2.5 * unit).rounded(), y: (center.y - 3.5 * unit).rounded()), unit: unit, color: fill)
}

/// The Clawd sprite with its top-left corner at `origin`, `scale` points per pixel.
func sprite(_ frame: String, at origin: CGPoint, scale: CGFloat) {
    for (y, row) in frames[frame]!.enumerated() {
        for (x, ch) in row.enumerated() where ch != "." {
            color(palette[String(ch)]!).setFill()
            CGRect(x: origin.x + CGFloat(x) * scale, y: origin.y + CGFloat(y) * scale, width: scale, height: scale).fill()
        }
    }
}

/// Clawd standing with its feet at `feet` (bottom centre).
func clawd(_ frame: String = "idle", feet: CGPoint, scale: CGFloat) {
    let width = CGFloat(spriteSize[0]) * scale, height = CGFloat(spriteSize[1]) * scale
    sprite(frame, at: CGPoint(x: (feet.x - width / 2).rounded(), y: (feet.y - height).rounded()), scale: scale)
}

/// A flat keycap: cap face over a darker skirt. `pressed` sinks it a little (the "ta" in tak-ta-tak).
func keycap(center: CGPoint, size: CGFloat, pressed: Bool = false) -> CGRect {
    let sink: CGFloat = pressed ? 3 : 0
    let face = CGRect(x: center.x - size / 2, y: center.y - size / 2 + sink, width: size, height: size)
    let radius = size * 0.22
    color("#E3CDB6").setFill()
    NSBezierPath(roundedRect: face.offsetBy(dx: 0, dy: pressed ? 2 : 4), xRadius: radius, yRadius: radius).fill()
    color("#FFFCF7").setFill()
    NSBezierPath(roundedRect: face, xRadius: radius, yRadius: radius).fill()
    color("#EBDAC7").setStroke()
    let rim = NSBezierPath(roundedRect: face.insetBy(dx: 0.5, dy: 0.5), xRadius: radius, yRadius: radius)
    rim.lineWidth = 1
    rim.stroke()
    return face
}

func backdrop() {
    color("#FBF4EB").setFill()
    CGRect(origin: .zero, size: canvas).fill()
    // Faint dot grid.
    color("#E8D3BD", 0.55).setFill()
    for gx in stride(from: 10.0, through: canvas.width, by: 20) {
        for gy in stride(from: 10.0, through: canvas.height, by: 20) {
            NSBezierPath(ovalIn: CGRect(x: gx - 1, y: gy - 1, width: 2, height: 2)).fill()
        }
    }
}

/// Three keycaps (tak-ta-tak, the middle one pressed) printed with pixel chevrons; Clawd hops on the middle key.
func drawKeycapChevrons() {
    let xs: [CGFloat] = [266, 320, 374]
    for (i, x) in xs.enumerated() {
        let face = keycap(center: CGPoint(x: x, y: iconY), size: 40, pressed: i == 1)
        pixelChevron(center: CGPoint(x: face.midX + 1, y: face.midY), unit: 2.5)
    }
    clawd("typeA", feet: CGPoint(x: xs[1], y: iconY - 20 + 3 - 10), scale: 3)
}

func render(scale: CGFloat) -> NSBitmapImageRep {
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(canvas.width * scale), pixelsHigh: Int(canvas.height * scale),
                               bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
                               bytesPerRow: 0, bitsPerPixel: 0)!
    let context = NSGraphicsContext(bitmapImageRep: rep)!   // works in pixels until rep.size is set below
    let cg = context.cgContext
    cg.translateBy(x: 0, y: canvas.height * scale)
    cg.scaleBy(x: scale, y: -scale)
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(cgContext: cg, flipped: true)
    backdrop()
    drawKeycapChevrons()
    NSGraphicsContext.restoreGraphicsState()
    rep.size = canvas   // 72 dpi at 1x, 144 dpi at 2x
    return rep
}

try FileManager.default.createDirectory(at: outDir, withIntermediateDirectories: true)
// The PNGs are only an intermediate step; the repo keeps the TIFF.
let work = FileManager.default.temporaryDirectory.appendingPathComponent("dmg-background-\(UUID().uuidString)")
try FileManager.default.createDirectory(at: work, withIntermediateDirectories: true)
defer { try? FileManager.default.removeItem(at: work) }
let one = work.appendingPathComponent("background.png"), two = work.appendingPathComponent("background@2x.png")
try render(scale: 1).representation(using: .png, properties: [:])!.write(to: one)
try render(scale: 2).representation(using: .png, properties: [:])!.write(to: two)
// One multi-resolution TIFF so Finder picks the sharp version on Retina screens.
let tiffutil = Process()
tiffutil.executableURL = URL(fileURLWithPath: "/usr/bin/tiffutil")
tiffutil.arguments = ["-cathidpicheck", one.path, two.path, "-out", outDir.appendingPathComponent("background.tiff").path]
tiffutil.standardOutput = FileHandle.nullDevice
try tiffutil.run()
tiffutil.waitUntilExit()
print(tiffutil.terminationStatus == 0 ? "wrote \(outDir.path)/background.tiff" : "tiffutil failed")
