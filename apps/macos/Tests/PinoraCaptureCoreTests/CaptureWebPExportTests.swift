import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers
import XCTest
@testable import PinoraCaptureCore

final class CaptureWebPExportTests: XCTestCase {
    func testSelectedPNGConvertsPremultiplicationAndPreservesTopDownAlpha() throws {
        let width = 2
        let height = 2
        let bytes: [UInt8] = [
            255, 0, 0, 255, 0, 128, 0, 128,
            0, 0, 0, 0, 0, 0, 255, 255
        ]
        let color = try XCTUnwrap(CGColorSpace(name: CGColorSpace.sRGB))
        let bitmap = CGBitmapInfo.byteOrder32Big.union(
            CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedLast.rawValue)
        )
        let provider = try XCTUnwrap(CGDataProvider(data: Data(bytes) as CFData))
        let image = try XCTUnwrap(CGImage(width: width, height: height, bitsPerComponent: 8,
            bitsPerPixel: 32, bytesPerRow: width * 4, space: color, bitmapInfo: bitmap,
            provider: provider, decode: nil, shouldInterpolate: false, intent: .defaultIntent))
        let png = try XCTUnwrap(CaptureImage.png(from: image, crop: CGRect(x: 0, y: 0, width: width, height: height)))
        let webp = try XCTUnwrap(CaptureWebPExport.encodeSelectedPNG(png))
        let exact = try XCTUnwrap(CaptureWebPLossless.encode(width: width, height: height, bgra: [
            0, 0, 255, 255, 0, 255, 0, 128,
            0, 0, 0, 0, 255, 0, 0, 255
        ]))
        XCTAssertEqual(webp, Data(exact))
        let output = try XCTUnwrap(CGImageSourceCreateWithData(webp as CFData, nil))
        XCTAssertEqual(CGImageSourceGetType(output) as String?, UTType.webP.identifier)
        let decoded = try XCTUnwrap(CGImageSourceCreateImageAtIndex(output, 0, nil))
        XCTAssertEqual(decoded.width, width)
        XCTAssertEqual(decoded.height, height)
        XCTAssertNil(CaptureWebPExport.encodeSelectedPNG(webp))
    }

    func testWebPRequiresMatchingLocalFileExtensionAndIgnoresJPEGQuality() throws {
        let webp = try XCTUnwrap(CaptureSaveOptions(format: .webp, jpegQuality: 0))
        XCTAssertEqual(webp, .webp)
        XCTAssertTrue(webp.format.acceptsDestination(URL(fileURLWithPath: "/tmp/Selected.WEBP")))
        XCTAssertFalse(webp.format.acceptsDestination(URL(fileURLWithPath: "/tmp/Selected.webp.png")))
        XCTAssertFalse(webp.format.acceptsDestination(URL(fileURLWithPath: "/tmp/Selected.webp", isDirectory: true)))
        XCTAssertFalse(webp.format.acceptsDestination(try XCTUnwrap(URL(string: "https://example.com/Selected.webp"))))
    }
}
