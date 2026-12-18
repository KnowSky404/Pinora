import Foundation

/// A drag holds geometry only. Completing it authorizes one acquisition request,
/// not publication; the caller must still validate live layout and permissions.
package struct CrossDisplaySelection {
    package struct Request: Sendable {
        let globalSelection: CGRect
        package let displayIDs: [UInt32]
        private let layout: CaptureDisplayLayout

        fileprivate init(globalSelection: CGRect, displayIDs: [UInt32], layout: CaptureDisplayLayout) {
            self.globalSelection = globalSelection
            self.displayIDs = displayIDs
            self.layout = layout
        }

        package func isCurrent(screens: [CaptureDisplayLayout.Screen], revision: UInt64) -> Bool {
            layout.matches(screens: screens, revision: revision)
        }

        package func makeMosaic(frames: [UInt32: CaptureDisplayLayout.FrameDimensions],
                        screens: [CaptureDisplayLayout.Screen], revision: UInt64) -> DisplayMosaic? {
            guard isCurrent(screens: screens, revision: revision) else { return nil }
            return layout.makeMosaic(globalSelection: globalSelection, frames: frames, currentRevision: revision)
        }
    }

    private let anchor: CGPoint
    private let layout: CaptureDisplayLayout
    private let screens: [CaptureDisplayLayout.Screen]
    private var active = true
    package private(set) var preview: CGRect?

    package init?(anchor: CGPoint, screens: [CaptureDisplayLayout.Screen], revision: UInt64) {
        guard anchor.x.isFinite, anchor.y.isFinite,
              let layout = CaptureDisplayLayout(screens: screens, revision: revision),
              screens.contains(where: {
                  let r = $0.globalFrame
                  return anchor.x >= r.minX && anchor.x < r.maxX && anchor.y >= r.minY && anchor.y < r.maxY
              }) else { return nil }
        self.anchor = anchor
        self.screens = screens
        self.layout = layout
    }

    package mutating func drag(to point: CGPoint, screens current: [CaptureDisplayLayout.Screen], revision: UInt64) {
        guard active else { return }
        guard layout.matches(screens: current, revision: revision), point.x.isFinite, point.y.isFinite else {
            cancel()
            return
        }
        let r = CGRect(x: min(anchor.x, point.x), y: min(anchor.y, point.y),
                       width: abs(point.x - anchor.x), height: abs(point.y - anchor.y))
        guard r.width.isFinite, r.height.isFinite else {
            cancel()
            return
        }
        preview = r.isEmpty ? nil : r
    }

    package mutating func finish(screens current: [CaptureDisplayLayout.Screen], revision: UInt64) -> Request? {
        defer { cancel() }
        guard active, layout.matches(screens: current, revision: revision), let preview else { return nil }
        let displayIDs = screens.compactMap { screen -> UInt32? in
            let overlap = screen.globalFrame.intersection(preview)
            return overlap.isNull || overlap.isEmpty ? nil : screen.id
        }.sorted()
        guard !displayIDs.isEmpty else { return nil }
        return Request(globalSelection: preview, displayIDs: displayIDs, layout: layout)
    }

    mutating func cancel() {
        active = false
        preview = nil
    }
}
