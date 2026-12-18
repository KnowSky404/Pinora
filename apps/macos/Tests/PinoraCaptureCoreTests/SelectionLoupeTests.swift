import Foundation
import XCTest
@testable import PinoraCaptureCore

final class SelectionLoupeTests: XCTestCase {
    private let bounds = CGRect(x: 0, y: 0, width: 200, height: 100)

    func testFractionalScaleSamplesPhysicalTarget() throws {
        let sample = try XCTUnwrap(SelectionLoupe(point: CGPoint(x: 40.1, y: 30.2), bounds: bounds,
                                                 width: 301, height: 251))
        XCTAssertEqual(sample.sample, CGRect(x: 55, y: 70, width: 11, height: 11))
        XCTAssertEqual(sample.target, CGPoint(x: 5, y: 5))
    }

    func testOppositeEdgesClampWithoutMovingTarget() throws {
        let first = try XCTUnwrap(SelectionLoupe(point: .zero, bounds: bounds, width: 400, height: 200))
        XCTAssertEqual(first.sample.origin, .zero)
        XCTAssertEqual(first.target, .zero)
        let last = try XCTUnwrap(SelectionLoupe(point: CGPoint(x: 199.99, y: 99.99), bounds: bounds,
                                               width: 400, height: 200))
        XCTAssertEqual(last.sample, CGRect(x: 389, y: 189, width: 11, height: 11))
        XCTAssertEqual(last.target, CGPoint(x: 10, y: 10))
    }

    func testSmallFramesAndOutsidePoints() throws {
        let small = try XCTUnwrap(SelectionLoupe(point: CGPoint(x: 102, y: 80), bounds: bounds, width: 3, height: 2))
        XCTAssertEqual(small.sample, CGRect(x: 0, y: 0, width: 3, height: 2))
        XCTAssertEqual(small.target, CGPoint(x: 1, y: 1))
        XCTAssertNil(SelectionLoupe(point: CGPoint(x: 250, y: 0), bounds: bounds, width: 400, height: 200))
        XCTAssertNil(SelectionLoupe(point: .zero, bounds: bounds, width: 0, height: 200))
    }

    func testPlacementAlternatesOrHidesAroundControls() throws {
        let space = CGRect(x: 0, y: 0, width: 300, height: 300)
        let pointer = CGPoint(x: 150, y: 150)
        let size = CGSize(width: 80, height: 80)
        let blocker = CGRect(x: 170, y: 170, width: 100, height: 100)
        let frame = try XCTUnwrap(SelectionLoupe.frame(around: pointer, within: space, size: size, avoiding: [blocker]))
        XCTAssertFalse(frame.intersects(blocker))
        XCTAssertFalse(frame.contains(pointer))
        XCTAssertTrue(space.contains(frame))
        XCTAssertNil(SelectionLoupe.frame(around: pointer, within: space, size: size, avoiding: [space]))
    }

    func testFullScreenSelectionFallsBackToSafeInterior() throws {
        let space = CGRect(x: 0, y: 0, width: 360, height: 340)
        let pointer = CGPoint(x: 160, y: 160)
        let size = CGSize(width: 88, height: 88)
        let badge = CGRect(x: 190, y: 190, width: 95, height: 24)
        let frame = try XCTUnwrap(SelectionLoupe.frame(around: pointer, within: space, size: size,
                                                     selection: space, avoiding: [badge]))
        XCTAssertTrue(space.insetBy(dx: 8, dy: 8).contains(frame))
        XCTAssertFalse(frame.intersects(badge))
        XCTAssertFalse(frame.contains(pointer))
    }

    func testExteriorWinsAndTightSelectionStillHides() throws {
        let space = CGRect(x: 0, y: 0, width: 320, height: 300)
        let region = CGRect(x: 0, y: 0, width: 320, height: 185)
        let pointer = CGPoint(x: 140, y: 165)
        let size = CGSize(width: 80, height: 80)
        let outside = try XCTUnwrap(SelectionLoupe.frame(around: pointer, within: space, size: size,
                                                       selection: region, avoiding: []))
        XCTAssertFalse(outside.intersects(region))
        let tight = CGRect(x: 0, y: 0, width: 150, height: 150)
        XCTAssertNil(SelectionLoupe.frame(around: CGPoint(x: 75, y: 75), within: tight, size: size,
                                         selection: tight, avoiding: []))
    }
}
