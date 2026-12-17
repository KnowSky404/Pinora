import CoreGraphics
import XCTest
import PinoraCaptureCore

final class SelectionToolbarLayoutTests: XCTestCase {
    private let bounds = CGRect(x: 0, y: 0, width: 800, height: 600)
    private let toolbar = CGSize(width: 120, height: 40)

    func testAlignsBelowRightEdge() {
        let selection = CGRect(x: 300, y: 200, width: 300, height: 50)
        XCTAssertEqual(SelectionToolbarLayout.origin(for: selection, within: bounds, size: toolbar),
                       CGPoint(x: 480, y: 258))
    }

    func testMovesAboveAndClampsAtDisplayEdge() {
        let selection = CGRect(x: 760, y: 550, width: 40, height: 50)
        XCTAssertEqual(SelectionToolbarLayout.origin(for: selection, within: bounds, size: toolbar),
                       CGPoint(x: 668, y: 502))
    }

    func testFullDisplaySelectionStillKeepsToolbarReachable() {
        XCTAssertEqual(SelectionToolbarLayout.origin(for: bounds, within: bounds, size: toolbar),
                       CGPoint(x: 668, y: 548))
    }
}
