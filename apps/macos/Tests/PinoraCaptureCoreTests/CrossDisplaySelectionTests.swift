import Foundation
import XCTest
@testable import PinoraCaptureCore

final class CrossDisplaySelectionTests: XCTestCase {
    private let left = CaptureDisplayLayout.Screen(id: 3, globalFrame: CGRect(x: -5, y: 0, width: 4, height: 4), scale: 1)
    private let right = CaptureDisplayLayout.Screen(id: 8, globalFrame: CGRect(x: 0, y: 0, width: 4, height: 4), scale: 2)
    private let upper = CaptureDisplayLayout.Screen(id: 9, globalFrame: CGRect(x: 0, y: 4, width: 4, height: 4), scale: 2)

    func testReverseDragMakesOneRequestForOnlyIntersectedDisplays() throws {
        let screens = [upper, right, left]
        var selection = try XCTUnwrap(CrossDisplaySelection(anchor: CGPoint(x: 3, y: 3), screens: screens, revision: 4))
        selection.drag(to: CGPoint(x: -4, y: 1), screens: Array(screens.reversed()), revision: 4)
        let request = try XCTUnwrap(selection.finish(screens: screens, revision: 4))
        XCTAssertEqual(request.globalSelection, CGRect(x: -4, y: 1, width: 7, height: 2))
        XCTAssertEqual(request.displayIDs, [3, 8])
        XCTAssertNil(selection.finish(screens: screens, revision: 4))
        XCTAssertNil(selection.preview)
        let frames: [UInt32: CaptureDisplayLayout.FrameDimensions] = [
            3: .init(width: 4, height: 4, revision: 4), 8: .init(width: 8, height: 8, revision: 4)
        ]
        XCTAssertNotNil(request.makeMosaic(frames: frames, screens: screens, revision: 4))
        XCTAssertNil(request.makeMosaic(frames: frames, screens: [left, upper], revision: 4))
        XCTAssertNil(request.makeMosaic(frames: frames, screens: screens, revision: 5))
    }

    func testHotPlugCancelsPermanentlyEvenIfLayoutReturns() throws {
        let screens = [left, right]
        var selection = try XCTUnwrap(CrossDisplaySelection(anchor: CGPoint(x: -3, y: 2), screens: screens, revision: 4))
        selection.drag(to: CGPoint(x: 2, y: 3), screens: screens, revision: 4)
        XCTAssertNotNil(selection.preview)
        selection.drag(to: CGPoint(x: 3, y: 1), screens: [left], revision: 5)
        selection.drag(to: CGPoint(x: 3, y: 1), screens: screens, revision: 4)
        XCTAssertNil(selection.preview)
        XCTAssertNil(selection.finish(screens: screens, revision: 4))
    }

    func testGapStartEmptyDragAndExplicitCancelNeverRequestCapture() throws {
        let screens = [left, right]
        XCTAssertNil(CrossDisplaySelection(anchor: CGPoint(x: -0.5, y: 2), screens: screens, revision: 4))
        let mirrored = CaptureDisplayLayout.Screen(id: 6, globalFrame: left.globalFrame, scale: 1)
        XCTAssertNil(CrossDisplaySelection(anchor: CGPoint(x: -3, y: 2), screens: [left, mirrored], revision: 4))
        var empty = try XCTUnwrap(CrossDisplaySelection(anchor: CGPoint(x: -3, y: 2), screens: screens, revision: 4))
        empty.drag(to: CGPoint(x: -3, y: 3), screens: screens, revision: 4)
        XCTAssertNil(empty.finish(screens: screens, revision: 4))
        var cancelled = try XCTUnwrap(CrossDisplaySelection(anchor: CGPoint(x: -3, y: 2), screens: screens, revision: 4))
        cancelled.drag(to: CGPoint(x: 2, y: 3), screens: screens, revision: 4)
        cancelled.cancel()
        XCTAssertNil(cancelled.finish(screens: screens, revision: 4))
    }
}
