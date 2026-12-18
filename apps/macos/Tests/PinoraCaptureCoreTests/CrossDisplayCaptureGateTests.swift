import XCTest
@testable import PinoraCaptureCore

final class CrossDisplayCaptureGateTests: XCTestCase {
    func testDeactivationDuringAcquisitionDisallowsLaterOutput() {
        var gate = CrossDisplayCaptureGate()
        gate.begin()
        XCTAssertTrue(gate.allowsAcquisition)
        gate.deactivate()
        XCTAssertFalse(gate.allowsAcquisition)
        XCTAssertFalse(gate.enterOutput())
        XCTAssertFalse(gate.allowsOutput)
    }

    func testOutputDialogMayChangeActivationAndCanOnlyBeEnteredOnce() {
        var gate = CrossDisplayCaptureGate()
        XCTAssertFalse(gate.enterOutput())
        gate.begin()
        XCTAssertTrue(gate.enterOutput())
        XCTAssertFalse(gate.allowsAcquisition)
        XCTAssertFalse(gate.enterOutput())
        gate.deactivate()
        XCTAssertTrue(gate.allowsOutput)
        gate.clear()
        XCTAssertFalse(gate.allowsOutput)
    }
}
