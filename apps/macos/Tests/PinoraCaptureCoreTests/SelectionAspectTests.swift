import Foundation
import XCTest
@testable import PinoraCaptureCore

final class SelectionAspectTests: XCTestCase {
    func testLargestCenteredInscribedSelectionAndOddResidual() {
        let input = CGRect(x: 50, y: 21, width: 55, height: 40)
        XCTAssertEqual(SelectionAspect.square.inscribedCrop(in: input), CGRect(x: 57, y: 21, width: 40, height: 40))
        XCTAssertEqual(SelectionAspect.standard.inscribedCrop(in: input), CGRect(x: 51, y: 21, width: 52, height: 39))
        XCTAssertEqual(SelectionAspect.wide.inscribedCrop(in: input), CGRect(x: 53, y: 27, width: 48, height: 27))
        XCTAssertNil(SelectionAspect.wide.inscribedCrop(in: CGRect(x: 0, y: 0, width: 15, height: 50)))
        XCTAssertNil(SelectionAspect.square.inscribedCrop(in: CGRect(x: 0.5, y: 0, width: 10, height: 10)))
    }

    func testFractionalViewRoundTripsAtRasterEdge() throws {
        let input = CGRect(x: 264, y: 171, width: 53, height: 36)
        let crop = try XCTUnwrap(SelectionAspect.wide.inscribedCrop(in: input))
        XCTAssertTrue(input.contains(crop))
        let bounds = CGRect(x: 0, y: 0, width: 165.5, height: 103.25)
        let box = try XCTUnwrap(KeyboardSelectionResize.viewBox(for: crop, in: bounds, image: CGSize(width: 317, height: 207)))
        XCTAssertEqual(CaptureImage.pixelCrop(from: box.origin, to: CGPoint(x: box.maxX, y: box.maxY),
                                               displaySize: bounds.size, imageWidth: 317, imageHeight: 207), crop)
    }
}
