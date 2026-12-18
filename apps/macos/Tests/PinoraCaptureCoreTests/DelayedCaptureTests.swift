import XCTest
@testable import PinoraCaptureCore

final class DelayedCaptureTests: XCTestCase {
    private let display: UInt64 = 42

    func testRejectsSecondsOutsideExplicitPresets() {
        for seconds in [-1, 0, 1, 4, 31, Int.max] {
            XCTAssertNil(DelayedCapture(seconds: seconds, now: .zero, displayRevision: display))
        }
        for seconds in [3, 5, 10, 30] {
            XCTAssertNotNil(DelayedCapture(seconds: seconds, now: .zero, displayRevision: display))
        }
    }

    func testCeilingCountdownNeverSaysZeroBeforeDeadline() throws {
        let intent = try XCTUnwrap(DelayedCapture(seconds: 3, now: .seconds(7), displayRevision: display))
        XCTAssertEqual(intent.decision(now: .seconds(7), displayRevision: display, menuIsOpen: false), .wait(seconds: 3))
        XCTAssertEqual(intent.decision(now: .seconds(8), displayRevision: display, menuIsOpen: false), .wait(seconds: 2))
        XCTAssertEqual(intent.decision(now: .milliseconds(9_999), displayRevision: display, menuIsOpen: false), .wait(seconds: 1))
    }

    func testOnlyCapturesInBoundedDeadlineWindow() throws {
        let intent = try XCTUnwrap(DelayedCapture(seconds: 3, now: .zero, displayRevision: display))
        XCTAssertEqual(intent.decision(now: .seconds(3), displayRevision: display, menuIsOpen: false), .capture)
        XCTAssertEqual(intent.decision(now: .milliseconds(3_750), displayRevision: display, menuIsOpen: false), .capture)
        XCTAssertEqual(intent.decision(now: .milliseconds(3_751), displayRevision: display, menuIsOpen: false), .discard)
        XCTAssertEqual(intent.decision(now: .seconds(100), displayRevision: display, menuIsOpen: false), .discard)
    }

    func testMenuTrackingAndChangedDisplaySuppressCapture() throws {
        let intent = try XCTUnwrap(DelayedCapture(seconds: 3, now: .zero, displayRevision: display))
        XCTAssertEqual(intent.decision(now: .seconds(2), displayRevision: display, menuIsOpen: true), .wait(seconds: 1))
        XCTAssertEqual(intent.decision(now: .seconds(3), displayRevision: display, menuIsOpen: true), .discard)
        XCTAssertEqual(intent.decision(now: .seconds(2), displayRevision: display + 1, menuIsOpen: false), .discard)
        XCTAssertEqual(intent.decision(now: .seconds(3), displayRevision: display + 1, menuIsOpen: false), .discard)
    }
}
