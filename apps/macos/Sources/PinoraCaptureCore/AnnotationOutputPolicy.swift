/// Closed routing policy for prepared annotation output, independent of UI
/// and encoding. A masked artifact is only eligible for explicit lossless PNG.
public enum AnnotationOutputPolicy {
    public enum PreparedState: Sendable {
        case unavailable, stale, normal, maskedPNG
    }

    public enum Action: CaseIterable, Sendable {
        case savePNG, saveJPEG, copyPNG, quickSavePNG, pin, recognizeText, scanQR
        case annotate, cancel, unknown
    }

    public static func allows(_ action: Action, for state: PreparedState) -> Bool {
        switch state {
        case .unavailable, .stale:
            return false
        case .normal:
            switch action {
            case .savePNG, .saveJPEG, .copyPNG, .quickSavePNG, .pin, .recognizeText, .scanQR:
                return true
            case .annotate, .cancel, .unknown:
                return false
            }
        case .maskedPNG:
            switch action {
            case .savePNG:
                return true
            case .saveJPEG, .copyPNG, .quickSavePNG, .pin, .recognizeText, .scanQR,
                 .annotate, .cancel, .unknown:
                return false
            }
        }
    }
}
