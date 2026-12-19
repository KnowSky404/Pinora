import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers
import XCTest
@testable import PinoraCaptureCore

final class OpaqueMaskPNGRoundTripTests: XCTestCase {
    @MainActor
    func testPreparedPNGPreservesOpaqueMaskAndSurroundingPixels() async throws {
        // Top-down, premultiplied sRGB RGBA. Asymmetric rows expose vertical flips.
        let source: [UInt8] = [
            255, 0, 0, 255,   0, 128, 0, 128,   0, 0, 255, 255,
            0, 0, 0, 0,       255, 255, 0, 255,  0, 255, 255, 255
        ]
        let width = 3
        let height = 2
        let colorSpace = try XCTUnwrap(CGColorSpace(name: CGColorSpace.sRGB))
        let bitmapInfo = CGBitmapInfo.byteOrder32Big.union(
            CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedLast.rawValue)
        )
        let masked = try OpaquePixelMask.replacing(
            source, width: width, height: height, bytesPerRow: width * 4,
            from: .init(x: 2, y: 0.9), to: .init(x: 1.1, y: 0.1)
        )
        let provider = try XCTUnwrap(CGDataProvider(data: Data(masked) as CFData))
        let edited = try XCTUnwrap(CGImage(
            width: width, height: height, bitsPerComponent: 8, bitsPerPixel: 32,
            bytesPerRow: width * 4, space: colorSpace, bitmapInfo: bitmapInfo,
            provider: provider, decode: nil, shouldInterpolate: false, intent: .defaultIntent
        ))
        let prepared = await PreparedAnnotationOutput.prepare(applied: edited, isCurrent: { true }) { image in
            CaptureImage.png(from: image, crop: CGRect(x: 0, y: 0, width: width, height: height))
        }
        guard case let .ready(output) = prepared else { return XCTFail("Expected a prepared PNG") }
        let png = try XCTUnwrap(CGImageSourceCreateWithData(output.png as CFData, nil))
        XCTAssertEqual(CGImageSourceGetType(png) as String?, UTType.png.identifier)
        XCTAssertEqual(CGImageSourceGetCount(png), 1)
        let decoded = try XCTUnwrap(CGImageSourceCreateImageAtIndex(png, 0, nil))
        XCTAssertEqual(decoded.width, width)
        XCTAssertEqual(decoded.height, height)

        var actual = [UInt8](repeating: 0, count: source.count)
        try actual.withUnsafeMutableBytes { raw in
            let context = try XCTUnwrap(CGContext(
                data: raw.baseAddress, width: width, height: height, bitsPerComponent: 8,
                bytesPerRow: width * 4, space: colorSpace, bitmapInfo: bitmapInfo.rawValue
            ))
            context.setBlendMode(.copy)
            context.interpolationQuality = .none
            context.draw(decoded, in: CGRect(x: 0, y: 0, width: width, height: height))
        }
        XCTAssertEqual(actual, [
            255, 0, 0, 255,   0, 0, 0, 255,     0, 0, 255, 255,
            0, 0, 0, 0,       255, 255, 0, 255,  0, 255, 255, 255
        ])
    }
}
