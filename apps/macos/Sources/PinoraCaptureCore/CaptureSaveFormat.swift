import Foundation

package enum CaptureSaveFormat: Int {
    case png, jpeg, webp

    package func acceptsDestination(_ url: URL) -> Bool {
        guard url.isFileURL, !url.hasDirectoryPath else { return false }
        switch self {
        case .png: return url.pathExtension.lowercased() == "png"
        case .webp: return url.pathExtension.lowercased() == "webp"
        case .jpeg: return ["jpg", "jpeg", "jpe"].contains(url.pathExtension.lowercased())
        }
    }
}

/// A single Save confirmation. PNG never inherits quality from the JPEG controls.
package enum CaptureSaveOptions: Equatable, Sendable {
    case png, webp
    case jpeg(quality: Int)

    package static let jpegQualityRange = 1...100
    package static let defaultJPEGQuality = 90

    package init?(format: CaptureSaveFormat, jpegQuality: Int = defaultJPEGQuality) {
        switch format {
        case .png: self = .png
        case .webp: self = .webp
        case .jpeg:
            guard Self.jpegQualityRange.contains(jpegQuality) else { return nil }
            self = .jpeg(quality: jpegQuality)
        }
    }

    package var format: CaptureSaveFormat {
        switch self {
        case .png: .png
        case .webp: .webp
        case .jpeg: .jpeg
        }
    }

    package static func compressionQuality(for quality: Int) -> Double? {
        guard jpegQualityRange.contains(quality) else { return nil }
        return Double(quality) / 100
    }
}
