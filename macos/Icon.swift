import AppKit

// The artwork matches Paint.Logo on Windows. Draw each representation at its
// target resolution so the small Finder list icons keep a legible stroke.
func bitmap(_ pixels: Int, draw: (CGContext, CGRect) -> Void) -> NSBitmapImageRep {
    let image = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: pixels, pixelsHigh: pixels,
        bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
        colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    let surface = NSGraphicsContext(bitmapImageRep: image)!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = surface
    let size = CGFloat(pixels)
    let rect = CGRect(x: 0, y: 0, width: size, height: size)
    surface.cgContext.clear(rect)
    draw(surface.cgContext, rect)
    NSGraphicsContext.restoreGraphicsState()
    return image
}

func artwork(_ pixels: Int) -> NSBitmapImageRep {
    bitmap(pixels) { context, rect in
        let scale = rect.width / 1024
        context.scaleBy(x: scale, y: scale)
        let face = CGRect(x: 100, y: 100, width: 824, height: 824)
        let tile = NSBezierPath(roundedRect: face, xRadius: 194, yRadius: 194)
        context.saveGState()
        context.setShadow(offset: CGSize(width: 0, height: -12 * scale), blur: 20 * scale,
                          color: NSColor.black.withAlphaComponent(0.28).cgColor)
        NSColor.black.setFill()
        tile.fill()
        context.restoreGState()
        NSGradient(starting: NSColor(srgbRed: 0.235, green: 0.263, blue: 0.329, alpha: 1),
                   ending: NSColor(srgbRed: 0.064, green: 0.079, blue: 0.116, alpha: 1))!
            .draw(in: tile, angle: -72)
        NSColor.white.withAlphaComponent(0.14).setStroke()
        tile.lineWidth = 3
        tile.stroke()

        let stroke: CGFloat = pixels <= 32 ? 57 : 44
        NSColor.white.setStroke()
        let frame = NSBezierPath(roundedRect: CGRect(x: 250, y: 276, width: 524, height: 472),
                                 xRadius: 122, yRadius: 122)
        frame.lineWidth = stroke
        frame.stroke()
        let prompt = NSBezierPath()
        prompt.lineWidth = stroke
        prompt.lineJoinStyle = .round
        prompt.lineCapStyle = .round
        prompt.move(to: NSPoint(x: 370, y: 604))
        prompt.line(to: NSPoint(x: 461, y: 513))
        prompt.line(to: NSPoint(x: 370, y: 422))
        prompt.move(to: NSPoint(x: 532, y: 422))
        prompt.line(to: NSPoint(x: 647, y: 422))
        prompt.stroke()

        let badge = NSBezierPath(ovalIn: CGRect(x: 648, y: 217, width: 171, height: 171))
        NSColor(srgbRed: 1, green: 0.305, blue: 0.316, alpha: 1).setFill()
        badge.fill()
    }
}

func save(_ image: NSBitmapImageRep, at url: URL) throws {
    try image.representation(using: .png, properties: [:])!.write(to: url)
}

func verify(_ app: URL) throws {
    guard let bundle = Bundle(url: app),
          let name = bundle.object(forInfoDictionaryKey: "CFBundleIconFile") as? String,
          let icon = bundle.url(forResource: name, withExtension: nil),
          let resource = NSImage(contentsOf: icon), resource.isValid else {
        fatalError("Missing or incomplete app icon in the extracted bundle")
    }
    // Ask macOS for the file icon, rather than only testing the ICNS data.
    let finder = NSWorkspace.shared.icon(forFile: app.path)
    for size in [16, 32, 128, 256] {
        let image = bitmap(size) { _, rect in
            finder.draw(in: rect, from: .zero, operation: .copy, fraction: 1)
        }
        var red = 0, white = 0, dark = 0
        for y in 0..<size {
            for x in 0..<size {
                guard let c = image.colorAt(x: x, y: y)?.usingColorSpace(.sRGB), c.alphaComponent > 0.5 else { continue }
                if c.redComponent > 0.65 && c.greenComponent < 0.55 && c.blueComponent < 0.55 { red += 1 }
                if min(c.redComponent, c.greenComponent, c.blueComponent) > 0.7 { white += 1 }
                if max(c.redComponent, c.greenComponent, c.blueComponent) < 0.48 { dark += 1 }
            }
        }
        if size == 256 { try save(image, at: URL(fileURLWithPath: "build/FinderIcon.png")) }
        print("Finder \(size)px: red \(red), white \(white), dark \(dark)")
        precondition(red > 0 && white > 0 && dark > size * size / 10, "Generic or blank Finder icon")
    }
}

let output = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
if output.pathExtension == "iconset" {
    try FileManager.default.createDirectory(at: output, withIntermediateDirectories: true)
    for side in [16, 32, 128, 256, 512] {
        for factor in [1, 2] {
            let suffix = factor == 1 ? "" : "@2x"
            try save(artwork(side * factor), at: output.appendingPathComponent("icon_\(side)x\(side)\(suffix).png"))
        }
    }
} else {
    try verify(output)
}
