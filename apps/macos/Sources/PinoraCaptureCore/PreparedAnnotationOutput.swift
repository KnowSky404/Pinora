import Foundation

/// A newly encoded annotation result, never the source PNG.
public struct PreparedAnnotationOutput: Sendable {
    public enum Preparation: Sendable {
        case unavailable
        case encodingFailed
        case ready(PreparedAnnotationOutput)
    }

    public let png: Data

    private init(png: Data) {
        self.png = png
    }

    /// Only snapshot the applied editor result. A missing, stale, cancelled,
    /// or failed result cannot construct an output.
    @MainActor
    public static func prepare<Edited: Sendable>(
        applied edited: Edited?,
        isCurrent: () -> Bool,
        encode: @MainActor (Edited) async -> Data?
    ) async -> Preparation {
        guard let edited, !Task.isCancelled, isCurrent() else { return .unavailable }
        let png = await encode(edited)
        guard !Task.isCancelled, isCurrent() else { return .unavailable }
        guard let png, !png.isEmpty else { return .encodingFailed }
        return .ready(PreparedAnnotationOutput(png: png))
    }
}
