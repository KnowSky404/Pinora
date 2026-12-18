import Foundation

/// Platform descriptions use AppKit’s global, bottom-left coordinate space.
/// A frozen layout has no platform objects or screen image references.
package struct CaptureDisplayLayout: Sendable {
    package struct Screen: Equatable, Sendable {
        package let id: UInt32
        package let globalFrame: CGRect
        let scale: CGFloat

        package init(id: UInt32, globalFrame: CGRect, scale: CGFloat) {
            self.id = id
            self.globalFrame = globalFrame
            self.scale = scale
        }
    }

    package struct FrameDimensions: Sendable {
        let width: Int
        let height: Int
        let revision: UInt64

        package init(width: Int, height: Int, revision: UInt64) {
            self.width = width
            self.height = height
            self.revision = revision
        }
    }

    let revision: UInt64
    private let screens: [Screen]

    package init?(screens: [Screen], revision: UInt64) {
        guard !screens.isEmpty, Set(screens.map(\.id)).count == screens.count,
              screens.allSatisfy({
                  $0.scale > 0 && $0.scale.isFinite &&
                  Self.isUsable($0.globalFrame) &&
                  $0.globalFrame.size.width > 0 && $0.globalFrame.size.height > 0
              }) else { return nil }
        // The acquisition frontend must reject or normalize mirrored displays first.
        for (index, screen) in screens.enumerated() {
            guard !screens[..<index].contains(where: {
                Self.isUsable($0.globalFrame.intersection(screen.globalFrame))
            }) else { return nil }
        }
        self.screens = screens
        self.revision = revision
    }

    func matches(screens current: [Screen], revision: UInt64) -> Bool {
        revision == self.revision && current.count == screens.count &&
        screens.sorted { $0.id < $1.id } == current.sorted { $0.id < $1.id }
    }

    /// Frame dimensions are measured from captured images, not inferred from display scale.
    /// Only screens touched by the selection need a frame; missing ones invalidate the plan.
    func makeMosaic(globalSelection: CGRect, frames: [UInt32: FrameDimensions],
                    currentRevision: UInt64) -> DisplayMosaic? {
        guard currentRevision == revision, Self.isUsable(globalSelection) else { return nil }
        let selection = globalSelection.standardized
        let displayEnvelope = screens.dropFirst().reduce(screens[0].globalFrame) { $0.union($1.globalFrame) }
        let selected = displayEnvelope.intersection(selection)
        guard Self.isUsable(selected) else { return nil }

        var tiles: [DisplayMosaic.Display] = []
        for screen in screens {
            let touches = Self.isUsable(screen.globalFrame.intersection(selected))
            if touches {
                guard let frame = frames[screen.id], frame.revision == revision else { return nil }
                tiles.append(.init(id: screen.id, bounds: Self.desktop(rect: screen.globalFrame),
                                   width: frame.width, height: frame.height))
            }
        }
        return DisplayMosaic(region: Self.desktop(rect: selected), displays: tiles, revision: revision,
                             desktopBounds: Self.desktop(rect: displayEnvelope))
    }

    private static func desktop(rect: CGRect) -> CGRect {
        CGRect(x: rect.minX, y: -rect.maxY, width: rect.width, height: rect.height)
    }

    private static func isUsable(_ rect: CGRect) -> Bool {
        let rect = rect.standardized
        return !rect.isNull && !rect.isInfinite && !rect.isEmpty &&
            [rect.minX, rect.minY, rect.maxX, rect.maxY, rect.width, rect.height].allSatisfy(\.isFinite)
    }
}
