#if canImport(CoreGraphics) && canImport(ImageIO)
import CoreGraphics
import Foundation
import ImageIO
import XCTest
@testable import PinoraCaptureCore

final class MosaicImageTests: XCTestCase {
    func testPNGUsesTopLeftRowsAndNormalizesStraightAlpha() throws {
        let bytes: [UInt8] = [
            255, 0, 0, 255, 0, 255, 0, 128,
            0, 0, 255, 255, 0, 0, 0, 0
        ]
        let original = DisplayMosaic.RGBAFrame(width: 2, height: 2, revision: 1, bytes: bytes)
        let png = try XCTUnwrap(MosaicImage.png(from: original))
        let source = try XCTUnwrap(CGImageSourceCreateWithData(png as CFData, nil))
        let image = try XCTUnwrap(CGImageSourceCreateImageAtIndex(source, 0, nil))
        let decoded = try XCTUnwrap(MosaicImage.frame(from: image, revision: 1))
        XCTAssertEqual(decoded.width, 2)
        XCTAssertEqual(decoded.height, 2)
        XCTAssertEqual(decoded.bytes, bytes)
    }

    func testInvalidFrameCannotEncode() {
        XCTAssertNil(MosaicImage.png(from: .init(width: 1, height: 1, revision: 0, bytes: [1, 2, 3])))
    }
}
#endif
