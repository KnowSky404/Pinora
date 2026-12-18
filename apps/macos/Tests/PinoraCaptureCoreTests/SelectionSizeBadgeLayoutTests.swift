import Foundation
import XCTest
@testable import PinoraCaptureCore

final class SelectionSizeBadgeLayoutTests: XCTestCase {
    private let bounds = CGRect(x: 0, y: 0, width: 600, height: 400)
    private let size = CGSize(width: 80, height: 20)

    func testPrefersAboveAndClampsRightEdge() throws {
        let region = CGRect(x: 590, y: 80, width: 10, height: 50)
        let badge = try XCTUnwrap(SelectionSizeBadgeLayout.frame(for: region, within: bounds, size: size))
        XCTAssertEqual(badge, CGRect(x: 512, y: 52, width: 80, height: 20))
        XCTAssertFalse(badge.intersects(region))
    }

    func testTopEdgeMovesBelowAndToolbarMovesItInside() throws {
        let region = CGRect(x: 10, y: 0, width: 120, height: 100)
        let below = try XCTUnwrap(SelectionSizeBadgeLayout.frame(for: region, within: bounds, size: size))
        XCTAssertEqual(below.minY, 108)
        let toolbar = CGRect(x: 0, y: 104, width: 200, height: 44)
        let inside = try XCTUnwrap(SelectionSizeBadgeLayout.frame(for: region, within: bounds, size: size, avoiding: toolbar))
        XCTAssertEqual(inside.origin, CGPoint(x: 18, y: 8))
        XCTAssertTrue(region.insetBy(dx: 8, dy: 8).contains(inside))
        XCTAssertFalse(inside.intersects(toolbar))
    }

    func testFullScreenBadgeIsAwayFromCorners() throws {
        let bottomToolbar = CGRect(x: 120, y: 340, width: 460, height: 44)
        let badge = try XCTUnwrap(SelectionSizeBadgeLayout.frame(for: bounds, within: bounds, size: size, avoiding: bottomToolbar))
        XCTAssertTrue(bounds.insetBy(dx: 8, dy: 8).contains(badge))
        XCTAssertFalse(badge.intersects(bottomToolbar))
    }

    func testTinyRegionWithBlockedExteriorAndNoSpaceIsHidden() {
        let region = CGRect(x: 2, y: 2, width: 8, height: 8)
        let toolbar = CGRect(x: 0, y: 13, width: 250, height: 44)
        XCTAssertNil(SelectionSizeBadgeLayout.frame(for: region, within: bounds, size: size, avoiding: toolbar))
        XCTAssertNil(SelectionSizeBadgeLayout.frame(for: .zero, within: bounds, size: size))
        XCTAssertNil(SelectionSizeBadgeLayout.frame(for: region, within: CGRect(x: 0, y: 0, width: 40, height: 40), size: size))
    }
}
