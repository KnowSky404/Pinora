/// Tracks the two sides of the explicit output boundary for an across-display
/// capture. A backgrounded acquisition must not later present an output prompt.
package struct CrossDisplayCaptureGate {
    private enum Phase {
        case idle, acquiring, awaitingOutput
    }

    private var phase: Phase = .idle

    package init() {}

    package var allowsAcquisition: Bool { phase == .acquiring }
    package var allowsOutput: Bool { phase == .awaitingOutput }

    package mutating func begin() { phase = .acquiring }

    package mutating func deactivate() {
        if allowsAcquisition { phase = .idle }
    }

    package mutating func enterOutput() -> Bool {
        guard allowsAcquisition else { return false }
        phase = .awaitingOutput
        return true
    }

    package mutating func clear() { phase = .idle }
}
