import Foundation

package struct PinnedCaptureLayout {
    package static let maxPixels = 24_000_000
    package static let maxPins = 12

    package static func pixelCount(width: Int, height: Int, count: Int, usedPixels: Int) -> Int? {
        guard (0..<maxPins).contains(count), (0...maxPixels).contains(usedPixels),
              width > 0, height > 0, width <= (maxPixels - usedPixels) / height else { return nil }
        return width * height
    }

    /// Make the initial window frame fit, at most one source pixel per point before shrink-to-fit.
    package static func initialFrame(width: Int, height: Int, usable: CGRect) -> CGRect? {
        guard width > 0, height > 0, !usable.isNull, !usable.isInfinite,
              usable.width > 0, usable.height > 0,
              [usable.minX, usable.maxX, usable.minY, usable.maxY].allSatisfy(\.isFinite) else { return nil }
        let factor = min(1, usable.width / CGFloat(width), usable.height / CGFloat(height))
        let size = CGSize(width: CGFloat(width) * factor, height: CGFloat(height) * factor)
        return CGRect(x: usable.midX - size.width / 2, y: usable.midY - size.height / 2,
                      width: size.width, height: size.height)
    }
}
