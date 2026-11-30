// Renders the DMG window background (drag Pinch → Applications) from the Clawd skin, at 1x and 2x,
// into one Retina-aware TIFF.
//   swift tools/dmg/make-background.swift [repo root] [variant a|b|c] [output dir, default Resources/DMG]
// Layout matches scripts/dmg-settings.py: a 640×400 window, 128 pt icons centred at (170, 190) and
// (470, 190), labels just below them, and Finder's status bar over the bottom ~28 pt.
import AppKit

let args = CommandLine.arguments
let root = URL(fileURLWithPath: args.count > 1 ? args[1] : FileManager.default.currentDirectoryPath)
let variant = args.count > 2 ? args[2] : "b"
let outDir = URL(fileURLWithPath: args.count > 3 ? args[3] : root.appendingPathComponent("Resources/DMG").path)

let skin = try JSONSerialization.jsonObject(with: Data(contentsOf: root.appendingPathComponent("Resources/Skins/clawd/skin.json"))) as! [String: Any]
let spriteSize = skin["size"] as! [Int]
let palette = skin["palette"] as! [String: String]
let frames = skin["frames"] as! [String: [String]]

let canvas = CGSize(width: 640, height: 400)
let leftIcon = CGPoint(x: 170, y: 190), rightIcon = CGPoint(x: 470, y: 190)

func color(_ hex: String, _ alpha: CGFloat = 1) -> NSColor {
    let v = UInt32(hex.dropFirst(), radix: 16)!
    return NSColor(srgbRed: CGFloat((v >> 16) & 0xFF) / 255, green: CGFloat((v >> 8) & 0xFF) / 255, blue: CGFloat(v & 0xFF) / 255, alpha: alpha)
}

let terracotta = color("#D97757"), ink = color("#8F4A31"), soft = color("#B98A72")

func rounded(_ size: CGFloat, _ weight: NSFont.Weight) -> NSFont {
    let base = NSFont.systemFont(ofSize: size, weight: weight)
    return NSFont(descriptor: base.fontDescriptor.withDesign(.rounded) ?? base.fontDescriptor, size: size) ?? base
}

/// Centred text with its top at `y`.
func text(_ string: String, centerX: CGFloat, y: CGFloat, font: NSFont, color: NSColor) {
    let attributed = NSAttributedString(string: string, attributes: [.font: font, .foregroundColor: color])
    let size = attributed.size()
    attributed.draw(at: CGPoint(x: (centerX - size.width / 2).rounded(), y: y))
}

/// The pixel sprite with its top-left corner at `origin`, `scale` points per pixel.
func sprite(_ frame: String, at origin: CGPoint, scale: CGFloat) {
    for (y, row) in frames[frame]!.enumerated() {
        for (x, ch) in row.enumerated() where ch != "." {
            color(palette[String(ch)]!).setFill()
            CGRect(x: origin.x + CGFloat(x) * scale, y: origin.y + CGFloat(y) * scale, width: scale, height: scale).fill()
        }
    }
}

func spriteSizeAt(_ scale: CGFloat) -> CGSize { CGSize(width: CGFloat(spriteSize[0]) * scale, height: CGFloat(spriteSize[1]) * scale) }

func backdrop() {
    NSGradient(starting: color("#FDF7F0"), ending: color("#F6E8D8"))!.draw(in: CGRect(origin: .zero, size: canvas), angle: 90)
    // Faint dot grid, kept away from the icon labels so Finder's text stays clean.
    color("#E8D3BD", 0.55).setFill()
    for gx in stride(from: 10.0, through: canvas.width, by: 20) {
        for gy in stride(from: 10.0, through: canvas.height, by: 20) {
            NSBezierPath(ovalIn: CGRect(x: gx - 1, y: gy - 1, width: 2, height: 2)).fill()
        }
    }
}

/// A point on the quadratic curve p0 → p2 with control c.
func quad(_ p0: CGPoint, _ c: CGPoint, _ p2: CGPoint, _ t: CGFloat) -> CGPoint {
    let u = 1 - t
    return CGPoint(x: u * u * p0.x + 2 * u * t * c.x + t * t * p2.x, y: u * u * p0.y + 2 * u * t * c.y + t * t * p2.y)
}

