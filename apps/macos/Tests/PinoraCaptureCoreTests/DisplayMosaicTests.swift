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

    func testFractionalLastCellsStillSampleInsideSelection() throws {
        let tile = display(1, 0, 0, 10, 10, scale: 1)
        let narrow = try XCTUnwrap(DisplayMosaic(region: CGRect(x: 0.1, y: 0.1, width: 0.2, height: 0.2),
                                                 displays: [tile], revision: 1))
        XCTAssertEqual(narrow.width, 1)
        XCTAssertEqual(narrow.height, 1)
        XCTAssertEqual(narrow.sample(x: 0, y: 0, currentRevision: 1), .pixel(display: 1, x: 0, y: 0))
        let partial = try XCTUnwrap(DisplayMosaic(region: CGRect(x: 0.9, y: 0.9, width: 1.3, height: 1.3),
                                                  displays: [tile], revision: 1))
        XCTAssertEqual(partial.width, 2)
        XCTAssertEqual(partial.height, 2)
        XCTAssertEqual(partial.sample(x: 1, y: 0, currentRevision: 1), .pixel(display: 1, x: 2, y: 1))
        XCTAssertEqual(partial.sample(x: 0, y: 1, currentRevision: 1), .pixel(display: 1, x: 1, y: 2))
        XCTAssertEqual(partial.sample(x: 1, y: 1, currentRevision: 1), .pixel(display: 1, x: 2, y: 2))
    }

    func testRetainsSelectionEdgeGapsInsideDesktopEnvelope() throws {
        let top = display(1, 0, 0, 4, 2, scale: 1)
        let bottom = display(2, 0, 2, 2, 2, scale: 1)
        let plan = try XCTUnwrap(DisplayMosaic(region: CGRect(x: 1, y: 2, width: 5, height: 1),
                                               displays: [top, bottom], revision: 1))
        XCTAssertEqual(plan.width, 3)
        XCTAssertEqual(plan.sample(x: 0, y: 0, currentRevision: 1), .pixel(display: 2, x: 1, y: 0))
        XCTAssertEqual(plan.sample(x: 1, y: 0, currentRevision: 1), .gap)
        XCTAssertEqual(plan.sample(x: 2, y: 0, currentRevision: 1), .gap)
    }

    func testRendersAsymmetricMixedScaleWithOpaqueBlackGapAndPreservesAlpha() throws {
        let left = display(1, -2, 0, 1, 1, scale: 1)
        let right = display(2, 0, 0, 1, 1, scale: 2)
        let plan = try XCTUnwrap(DisplayMosaic(region: CGRect(x: -2, y: 0, width: 3, height: 1),
                                              displays: [right, left], revision: 2))
        let red: [UInt8] = [200, 0, 0, 72]
        let black: [UInt8] = [0, 0, 0, 255]
        let topLeft: [UInt8] = [1, 88, 2, 255]
        let topRight: [UInt8] = [2, 90, 4, 16]
        let bottomLeft: [UInt8] = [3, 8, 6, 255]
        let bottomRight: [UInt8] = [4, 9, 8, 48]
        let raster = try XCTUnwrap(plan.render(frames: [
            1: .init(width: 1, height: 1, revision: 2, bytes: red),
            2: .init(width: 2, height: 2, revision: 2, bytes: topLeft + topRight + bottomLeft + bottomRight)
        ], currentRevision: 2))
        XCTAssertEqual(raster.width, 6)
        XCTAssertEqual(raster.height, 2)
        let upper = red + red + black + black + topLeft + topRight
        let lower = red + red + black + black + bottomLeft + bottomRight
        XCTAssertEqual(raster.bytes, upper + lower)
    }

    func testRenderRejectsMissingStaleOrMalformedFrames() throws {
        let tile = display(1, 0, 0, 1, 1, scale: 1)
        let plan = try XCTUnwrap(DisplayMosaic(region: tile.bounds, displays: [tile], revision: 8))
        let bytes: [UInt8] = [9, 8, 7, 6]
        let valid: DisplayMosaic.RGBAFrame = .init(width: 1, height: 1, revision: 8, bytes: bytes)
        XCTAssertNil(plan.render(frames: [:], currentRevision: 8))
        XCTAssertNil(plan.render(frames: [1: valid], currentRevision: 9))
        XCTAssertNil(plan.render(frames: [1: .init(width: 2, height: 1, revision: 8, bytes: bytes)], currentRevision: 8))
        XCTAssertNil(plan.render(frames: [1: .init(width: 1, height: 1, revision: 7, bytes: bytes)], currentRevision: 8))
        XCTAssertNil(plan.render(frames: [1: .init(width: 1, height: 1, revision: 8, bytes: [9, 8, 7])], currentRevision: 8))
        XCTAssertEqual(plan.render(frames: [1: valid], currentRevision: 8)?.bytes, bytes)
    }

    private func display(_ id: UInt32, _ x: Int, _ y: Int, _ w: Int, _ h: Int, scale: Int) -> DisplayMosaic.Display {
        DisplayMosaic.Display(id: id, bounds: CGRect(x: CGFloat(x), y: CGFloat(y), width: CGFloat(w), height: CGFloat(h)),
                              width: w * scale, height: h * scale)
    }
}
