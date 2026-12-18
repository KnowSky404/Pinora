/// A single, disposable capture intent. All time inputs come from a monotonic clock.
public struct DelayedCapture {
    public static let presets = [3, 5, 10, 30]
    public static let defaultRange = 0...30

    public static func decodeDefault(_ stored: String?) -> Int {
        guard let stored, stored.utf8.count <= 2, let seconds = Int(stored),
              defaultRange.contains(seconds), String(seconds) == stored else { return 0 }
        return seconds
    }

    public enum Decision: Equatable {
        case wait(seconds: Int)
        case discard
        case capture
    }

    private let deadline: Duration
    private let displayRevision: UInt64

    public init?(seconds: Int, now: Duration, displayRevision: UInt64) {
        guard seconds > 0, Self.defaultRange.contains(seconds) else { return nil }
        self.deadline = now + .seconds(seconds)
        self.displayRevision = displayRevision
    }

    public func decision(now: Duration, displayRevision: UInt64, menuIsOpen: Bool) -> Decision {
        guard displayRevision == self.displayRevision else { return .discard }
        let remaining = deadline - now
        if remaining > .zero {
            let components = remaining.components
            return .wait(seconds: Int(components.seconds) + (components.attoseconds == 0 ? 0 : 1))
        }
        // Never catch up a missed capture after a stall, sleep or prolonged menu tracking.
        guard remaining >= .milliseconds(-750), !menuIsOpen else { return .discard }
        return .capture
    }
}