/// A: Clawd walks across on a trail of little footprints.
func drawFootprints() {
    text("Drag Pinch into Applications", centerX: canvas.width / 2, y: 34, font: rounded(20, .bold), color: ink)
    let p0 = CGPoint(x: 252, y: 186), c = CGPoint(x: 320, y: 112), p2 = CGPoint(x: 386, y: 186)
    for i in 0...11 {
        let t = CGFloat(i) / 11
        let p = quad(p0, c, p2, t)
        let side: CGFloat = i % 2 == 0 ? -3.5 : 3.5
        terracotta.withAlphaComponent(0.25 + 0.5 * t).setFill()
        CGRect(x: (p.x - 1.5).rounded(), y: (p.y + side - 1.5).rounded(), width: 3, height: 3).fill()
    }
    // Pixel chevron at the end of the trail.
    terracotta.setFill()
    for (dx, dy) in [(0, -8), (4, -4), (8, 0), (4, 4), (0, 8), (-4, -8), (0, -4), (4, 0), (0, 4), (-4, 8)] {
        CGRect(x: p2.x + 4 + CGFloat(dx), y: p2.y - 2 + CGFloat(dy), width: 4, height: 4).fill()
    }
    let s = spriteSizeAt(3)
    let top = quad(p0, c, p2, 0.5)
    sprite("idle", at: CGPoint(x: (top.x - s.width / 2).rounded(), y: (top.y - s.height - 2).rounded()), scale: 3)
    text("then open Pinch from Applications", centerX: canvas.width / 2, y: 318, font: rounded(12, .medium), color: soft)
}

/// B: Clawd asks you, in the same speech bubble the app uses.
func drawBubble() {
    let bubble = CGRect(x: 205, y: 36, width: 230, height: 46)
    let tail = NSBezierPath()
    tail.move(to: CGPoint(x: 310, y: bubble.maxY - 1))
    tail.line(to: CGPoint(x: 320, y: bubble.maxY + 11))
    tail.line(to: CGPoint(x: 330, y: bubble.maxY - 1))
    tail.close()
    let shape = NSBezierPath(roundedRect: bubble, xRadius: 16, yRadius: 16)
    shape.append(tail)
    NSGraphicsContext.saveGraphicsState()
    let shadow = NSShadow()
    shadow.shadowColor = color("#8F4A31", 0.16)
    shadow.shadowBlurRadius = 10
    shadow.shadowOffset = CGSize(width: 0, height: -2)
    shadow.set()
    NSColor.white.setFill()
    shape.fill()
    NSGraphicsContext.restoreGraphicsState()
    text("Pop me into Applications!", centerX: bubble.midX, y: bubble.minY + 13, font: rounded(15, .bold), color: ink)
    let s = spriteSizeAt(4)
    sprite("idle", at: CGPoint(x: (canvas.width / 2 - s.width / 2).rounded(), y: 104), scale: 4)
    // Chunky rounded arrow at icon height.
    let y = leftIcon.y
    let shaft = NSBezierPath(roundedRect: CGRect(x: 256, y: y - 6, width: 104, height: 12), xRadius: 6, yRadius: 6)
    let head = NSBezierPath()
    head.move(to: CGPoint(x: 350, y: y - 17))
    head.line(to: CGPoint(x: 384, y: y))
    head.line(to: CGPoint(x: 350, y: y + 17))
    head.close()
    head.lineJoinStyle = .round
    head.lineWidth = 6
    terracotta.setFill()
    terracotta.setStroke()
    shaft.fill()
    head.fill()
    head.stroke()
    text("then open it from Launchpad or Spotlight", centerX: canvas.width / 2, y: 318, font: rounded(12, .medium), color: soft)
}

/// C: three keycaps — tak, ta, tak — with Clawd hopping across.
func drawKeycaps() {
    text("Drag Pinch into Applications", centerX: canvas.width / 2, y: 34, font: rounded(20, .bold), color: ink)
    let xs: [CGFloat] = [270, 320, 370]
    let drops: [CGFloat] = [0, 4, 0]
    for (i, x) in xs.enumerated() {
        let key = CGRect(x: x - 19, y: leftIcon.y - 19 + drops[i], width: 38, height: 38)
        color("#E2CBB4").setFill()
        NSBezierPath(roundedRect: key.offsetBy(dx: 0, dy: 3), xRadius: 8, yRadius: 8).fill()
        color("#FFFDFA").setFill()
        NSBezierPath(roundedRect: key, xRadius: 8, yRadius: 8).fill()
        color("#EAD9C6").setStroke()
        let rim = NSBezierPath(roundedRect: key.insetBy(dx: 0.5, dy: 0.5), xRadius: 8, yRadius: 8)
        rim.lineWidth = 1
        rim.stroke()
        text("→", centerX: key.midX, y: key.minY + 7, font: rounded(18, .heavy), color: terracotta)
    }
    text("tak", centerX: xs[0], y: leftIcon.y - 44, font: rounded(10, .bold), color: soft)
    text("tak", centerX: xs[2], y: leftIcon.y - 44, font: rounded(10, .bold), color: soft)
    let s = spriteSizeAt(3)
    sprite("typeA", at: CGPoint(x: (xs[1] - s.width / 2).rounded(), y: leftIcon.y - 19 + drops[1] - s.height - 12), scale: 3)
    text("then open Pinch from Applications", centerX: canvas.width / 2, y: 318, font: rounded(12, .medium), color: soft)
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
    switch variant {
    case "a": drawFootprints()
    case "c": drawKeycaps()
    default: drawBubble()
    }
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
print(tiffutil.terminationStatus == 0 ? "wrote \(outDir.path)/background.tiff (variant \(variant))" : "tiffutil failed")
