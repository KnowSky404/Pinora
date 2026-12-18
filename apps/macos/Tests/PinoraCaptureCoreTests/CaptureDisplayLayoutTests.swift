import Foundation
import XCTest
@testable import PinoraCaptureCore

final class CaptureDisplayLayoutTests: XCTestCase {
    func testConvertsGlobalBottomLeftToRasterTopLeftUsingMeasuredSize() throws {
        let lower = CaptureDisplayLayout.Screen(id: 1, globalFrame: CGRect(x: -4, y: -4, width: 4, height: 4), scale: 1)
        let upper = CaptureDisplayLayout.Screen(id: 2, globalFrame: CGRect(x: -4, y: 0, width: 4, height: 4), scale: 1)
        let layout = try XCTUnwrap(CaptureDisplayLayout(screens: [lower, upper], revision: 5))
        let mosaic = try XCTUnwrap(layout.makeMosaic(globalSelection: CGRect(x: -4, y: -1, width: 2, height: 2),
                                                     frames: [1: .init(width: 4, height: 4, revision: 5),
                                                              2: .init(width: 8, height: 8, revision: 5)],
                                                     currentRevision: 5))
        XCTAssertEqual(mosaic.width, 4)
        XCTAssertEqual(mosaic.height, 4)
        XCTAssertEqual(mosaic.sample(x: 0, y: 0, currentRevision: 5), .pixel(display: 2, x: 0, y: 6))
        XCTAssertEqual(mosaic.sample(x: 0, y: 2, currentRevision: 5), .pixel(display: 1, x: 0, y: 0))
    }

    func testLayoutComparisonRejectsEpochDisplayAndScaleChanges() throws {
        let a = CaptureDisplayLayout.Screen(id: 1, globalFrame: CGRect(x: 0, y: 0, width: 4, height: 4), scale: 1)
        let b = CaptureDisplayLayout.Screen(id: 2, globalFrame: CGRect(x: -4, y: 0, width: 4, height: 4), scale: 2)
        let layout = try XCTUnwrap(CaptureDisplayLayout(screens: [a, b], revision: 9))
        XCTAssertTrue(layout.matches(screens: [b, a], revision: 9))
        XCTAssertFalse(layout.matches(screens: [b, a], revision: 10))
        XCTAssertFalse(layout.matches(screens: [b], revision: 9))
        XCTAssertFalse(layout.matches(screens: [a, .init(id: 2, globalFrame: b.globalFrame, scale: 1)], revision: 9))
        XCTAssertNil(CaptureDisplayLayout(screens: [a, a], revision: 9))
    }

    func testMissingStaleAndUntouchedFrames() throws {
        let a = CaptureDisplayLayout.Screen(id: 1, globalFrame: CGRect(x: 0, y: 0, width: 4, height: 4), scale: 1)
        let b = CaptureDisplayLayout.Screen(id: 2, globalFrame: CGRect(x: 4, y: 0, width: 4, height: 4), scale: 2)
        let layout = try XCTUnwrap(CaptureDisplayLayout(screens: [a, b], revision: 3))
        let frames: [UInt32: CaptureDisplayLayout.FrameDimensions] = [1: .init(width: 4, height: 4, revision: 3)]
        XCTAssertNotNil(layout.makeMosaic(globalSelection: a.globalFrame, frames: frames, currentRevision: 3))
        XCTAssertNil(layout.makeMosaic(globalSelection: a.globalFrame, frames: frames, currentRevision: 4))
        XCTAssertNil(layout.makeMosaic(globalSelection: a.globalFrame.union(b.globalFrame), frames: frames, currentRevision: 3))
        XCTAssertNil(layout.makeMosaic(globalSelection: a.globalFrame,
                                       frames: [1: .init(width: 4, height: 4, revision: 2)], currentRevision: 3))
    }
}
