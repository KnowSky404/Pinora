import Foundation
import XCTest
@testable import PinoraCaptureCore

final class PinnedCaptureLayoutTests: XCTestCase {
    func testBoundsCountAndAggregatePixelsWithoutOverflow() {
        XCTAssertEqual(PinnedCaptureLayout.pixelCount(width: 6_000, height: 4_000, count: 0, usedPixels: 0), 24_000_000)
        XCTAssertNil(PinnedCaptureLayout.pixelCount(width: 6_000, height: 4_000, count: 1, usedPixels: 1))
        XCTAssertNil(PinnedCaptureLayout.pixelCount(width: 2, height: 2, count: 12, usedPixels: 0))
        XCTAssertNil(PinnedCaptureLayout.pixelCount(width: Int.max, height: Int.max, count: 0, usedPixels: 0))
        XCTAssertNil(PinnedCaptureLayout.pixelCount(width: 2, height: 2, count: 0, usedPixels: -1))
    }

    func testFitPreservesAspectAndOriginOnNegativeDisplay() throws {
        let area = CGRect(x: -900, y: -400, width: 800, height: 600)
        let big = try XCTUnwrap(PinnedCaptureLayout.initialFrame(width: 4000, height: 2000, usable: area))
        XCTAssertEqual(big, CGRect(x: -900, y: -300, width: 800, height: 400))
        let small = try XCTUnwrap(PinnedCaptureLayout.initialFrame(width: 100, height: 50, usable: area))
        XCTAssertEqual(small.size, CGSize(width: 100, height: 50))
        XCTAssertTrue(area.contains(small))
        XCTAssertNil(PinnedCaptureLayout.initialFrame(width: 2, height: 2, usable: .infinite))
    }
}
