import Foundation
import XCTest
#if canImport(CoreGraphics)
import CoreGraphics
import CoreFoundation
#endif
@testable import PinoraCaptureCore

final class WhiteboardRasterTests: XCTestCase {
    func testDefaultsKeepOpaqueWhiteAndExactPackedDimensions() throws {
        let canvas = try WhiteboardRaster(width: String(WhiteboardRaster.defaultWidth),
                                          height: String(WhiteboardRaster.defaultHeight), transparent: false)
        let pixels = canvas.packedPixels()
        XCTAssertEqual(canvas.width, 800)
        XCTAssertEqual(canvas.height, 600)
        XCTAssertEqual(canvas.bytesPerRow, 3_200)
        XCTAssertEqual(pixels.count, 1_920_000)
        let corners = [0, 799 * 4, 599 * 3_200, 599 * 3_200 + 799 * 4]
        for corner in corners {
            XCTAssertEqual(Array(pixels[corner..<corner + 4]), [255, 255, 255, 255])
        }
        XCTAssertTrue(pixels.allSatisfy { $0 == 255 })
    }

    func testCustomTransparencyIsPremultipliedZeroAndAxisLimitCanBeExact() throws {
        let small = try WhiteboardRaster(width: "3", height: "2", transparent: true)
        XCTAssertEqual(small.bytesPerRow, 12)
        XCTAssertEqual(small.packedPixels(), Data(repeating: 0, count: 24))
        let edge = try WhiteboardRaster(width: "8192", height: "1", transparent: false)
        XCTAssertEqual(edge.bytesPerRow, 32_768)
        XCTAssertEqual(edge.packedPixels().count, 32_768)
    }

    func testRejectsInvalidInputDimensionsAndAreaWithDistinctErrors() throws {
        for value in ["", "-1", " 12", "1.4", "12x", "１２"] {
            XCTAssertThrowsError(try WhiteboardRaster(width: value, height: "1", transparent: false)) {
                XCTAssertEqual($0 as? WhiteboardRaster.InputError, .invalidNumber)
            }
        }
        for value in ["0", "8193", "12345", String(repeating: "9", count: 512)] {
            XCTAssertThrowsError(try WhiteboardRaster(width: "1", height: value, transparent: true)) {
                XCTAssertEqual($0 as? WhiteboardRaster.InputError, .dimensionsOutOfRange)
            }
        }
        _ = try WhiteboardRaster(width: "4000", height: "4000", transparent: true)
        XCTAssertThrowsError(try WhiteboardRaster(width: "4000", height: "4001", transparent: true)) {
            XCTAssertEqual($0 as? WhiteboardRaster.InputError, .pixelLimit)
        }
    }

    #if canImport(CoreGraphics)
    func testNativeRasterUsesSRGBAAndExactDimensions() throws {
        let canvas = try WhiteboardRaster(width: "731", height: "821", transparent: true)
        let image = try XCTUnwrap(canvas.image())
        XCTAssertEqual(image.width, 731)
        XCTAssertEqual(image.height, 821)
        XCTAssertEqual(image.bytesPerRow, 2_924)
        XCTAssertEqual(image.bitsPerPixel, 32)
        XCTAssertEqual(image.alphaInfo, .premultipliedLast)
        let name = try XCTUnwrap(image.colorSpace?.name)
        XCTAssertTrue(CFEqual(name, CGColorSpace.sRGB))
        let png = try XCTUnwrap(CaptureImage.png(from: image, crop: CGRect(x: 0, y: 0, width: 731, height: 821)))
        XCTAssertFalse(png.isEmpty)
    }
    #endif
}
