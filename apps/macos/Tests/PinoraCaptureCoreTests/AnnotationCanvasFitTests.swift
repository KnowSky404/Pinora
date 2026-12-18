import XCTest
@testable import PinoraCaptureCore

final class AnnotationCanvasFitTests: XCTestCase {
    func testAspectFitExcludesLetterboxAndRetainsOrigin() throws {
        let rect = try XCTUnwrap(AnnotationCanvasFit.rect(
            imageWidth: 400, imageHeight: 200, in: CGRect(x: -100, y: 20, width: 100, height: 100)
        ))
        XCTAssertEqual(rect, CGRect(x: -100, y: 45, width: 100, height: 50))
        let portrait = try XCTUnwrap(AnnotationCanvasFit.rect(
            imageWidth: 100, imageHeight: 400, in: CGRect(x: 5, y: 8, width: 200, height: 100)
        ))
        XCTAssertEqual(portrait, CGRect(x: 92.5, y: 8, width: 25, height: 100))
    }

    func testSmallImagesDoNotUpscale() {
        XCTAssertEqual(AnnotationCanvasFit.rect(
            imageWidth: 20, imageHeight: 10, in: CGRect(x: 0, y: 0, width: 120, height: 80)
        ), CGRect(x: 50, y: 35, width: 20, height: 10))
    }

    func testInvalidViewportCannotStartDrawing() {
        for rect in [CGRect.zero, CGRect.null, CGRect(x: 0, y: 0, width: -10, height: 10),
                     CGRect(x: 0, y: 0, width: CGFloat.infinity, height: 10)] {
            XCTAssertNil(AnnotationCanvasFit.rect(imageWidth: 20, imageHeight: 10, in: rect))
        }
        XCTAssertNil(AnnotationCanvasFit.rect(imageWidth: 0, imageHeight: 10,
                                              in: CGRect(x: 0, y: 0, width: 10, height: 10)))
    }
}
