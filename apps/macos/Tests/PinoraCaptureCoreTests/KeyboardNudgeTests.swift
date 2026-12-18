import Foundation
import XCTest
@testable import PinoraCaptureCore

final class KeyboardNudgeTests: XCTestCase {
    private let bounds = CGRect(x: 0, y: 0, width: 100, height: 80)
    private let box = CGRect(x: 20, y: 20, width: 40, height: 30)

    func testPlainAndShiftPreserveSizeAndUsePhysicalPixelPitch() {
        let retina = SelectionGeometry(bounds: bounds, imageWidth: 200, imageHeight: 160)
        XCTAssertEqual(retina.keyboardNudged(box, dx: 1, dy: 0, fast: false), box.offsetBy(dx: 0.5, dy: 0))
        XCTAssertEqual(retina.keyboardNudged(box, dx: 1, dy: 0, fast: true), box.offsetBy(dx: 5, dy: 0))
        XCTAssertEqual(retina.keyboardNudged(box, dx: 0, dy: -1, fast: true), box.offsetBy(dx: 0, dy: -5))
        let regular = SelectionGeometry(bounds: bounds, imageWidth: 100, imageHeight: 80)
        XCTAssertEqual(regular.keyboardNudged(box, dx: -1, dy: 0, fast: true), box.offsetBy(dx: -10, dy: 0))
        XCTAssertEqual(regular.keyboardNudged(box, dx: 0, dy: 1, fast: true), box.offsetBy(dx: 0, dy: 10))
    }

    func testFastNudgeClampsBothEdgesWithoutShrinkingAndRejectsDiagonal() {
        let geometry = SelectionGeometry(bounds: bounds, imageWidth: 200, imageHeight: 160)
        let topLeft = CGRect(x: 2, y: 1, width: 30, height: 20)
        let bottomRight = CGRect(x: 68, y: 59, width: 30, height: 20)
        XCTAssertEqual(geometry.keyboardNudged(topLeft, dx: -1, dy: 0, fast: true).minX, 0)
        XCTAssertEqual(geometry.keyboardNudged(topLeft, dx: 0, dy: -1, fast: true).minY, 0)
        XCTAssertEqual(geometry.keyboardNudged(bottomRight, dx: 1, dy: 0, fast: true).maxX, 100)
        let down = geometry.keyboardNudged(bottomRight, dx: 0, dy: 1, fast: true)
        XCTAssertEqual(down.maxY, 80)
        XCTAssertEqual(down.size, bottomRight.size)
        XCTAssertEqual(geometry.keyboardNudged(box, dx: 1, dy: 1, fast: true), box)
    }
}
