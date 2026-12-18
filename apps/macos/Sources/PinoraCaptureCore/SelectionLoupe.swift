import Foundation

/// Maps display-local points to a bounded, top-left physical-pixel sample.
public struct SelectionLoupe: Equatable {
    public static let maxSampleSide = 11
    public let sample: CGRect
    public let target: CGPoint

    public init?(point: CGPoint, bounds: CGRect, width: Int, height: Int) {
        guard bounds.contains(point), bounds.width > 0, bounds.height > 0,
              point.x.isFinite, point.y.isFinite, bounds.width.isFinite, bounds.height.isFinite,
              width > 0, height > 0 else { return nil }
        func axis(_ point: CGFloat, extent: CGFloat, pixels: Int) -> (Int, Int, Int)? {
            let coordinate = floor(point * (CGFloat(pixels) / extent))
            guard coordinate.isFinite, coordinate >= 0 else { return nil }
            let target = coordinate >= CGFloat(pixels) ? pixels - 1 : Int(coordinate)
            let span = min(Self.maxSampleSide, pixels)
            let origin = min(max(0, target - span / 2), pixels - span)
            return (origin, span, target - origin)
        }
        guard let x = axis(point.x - bounds.minX, extent: bounds.width, pixels: width),
              let y = axis(point.y - bounds.minY, extent: bounds.height, pixels: height) else { return nil }
        sample = CGRect(x: x.0, y: y.0, width: x.1, height: y.1)
        target = CGPoint(x: x.2, y: y.2)
    }

    public static func frame(around pointer: CGPoint, within bounds: CGRect, size: CGSize,
                             selection: CGRect? = nil, avoiding blockers: [CGRect]) -> CGRect? {
        let safe = bounds.insetBy(dx: 8, dy: 8)
        let gap: CGFloat = 30
        var interior: CGRect?
        let protectedSelection = selection?.insetBy(dx: -8, dy: -8)
        let safeInterior = selection?.insetBy(dx: 8, dy: 8)
        for x in [pointer.x + gap, pointer.x - gap - size.width] {
            for y in [pointer.y + gap, pointer.y - gap - size.height] {
                let frame = CGRect(origin: CGPoint(x: x, y: y), size: size)
                guard safe.contains(frame), !blockers.contains(where: { $0.intersects(frame) }) else { continue }
                if protectedSelection?.intersects(frame) != true { return frame }
                // An interior fallback must leave all four corners and selection edges clear.
                if interior == nil, safeInterior?.contains(frame) == true { interior = frame }
            }
        }
        return interior
    }
}
