#if canImport(CoreGraphics)
import CoreGraphics
import CoreText
import Foundation
#endif

struct AnnotationRenderExtent {
    static let maximumPixels = 48_000_000

    let rowBytes: Int

    init?(width: Int, height: Int, sourceWidth: Int, sourceHeight: Int) {
        guard width > 0, height > 0, width == sourceWidth, height == sourceHeight,
              width <= Self.maximumPixels / height else { return nil }
        rowBytes = width * 4
    }
}

#if canImport(CoreGraphics)
public enum AnnotationRenderer {
    public enum RenderError: Error, Equatable {
        case invalidExtent, contextUnavailable, outputUnavailable
    }

    public static func accepts(_ image: CGImage) -> Bool {
        AnnotationRenderExtent(width: image.width, height: image.height,
                               sourceWidth: image.width, sourceHeight: image.height) != nil
    }

    /// Flattens the current mark order onto the caller's image without modifying the source.
    /// An empty document returns the source itself. Non-empty output is 8-bit premultiplied sRGB.
    public static func flatten(_ document: AnnotationDocument, over source: CGImage) throws -> CGImage {
        let width = document.width
        let height = document.height
        guard let extent = AnnotationRenderExtent(
            width: width, height: height, sourceWidth: source.width, sourceHeight: source.height
        ) else { throw RenderError.invalidExtent }
        if document.marks.isEmpty { return source }

        let bitmap = CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue
        guard let colorSpace = CGColorSpace(name: CGColorSpace.sRGB),
              let context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8,
                                      bytesPerRow: extent.rowBytes, space: colorSpace, bitmapInfo: bitmap) else {
            throw RenderError.contextUnavailable
        }

        let bounds = CGRect(x: 0, y: 0, width: width, height: height)
        context.clip(to: bounds)
        context.setBlendMode(.copy)
        context.interpolationQuality = .none
        context.draw(source, in: bounds)
        context.setBlendMode(.normal)

        // CGImage draws upright in Quartz coordinates. Flip only the top-left document layer.
        context.translateBy(x: 0, y: CGFloat(height))
        context.scaleBy(x: 1, y: -1)
        drawMarks(document.marks, imageSize: bounds.size, in: context)

