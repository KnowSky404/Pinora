import Foundation

package enum CaptureSaveFormat: Int {
    case png, jpeg

    package func acceptsDestination(_ url: URL) -> Bool {
        guard url.isFileURL, !url.hasDirectoryPath else { return false }
        switch self {
        case .png: return url.pathExtension.lowercased() == "png"
        case .jpeg: return ["jpg", "jpeg", "jpe"].contains(url.pathExtension.lowercased())
        }
    }
}
