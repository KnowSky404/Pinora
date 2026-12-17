import XCTest
import PinoraCaptureCore

@MainActor
private final class FakeShortcutRegistrar {
    var outcomes: [CaptureShortcut: ShortcutRegistration] = [:]
    var attempts: [(CaptureShortcut, UInt32)] = []
    var events: [String] = []
    var removed: [UInt32] = []

    func register(_ choice: CaptureShortcut, id: UInt32) -> ShortcutRegistration {
        attempts.append((choice, id))
        events.append("register-\(id)")
        return outcomes[choice] ?? .registered
    }

    func unregister(_ id: UInt32) {
        removed.append(id)
        events.append("unregister-\(id)")
    }
}

final class CaptureShortcutTests: XCTestCase {
    @MainActor
    func testDefaultAndDisableDoNotRespondToAnyChord() async {
        let fake = FakeShortcutRegistrar()
        let state = CaptureShortcutState()
        XCTAssertNil(state.selected)
        XCTAssertEqual(state.configure(nil, register: fake.register, unregister: fake.unregister), .registered)
        XCTAssertTrue(fake.attempts.isEmpty)
        XCTAssertFalse(state.handle(id: 1, pressed: true))
        _ = state.configure(.controlCommand6, register: fake.register, unregister: fake.unregister)
        let id = fake.attempts[0].1
        _ = state.configure(nil, register: fake.register, unregister: fake.unregister)
        XCTAssertEqual(fake.removed, [id])
        XCTAssertNil(state.selected)
        XCTAssertFalse(state.owns(id: id))
        XCTAssertFalse(state.handle(id: id, pressed: true))
    }

    @MainActor
    func testConflictDoesNotLoseOldLeaseOrAcceptFailedID() async {
        let fake = FakeShortcutRegistrar()
        let state = CaptureShortcutState()
        fake.outcomes[.controlCommand7] = .conflict
        _ = state.configure(.controlCommand6, register: fake.register, unregister: fake.unregister)
        XCTAssertEqual(state.configure(.controlCommand7, register: fake.register, unregister: fake.unregister), .conflict)
        XCTAssertTrue(fake.removed.isEmpty)
        XCTAssertEqual(state.selected, .controlCommand6)
        XCTAssertTrue(state.handle(id: fake.attempts[0].1, pressed: true))
        XCTAssertFalse(state.handle(id: fake.attempts[1].1, pressed: true))
    }

    @MainActor
    func testNewLeaseRegistersBeforePreviousLeaseIsReleased() async {
        let fake = FakeShortcutRegistrar()
        let state = CaptureShortcutState()
        _ = state.configure(.controlCommand6, register: fake.register, unregister: fake.unregister)
        _ = state.configure(.controlCommand6, register: fake.register, unregister: fake.unregister)
        _ = state.configure(.controlCommand8, register: fake.register, unregister: fake.unregister)
        let first = fake.attempts[0].1
        let second = fake.attempts[1].1
        XCTAssertEqual(fake.events, ["register-\(first)", "register-\(second)", "unregister-\(first)"])
        XCTAssertFalse(state.handle(id: first, pressed: true))
        XCTAssertTrue(state.handle(id: second, pressed: true))
    }

    @MainActor
    func testWrongReleaseDoesNotResetRepeatedPress() async {
        let fake = FakeShortcutRegistrar()
        let state = CaptureShortcutState()
        _ = state.configure(.controlCommand6, register: fake.register, unregister: fake.unregister)
        let id = fake.attempts[0].1
        XCTAssertTrue(state.handle(id: id, pressed: true))
        XCTAssertFalse(state.handle(id: id + 1, pressed: false))
        XCTAssertFalse(state.handle(id: id, pressed: true))
        XCTAssertFalse(state.handle(id: id, pressed: false))
        XCTAssertTrue(state.handle(id: id, pressed: true))
    }

    @MainActor
    func testUnavailableAtStartupKeepsShortcutOff() async {
        let fake = FakeShortcutRegistrar()
        let state = CaptureShortcutState()
        fake.outcomes[.controlCommand6] = .unavailable
        XCTAssertEqual(state.configure(.controlCommand6, register: fake.register, unregister: fake.unregister), .unavailable)
        XCTAssertNil(state.selected)
        XCTAssertFalse(state.owns(id: fake.attempts[0].1))
    }
}