        guard let output = context.makeImage() else { throw RenderError.outputUnavailable }
        return output
    }

    /// Draws vectors into a caller-owned, clipped context in top-left image-pixel coordinates.
    /// AppKit previews can scale its existing view context without allocating an export raster.
    public static func drawMarks(_ marks: [AnnotationDocument.Mark], imageSize: CGSize, in context: CGContext) {
        guard !marks.isEmpty else { return }
        context.saveGState()
        defer { context.restoreGState() }
        context.setBlendMode(.normal)
        context.setLineCap(.round)
        context.setLineJoin(.round)
        for mark in marks { draw(mark, imageSize: imageSize, in: context) }
    }

    private static func draw(_ mark: AnnotationDocument.Mark, imageSize: CGSize, in context: CGContext) {
        let style = mark.style
        let red = CGFloat(style.red) / 255
        let green = CGFloat(style.green) / 255
        let blue = CGFloat(style.blue) / 255
        let alpha = CGFloat(style.alpha) / 255
        if alpha == 0 { return }

        let width = CGFloat(style.strokeWidth)
        context.setLineWidth(width)
        let lengths: [CGFloat]
        switch mark.geometry {
        case .rectangle, .ellipse, .line, .arrow, .pencil, .polyline:
            lengths = style.linePattern.lengths(width: style.strokeWidth).map { CGFloat($0) }
        default:
            lengths = []
        }
        context.setLineDash(phase: 0, lengths: lengths)
        context.setStrokeColor(red: red, green: green, blue: blue, alpha: alpha)
        switch mark.geometry {
        case .rectangle(let start, let end):
            context.stroke(box(from: start, to: end))
        case .ellipse(let start, let end):
            context.strokeEllipse(in: box(from: start, to: end))
        case .line(let start, let end):
            context.beginPath()
            context.move(to: cgPoint(start))
            context.addLine(to: cgPoint(end))
            context.strokePath()
        case .arrow(let start, let end):
            guard let head = AnnotationArrowHead(from: start, to: end, strokeWidth: style.strokeWidth) else { return }
            let tip = cgPoint(end)
            context.beginPath()
            context.move(to: cgPoint(start))
            context.addLine(to: tip)
            context.move(to: cgPoint(head.left))
            context.addLine(to: tip)
            context.addLine(to: cgPoint(head.right))
            context.strokePath()
        case .text(let anchor, let plain):
            let line = makeLine(plain, size: CGFloat(AnnotationLabel.pointSize(strokeWidth: style.strokeWidth)))
            var ascent: CGFloat = 0
            _ = CTLineGetTypographicBounds(line, &ascent, nil, nil)
            let point = cgPoint(anchor)
            drawLine(line, baseline: CGPoint(x: point.x, y: point.y + ascent),
                     color: (red, green, blue, alpha), in: context)
        case .step(let center, let value, let series, let caption):
            let size = CGFloat(AnnotationStepAppearance.pointSize(strokeWidth: style.strokeWidth))
            let line = makeLine(series.label(value), size: size)
            var ascent: CGFloat = 0
            var descent: CGFloat = 0
            let labelWidth = CGFloat(CTLineGetTypographicBounds(line, &ascent, &descent, nil))
            let radius = max(labelWidth, ascent + descent) / 2 + 4
            let point = cgPoint(center)
            context.setFillColor(red: red, green: green, blue: blue, alpha: alpha)
            context.fillEllipse(in: CGRect(x: point.x - radius, y: point.y - radius,
                                           width: radius * 2, height: radius * 2))
            let digit: CGFloat = AnnotationStepAppearance.usesDarkInk(style: style) ? 0 : 1
            drawLine(line, baseline: CGPoint(x: point.x - labelWidth / 2, y: point.y + (ascent - descent) / 2),
                     color: (digit, digit, digit, alpha), in: context)
            if !caption.isEmpty {
                let description = makeLine(caption, size: size)
                var descriptionAscent: CGFloat = 0
                var descriptionDescent: CGFloat = 0
                let advance = CGFloat(CTLineGetTypographicBounds(description, &descriptionAscent,
                                                               &descriptionDescent, nil))
                // Use document pixels, since a preview redraw may clip to only a dirty region.
                let ink = CTLineGetBoundsWithOptions(description, .useGlyphPathBounds)
                let overhang = ink.isNull ? 0 : max(0, -ink.minX)
                let measuredWidth = overhang + max(advance, ink.isNull ? 0 : ink.maxX)
                let rightStart = point.x + radius + 6
                let rightSpace = max(0, imageSize.width - rightStart)
                let leftSpace = max(0, point.x - radius - 6)
                guard max(leftSpace, rightSpace) > 0 else { return }
                let useLeft = measuredWidth > rightSpace && leftSpace > rightSpace
                let slot = CGRect(x: useLeft ? 0 : rightStart, y: 0,
                                  width: useLeft ? leftSpace : rightSpace, height: imageSize.height)
                // Keep the beginning visible on narrow images without painting over the step.
                let x = slot.minX + overhang + (useLeft ? max(0, leftSpace - measuredWidth) : 0)
                context.saveGState()
                defer { context.restoreGState() }
                context.clip(to: slot)
                drawLine(description, baseline: CGPoint(x: x,
                          y: point.y + (descriptionAscent - descriptionDescent) / 2),
                         color: (red, green, blue, alpha), in: context)
            }
        case .pencil(let points), .polyline(let points):
            drawStroke(points, width: width, color: (red, green, blue, alpha), in: context)
        case .highlight(let points):
            guard let highlight = AnnotationHighlighter(points: points, style: style) else { return }
            let layerBounds = context.boundingBoxOfClipPath.intersection(highlight.bounds)
            guard !layerBounds.isEmpty else { return }
            context.saveGState()
            context.clip(to: layerBounds)
            context.setAlpha(highlight.opacity)
            context.beginTransparencyLayer(in: layerBounds, auxiliaryInfo: nil)
            drawStroke(points, width: highlight.width, color: (red, green, blue, 1), in: context)
            context.endTransparencyLayer()
            context.restoreGState()
        }
    }

    private static func drawStroke(_ points: [AnnotationDocument.Point], width: CGFloat,
                                   color: (CGFloat, CGFloat, CGFloat, CGFloat), in context: CGContext) {
        guard let first = points.first else { return }
        let origin = cgPoint(first)
        if points.allSatisfy({ $0 == first }) {
            context.setFillColor(red: color.0, green: color.1, blue: color.2, alpha: color.3)
            context.fillEllipse(in: CGRect(x: origin.x - width / 2, y: origin.y - width / 2,
                                           width: width, height: width))
            return
        }
        context.setStrokeColor(red: color.0, green: color.1, blue: color.2, alpha: color.3)
        context.setLineWidth(width)
        context.beginPath()
        context.move(to: origin)
        for point in points.dropFirst() { context.addLine(to: cgPoint(point)) }
        context.strokePath()
    }

    private static func makeLine(_ plain: String, size: CGFloat) -> CTLine {
        let font = CTFontCreateUIFontForLanguage(.system, size, nil) ?? CTFontCreateWithName("Helvetica" as CFString, size, nil)
        let attributes: [NSAttributedString.Key: Any] = [
            NSAttributedString.Key(kCTFontAttributeName as String): font,
            NSAttributedString.Key(kCTForegroundColorFromContextAttributeName as String): true
        ]
        let text = NSAttributedString(string: plain, attributes: attributes)
        return CTLineCreateWithAttributedString(text as CFAttributedString)
    }

    private static func drawLine(_ line: CTLine, baseline: CGPoint,
                                 color: (CGFloat, CGFloat, CGFloat, CGFloat), in context: CGContext) {
        let textMatrix = context.textMatrix
        let textPosition = context.textPosition
        context.saveGState()
        defer {
            context.restoreGState()
            context.textMatrix = textMatrix
            context.textPosition = textPosition
        }
        context.translateBy(x: baseline.x, y: baseline.y)
        context.scaleBy(x: 1, y: -1)
        context.textMatrix = .identity
        context.textPosition = .zero
        context.setFillColor(red: color.0, green: color.1, blue: color.2, alpha: color.3)
        CTLineDraw(line, context)
    }

    private static func box(from start: AnnotationDocument.Point, to end: AnnotationDocument.Point) -> CGRect {
        let a = cgPoint(start)
        let b = cgPoint(end)
        return CGRect(x: min(a.x, b.x), y: min(a.y, b.y), width: abs(a.x - b.x), height: abs(a.y - b.y))
    }

    private static func cgPoint(_ point: AnnotationDocument.Point) -> CGPoint {
        CGPoint(x: CGFloat(point.x), y: CGFloat(point.y))
    }
}
#endif
