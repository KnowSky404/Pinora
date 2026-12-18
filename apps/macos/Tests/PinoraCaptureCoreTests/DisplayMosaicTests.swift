import Foundation
import XCTest
@testable import PinoraCaptureCore

final class DisplayMosaicTests: XCTestCase {
    func testMixedScaleUsesOneSeamAndMaintainsBothSourceOrigins() throws {
        let left = display(1, -100, -20, 100, 60, scale: 1)
        let right = display(2, 0, -20, 100, 60, scale: 2)
        let plan = try XCTUnwrap(DisplayMosaic(region: CGRect(x: -10, y: -10, width: 20, height: 10),
                                              displays: [left, right], revision: 7))
        XCTAssertEqual(plan.width, 40)
        XCTAssertEqual(plan.height, 20)
        XCTAssertEqual(plan.sample(x: 0, y: 0, currentRevision: 7), .pixel(display: 1, x: 90, y: 10))
        XCTAssertEqual(plan.sample(x: 19, y: 19, currentRevision: 7), .pixel(display: 1, x: 99, y: 19))
        XCTAssertEqual(plan.sample(x: 20, y: 0, currentRevision: 7), .pixel(display: 2, x: 0, y: 20))
        XCTAssertEqual(plan.sample(x: 39, y: 19, currentRevision: 7), .pixel(display: 2, x: 19, y: 39))
        XCTAssertEqual(plan.sample(x: 20, y: 0, currentRevision: 8), .invalid)
        XCTAssertEqual(plan.sample(x: 40, y: 0, currentRevision: 7), .invalid)
    }

    func testGapHasNoSourceAndReversingDragDoesNotChangePlan() throws {
        let left = display(1, -12, -6, 10, 10, scale: 1)
        let right = display(2, 0, -6, 10, 10, scale: 1)
        let f = try XCTUnwrap(DisplayMosaic(region: CGRect(x: -4, y: -2, width: 6, height: 2),
                                           displays: [left, right], revision: 1))
        let r = try XCTUnwrap(DisplayMosaic(region: CGRect(x: 2, y: 0, width: -6, height: -2),
                                           displays: [right, left], revision: 1))
        XCTAssertEqual(f.width, 6)
        for x in 0..<f.width {
            XCTAssertEqual(f.sample(x: x, y: 0, currentRevision: 1), r.sample(x: x, y: 0, currentRevision: 1))
        }
        XCTAssertEqual(f.sample(x: 1, y: 0, currentRevision: 1), .pixel(display: 1, x: 9, y: 4))
        XCTAssertEqual(f.sample(x: 2, y: 0, currentRevision: 1), .gap)
        XCTAssertEqual(f.sample(x: 3, y: 0, currentRevision: 1), .gap)
        XCTAssertEqual(f.sample(x: 4, y: 0, currentRevision: 1), .pixel(display: 2, x: 0, y: 4))
        XCTAssertNil(DisplayMosaic(region: CGRect(x: -2, y: -2, width: 2, height: 2),
                                   displays: [left, right], revision: 1))
    }

    func testRejectsAmbiguousOrInvalidLayouts() {
        let a = display(1, 0, 0, 10, 10, scale: 1)
        let overlap = display(2, 5, 0, 10, 10, scale: 2)
        let duplicate = display(1, 10, 0, 10, 10, scale: 1)
        XCTAssertNil(DisplayMosaic(region: a.bounds, displays: [a, overlap], revision: 1))
        XCTAssertNil(DisplayMosaic(region: a.bounds, displays: [a, duplicate], revision: 1))
        XCTAssertNil(DisplayMosaic(region: .infinite, displays: [a], revision: 1))
        XCTAssertNil(DisplayMosaic(region: a.bounds, displays: [], revision: 1))
    }

    func testRejectsOversizeOutputBeforeAnyRasterAllocation() {
        let a = display(1, 0, 0, 5000, 5000, scale: 1)
        let b = display(2, 5000, 0, 5000, 5000, scale: 1)
        XCTAssertNil(DisplayMosaic(region: a.bounds.union(b.bounds), displays: [a, b], revision: 1))
        let huge = DisplayMosaic.Display(id: 3, bounds: a.bounds, width: Int.max, height: 2)
        XCTAssertNil(DisplayMosaic(region: a.bounds, displays: [huge], revision: 1))
    }

    private func display(_ id: UInt32, _ x: Int, _ y: Int, _ w: Int, _ h: Int, scale: Int) -> DisplayMosaic.Display {
        DisplayMosaic.Display(id: id, bounds: CGRect(x: CGFloat(x), y: CGFloat(y), width: CGFloat(w), height: CGFloat(h)),
                              width: w * scale, height: h * scale)
    }
}
