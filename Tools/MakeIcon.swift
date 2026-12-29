// From the project root, run: swift Tools/MakeIcon.swift
// Draw all sizes from scratch to keep the hourglass legible in small Finder rows.
import AppKit

func ink(_ rgb: Int, _ alpha: CGFloat = 1) -> CGColor {
    CGColor(srgbRed: CGFloat(rgb >> 16) / 255, green: CGFloat(rgb >> 8 & 255) / 255,
            blue: CGFloat(rgb & 255) / 255, alpha: alpha)
}

func blend(_ colors: [CGColor]) -> CGGradient {
    CGGradient(colorsSpace: CGColorSpace(name: CGColorSpace.sRGB)!, colors: colors as CFArray, locations: nil)!
}

func tilePath() -> CGPath {
    let p = CGMutablePath()
    p.move(to: CGPoint(x: 368, y: 100))
    p.addLine(to: CGPoint(x: 656, y: 100))
    p.addCurve(to: CGPoint(x: 924, y: 368), control1: CGPoint(x: 858, y: 100), control2: CGPoint(x: 924, y: 166))
    p.addLine(to: CGPoint(x: 924, y: 656))
    p.addCurve(to: CGPoint(x: 656, y: 924), control1: CGPoint(x: 924, y: 858), control2: CGPoint(x: 858, y: 924))
    p.addLine(to: CGPoint(x: 368, y: 924))
    p.addCurve(to: CGPoint(x: 100, y: 656), control1: CGPoint(x: 166, y: 924), control2: CGPoint(x: 100, y: 858))
    p.addLine(to: CGPoint(x: 100, y: 368))
    p.addCurve(to: CGPoint(x: 368, y: 100), control1: CGPoint(x: 100, y: 166), control2: CGPoint(x: 166, y: 100))
    p.closeSubpath()
    return p
}

// The mark is made from two identical bands, rotated half a turn.
// Subtract the gap at the underpass so the tile shows through at every scale.
func hourglassBand(in ctx: CGContext, side: Int) {
    let width: CGFloat = side <= 16 ? 67 : (side <= 32 ? 63 : (side <= 64 ? 58 : 56))
    let gap: CGFloat = side <= 16 ? 40 : (side <= 32 ? 30 : (side <= 64 ? 23 : 20))
    let y: CGFloat = 269, apex: CGFloat = 688, span: CGFloat = 324, radius: CGFloat = 74
    let left = CGPoint(x: 512 - span, y: y)
    let right = CGPoint(x: 512 + span, y: y)
    let tip = CGPoint(x: 512, y: apex)
    let loop = CGMutablePath()
    loop.move(to: CGPoint(x: 512, y: y))
    loop.addArc(tangent1End: right, tangent2End: tip, radius: radius)
    loop.addArc(tangent1End: tip, tangent2End: left, radius: radius)
    loop.addArc(tangent1End: left, tangent2End: right, radius: radius)
    loop.closeSubpath()

    let slope = (apex - y) / span
    let crossing = 512 + (apex - 512) / slope
    let reach: CGFloat = 53
    let lowerBand = CGMutablePath()
    lowerBand.move(to: CGPoint(x: crossing - reach, y: 512 - reach * slope))
    lowerBand.addLine(to: CGPoint(x: crossing + reach, y: 512 + reach * slope))
    ctx.saveGState()
    ctx.addRect(CGRect(x: 0, y: 0, width: 1024, height: 1024))
    ctx.addPath(lowerBand.copy(strokingWithWidth: width + 2 * gap, lineCap: .butt, lineJoin: .round, miterLimit: 1))
    ctx.clip(using: .evenOdd)
    ctx.setStrokeColor(ink(0x101012))
    ctx.setLineWidth(width)
    ctx.addPath(loop)
    ctx.strokePath()
    ctx.restoreGState()
}

func render(_ side: Int) throws -> Data {
    let space = CGColorSpace(name: CGColorSpace.sRGB)!
    let ctx = CGContext(data: nil, width: side, height: side, bitsPerComponent: 8, bytesPerRow: 0,
                        space: space, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    let scale = CGFloat(side) / 1024
    ctx.translateBy(x: 0, y: CGFloat(side))
    ctx.scaleBy(x: scale, y: -scale)

    // Keep the white tile readable on both light and dark desktops.
    let tile = tilePath()
    ctx.saveGState()
    ctx.setShadow(offset: CGSize(width: 0, height: -14 * scale), blur: 22 * scale, color: ink(0x0b0b13, 0.17))
    ctx.addPath(tile)
    ctx.setFillColor(ink(0xebebed))
    ctx.fillPath()
    ctx.restoreGState()

    let top = CGPoint(x: 512, y: 110), bottom = CGPoint(x: 512, y: 970)
    ctx.saveGState()
    ctx.addPath(tile)
    ctx.clip()
    ctx.drawLinearGradient(blend([ink(0xffffff), ink(0xfdfdfe), ink(0xf0f0f2)]), start: top, end: bottom,
                           options: [.drawsBeforeStartLocation, .drawsAfterEndLocation])
    if side >= 64 {
        ctx.addPath(tile.copy(strokingWithWidth: 11, lineCap: .round, lineJoin: .round, miterLimit: 2))
        ctx.clip()
        ctx.drawLinearGradient(blend([ink(0xffffff), ink(0x646466, 0.07), ink(0x19191e, 0.14)]),
            start: CGPoint(x: 512, y: 134), end: CGPoint(x: 512, y: 918),
            options: [.drawsBeforeStartLocation, .drawsAfterEndLocation])
    }
    ctx.restoreGState()

    hourglassBand(in: ctx, side: side)
    ctx.translateBy(x: 1024, y: 1024)
    ctx.rotate(by: .pi)
    hourglassBand(in: ctx, side: side)
    return NSBitmapImageRep(cgImage: ctx.makeImage()!).representation(using: .png, properties: [:])!
}

let files = FileManager.default
let root = URL(fileURLWithPath: files.currentDirectoryPath)
let iconset = root.appendingPathComponent("build/icon.iconset")
let resources = root.appendingPathComponent("Resources")
try files.createDirectory(at: iconset, withIntermediateDirectories: true)
try files.createDirectory(at: resources, withIntermediateDirectories: true)
for points in [16, 32, 128, 256, 512] {
    for factor in [1, 2] {
        let suffix = factor == 2 ? "@2x" : ""
        let file = iconset.appendingPathComponent("icon_\(points)x\(points)\(suffix).png")
        try render(points * factor).write(to: file)
    }
}
let tool = Process()
tool.executableURL = URL(fileURLWithPath: "/usr/bin/iconutil")
tool.arguments = ["-c", "icns", iconset.path, "-o", resources.appendingPathComponent("AppIcon.icns").path]
try tool.run()
tool.waitUntilExit()
exit(tool.terminationStatus)
