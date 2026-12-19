import XCTest
@testable import PinoraCaptureCore

final class PinnedCapturePositionLockTests: XCTestCase {
    func testLockAndUnlockDoNotBroadenOriginalCapabilities() {
        var lock = PinnedCapturePositionLock(movable: true, resizable: true)
        var restricted = PinnedCapturePositionLock(movable: true, resizable: false)
        XCTAssertTrue(lock.canMove)
        XCTAssertTrue(lock.canResize)
        for _ in 0..<2 {
            XCTAssertTrue(lock.toggle())
            XCTAssertFalse(lock.canMove)
            XCTAssertFalse(lock.canResize)
            XCTAssertTrue(lock.toggle())
            XCTAssertTrue(lock.canMove)
            XCTAssertTrue(lock.canResize)
        }
        XCTAssertTrue(restricted.toggle())
        XCTAssertTrue(restricted.toggle())
        XCTAssertTrue(restricted.canMove)
        XCTAssertFalse(restricted.canResize)
    }

    func testCloseCannotReenablePositionChanges() {
        var lock = PinnedCapturePositionLock(movable: true, resizable: true)
        lock.close()
        XCTAssertFalse(lock.toggle())
        XCTAssertFalse(lock.canMove)
        XCTAssertFalse(lock.canResize)
    }
}
