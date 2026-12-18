import Foundation

/// Offline raster plan. All rectangles are in desktop points, top left first.
/// Adapters must supply a frozen layout and correlate tiles by display ID.
package struct DisplayMosaic: Sendable {
    struct Display: Sendable {
        let id: UInt32
        let bounds: CGRect
        let width: Int
        let height: Int
    }

    enum Sample: Equatable {
        case invalid
        case gap
        case pixel(display: UInt32, x: Int, y: Int)
    }

    private let region: CGRect
    private let displays: [Display]
    private let scale: CGFloat
    let revision: UInt64
    let width: Int
    let height: Int
    package static let pixelLimit = 48_000_000

    init?(region: CGRect, displays: [Display], revision: UInt64, desktopBounds: CGRect? = nil) {
        let selection = region.standardized
        guard Self.valid(selection), !displays.isEmpty,
              Set(displays.map(\.id)).count == displays.count else { return nil }
        for (index, display) in displays.enumerated() {
            guard Self.valid(display.bounds),
                  display.width > 0, display.height > 0,
                  display.width <= Self.pixelLimit / display.height else { return nil }
            // An ambiguous overlap (including mirrored inputs) must be resolved by the adapter.
            guard !displays[..<index].contains(where: {
                let overlap = $0.bounds.intersection(display.bounds)
                return !overlap.isNull && !overlap.isEmpty
            }) else { return nil }
        }
        // Clip off-desktop drag areas to the bounding desktop rectangle, not the
        // union of touched tiles. Empty cells inside that rectangle are real gaps.
        let envelope = displays.dropFirst().reduce(displays[0].bounds) { $0.union($1.bounds) }
        let bounds = desktopBounds ?? envelope
        guard Self.valid(bounds), bounds.contains(envelope) else { return nil }
        let covered = bounds.intersection(selection)
        guard Self.valid(covered) else { return nil }
        let tiles = displays.filter { Self.valid($0.bounds.intersection(covered)) }
        guard !tiles.isEmpty else { return nil }
        let scale = tiles.map { max(CGFloat($0.width) / $0.bounds.width,
                                    CGFloat($0.height) / $0.bounds.height) }.max() ?? 0
        let w = ceil(covered.width * scale)
        let h = ceil(covered.height * scale)
        guard scale.isFinite, scale > 0,
              w.isFinite, h.isFinite, w > 0, h > 0,
              w <= CGFloat(Self.pixelLimit), h <= CGFloat(Self.pixelLimit),
              Int(w) <= Self.pixelLimit / Int(h) else { return nil }
        self.region = covered
        self.displays = tiles
        self.scale = scale
        self.width = Int(w)
        self.height = Int(h)
        self.revision = revision
    }

    /// A single half-open grid assigns each pixel center to at most one display.
    /// Gaps produce black when rendered; invalid plans or samples must not be exported.
    func sample(x: Int, y: Int, currentRevision: UInt64) -> Sample {
        guard currentRevision == revision, x >= 0, x < width, y >= 0, y < height else {
            return .invalid
        }
        func center(_ index: Int, extent: CGFloat) -> CGFloat {
            let start = CGFloat(index) / scale
            let end = min(CGFloat(index + 1) / scale, extent)
            return start + (end - start) / 2
        }
        let point = CGPoint(x: region.minX + center(x, extent: region.width),
                            y: region.minY + center(y, extent: region.height))
        guard point.x >= region.minX, point.x < region.maxX,
              point.y >= region.minY, point.y < region.maxY else { return .gap }
        guard let display = displays.first(where: {
            point.x >= $0.bounds.minX && point.x < $0.bounds.maxX &&
            point.y >= $0.bounds.minY && point.y < $0.bounds.maxY
        }) else { return .gap }
        let sourceX = (point.x - display.bounds.minX) / display.bounds.width * CGFloat(display.width)
        let sourceY = (point.y - display.bounds.minY) / display.bounds.height * CGFloat(display.height)
        return .pixel(display: display.id,
                      x: min(display.width - 1, Int(floor(sourceX))),
                      y: min(display.height - 1, Int(floor(sourceY))))
    }

    package struct RGBAFrame: Sendable {
        package let width: Int
        package let height: Int
        let revision: UInt64
        /// Tightly packed, top-left first, straight-alpha RGBA8.
        package let bytes: [UInt8]

        package init(width: Int, height: Int, revision: UInt64, bytes: [UInt8]) {
            self.width = width
            self.height = height
            self.revision = revision
            self.bytes = bytes
        }
    }

    /// The Apple adapter must normalize source pixels before calling this routine.
    /// It must recheck the live revision before publishing the returned frame.
    package func render(frames: [UInt32: RGBAFrame], currentRevision: UInt64) -> RGBAFrame? {
        guard currentRevision == revision else { return nil }
        var inputPixels = 0
        for display in displays {
            let pixelCount = display.width * display.height
            guard let frame = frames[display.id], frame.revision == revision,
                  frame.width == display.width, frame.height == display.height,
                  frame.bytes.count == pixelCount * 4,
                  pixelCount <= Self.pixelLimit - inputPixels else { return nil }
            inputPixels += pixelCount
        }
        var output = [UInt8](repeating: 0, count: width * height * 4)
        for y in 0..<height {
            for x in 0..<width {
                let index = (y * width + x) * 4
                switch sample(x: x, y: y, currentRevision: currentRevision) {
                case .gap:
                    output[index + 3] = 255
                case let .pixel(display, sourceX, sourceY):
                    guard let frame = frames[display] else { return nil }
                    let source = (sourceY * frame.width + sourceX) * 4
                    for channel in 0..<4 { output[index + channel] = frame.bytes[source + channel] }
                case .invalid:
                    return nil
                }
            }
        }
        return RGBAFrame(width: width, height: height, revision: revision, bytes: output)
    }

    private static func valid(_ rect: CGRect) -> Bool {
        !rect.isNull && !rect.isInfinite && rect.width > 0 && rect.height > 0 &&
        [rect.minX, rect.minY, rect.maxX, rect.maxY, rect.width, rect.height].allSatisfy(\.isFinite)
    }
}
