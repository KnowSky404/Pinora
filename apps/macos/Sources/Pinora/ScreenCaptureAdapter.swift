import CoreGraphics
import Foundation
import ScreenCaptureKit

/// The only ScreenCaptureKit entry point. Callers gate acquisition on permission and
/// their existing explicit request; this adapter never requests permission.
@MainActor
enum ScreenCaptureAdapter {
    enum Failure: Error {
        case displayUnavailable
    }

    static func capture(displayID: CGDirectDisplayID, maximumPixels: Int? = nil, isCurrent: () -> Bool) async throws -> CGImage? {
        guard isCurrent() else { return nil }
        let sources = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
        guard isCurrent() else { return nil }
        guard let display = sources.displays.first(where: { $0.displayID == displayID }) else {
            throw Failure.displayUnavailable
        }
        let ownProcess = sources.applications.filter { $0.processID == ProcessInfo.processInfo.processIdentifier }
        let filter = SCContentFilter(display: display, excludingApplications: ownProcess, exceptingWindows: [])
        let scale = CGFloat(filter.pointPixelScale)
        let width = (filter.contentRect.width * scale).rounded()
        let height = (filter.contentRect.height * scale).rounded()
        guard width.isFinite, height.isFinite,
              width > 0, height > 0,
              width < CGFloat(Int.max), height < CGFloat(Int.max) else { return nil }
        if let maximumPixels, Int(width) > maximumPixels / Int(height) { return nil }
        let config = SCStreamConfiguration()
        config.width = Int(width)
        config.height = Int(height)
        config.showsCursor = false
        let image = try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
        return isCurrent() ? image : nil
    }
}
