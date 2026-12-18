import Foundation
import XCTest
#if canImport(CoreGraphics)
import CoreGraphics
import CoreFoundation
#endif
@testable import PinoraCaptureCore

final class WhiteboardRasterTests: XCTestCase {
    func testFixedPackedRasterIsUniformOpaqueWhite() {
        let pixels = WhiteboardRaster.packedOpaqueWhite()
        XCTAssertEqual(WhiteboardRaster.width, 800)
        XCTAssertEqual(WhiteboardRaster.height, 600)
        XCTAssertEqual(WhiteboardRaster.bytesPerRow, 3_200)
        XCTAssertEqual(pixels.count, 1_920_000)
        let corners = [0, 799 * 4, 599 * 3_200, 599 * 3_200 + 799 * 4]
        for corner in corners {
            XCTAssertEqual(Array(pixels[corner..<corner + 4]), [255, 255, 255, 255])
        }
        XCTAssertTrue(pixels.allSatisfy { $0 == 255 })
    }

    #if canImport(CoreGraphics)
    func testNativeRasterUsesSRGBAAndExactDimensions() throws {
        let image = try XCTUnwrap(WhiteboardRaster.image())
        XCTAssertEqual(image.width, 800)
        XCTAssertEqual(image.height, 600)
        XCTAssertEqual(image.bytesPerRow, 3_200)
        XCTAssertEqual(image.bitsPerPixel, 32)
        XCTAssertEqual(image.alphaInfo, .premultipliedLast)
        let name = try XCTUnwrap(image.colorSpace?.name)
        XCTAssertTrue(CFEqual(name, CGColorSpace.sRGB))
    }
    #endif
}
