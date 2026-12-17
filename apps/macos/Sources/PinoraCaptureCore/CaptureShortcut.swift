public enum CaptureShortcut: String, CaseIterable, Sendable {
    case controlCommand6, controlCommand7, controlCommand8

    public var label: String {
        switch self {
        case .controlCommand6: "Control–Command–6"
        case .controlCommand7: "Control–Command–7"
        case .controlCommand8: "Control–Command–8"
        }
    }
}

public enum ShortcutRegistration: Equatable, Sendable {
    case registered, conflict, unavailable
}

/// Manages an opt-in lease independently of the OS key registration API.
@MainActor
public final class CaptureShortcutState {
    private struct Lease {
        let choice: CaptureShortcut
        let id: UInt32
        var pressed = false
    }

    private var active: Lease?
    private var nextID: UInt32 = 0
    private var retiredIDs: Set<UInt32> = []

    public init() {}

    public var selected: CaptureShortcut? { active?.choice }
    public var hasPendingCleanup: Bool { !retiredIDs.isEmpty }

    public func configure(_ choice: CaptureShortcut?,
                          register: (CaptureShortcut, UInt32) -> ShortcutRegistration,
                          unregister: (UInt32) -> Bool) -> ShortcutRegistration {
        retryCleanup(unregister: unregister)
        guard choice != active?.choice else { return .registered }
        guard let choice else {
            if let old = active {
                active = nil
                retire(old.id, unregister: unregister)
            }
            return .registered
        }
        nextID &+= 1
        if nextID == 0 { nextID = 1 }
        let outcome = register(choice, nextID)
        guard outcome == .registered else { return outcome }
        let old = active
        active = Lease(choice: choice, id: nextID)
        if let old { retire(old.id, unregister: unregister) }
        return .registered
    }

    public func retryCleanup(unregister: (UInt32) -> Bool) {
        retiredIDs = Set(retiredIDs.filter { !unregister($0) })
    }

    private func retire(_ id: UInt32, unregister: (UInt32) -> Bool) {
        if !unregister(id) { retiredIDs.insert(id) }
    }

    public func owns(id: UInt32) -> Bool { active?.id == id }

    /// Only the active lease can fire, once per press/release cycle.
    public func handle(id: UInt32, pressed: Bool) -> Bool {
        guard var lease = active, lease.id == id else { return false }
        let fires = pressed && !lease.pressed
        lease.pressed = pressed
        active = lease
        return fires
    }
}
