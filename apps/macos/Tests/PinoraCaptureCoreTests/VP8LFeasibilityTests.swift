import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers
import XCTest
@testable import PinoraCaptureCore

final class VP8LFeasibilityTests: XCTestCase {
    func testConstantPixelAndAsymmetricAlphaMatchIndependentReferenceBytes() throws {
        // Reference bytes reproduced with a separate bit-list implementation of the Windows
        // subset and independently decoded as exact BGRA with FFmpeg. No decoder dependency here.
        let constant = try XCTUnwrap(CaptureWebPLossless.encode(width: 1, height: 1, bgra: [11, 22, 33, 255]))
        XCTAssertEqual(hex(constant), "524946461a000000574542505650384c0d0000002f00000010a84543bad0ff020000")

        let alpha = try XCTUnwrap(CaptureWebPLossless.encode(width: 2, height: 2, bgra: [
            11, 22, 33, 255, 99, 22, 44, 128,
            1, 22, 2, 0, 70, 22, 90, 255
        ]))
        XCTAssertEqual(hex(alpha),
            "5249464690000000574542505650384c840000002f01400010a8050402000010" +
            String(repeating: "ff", count: 32) + "1008000040fc" +
            String(repeating: "ff", count: 31) + "4320000000f1" +
            String(repeating: "ff", count: 31) + "5f0042e87f1ae3002040002db17f")
    }

    func testNoiseWorstCaseIsBoundedByRawBytesPlusSmallHeader() throws {
        let bgra = (0..<(64 * 64 * 4)).map { UInt8(truncatingIfNeeded: ($0 * 71) ^ ($0 / 4)) }
        let encoded = try XCTUnwrap(CaptureWebPLossless.encode(width: 64, height: 64, bgra: bgra))
        XCTAssertLessThanOrEqual(encoded.count, bgra.count + 256)
        XCTAssertNil(CaptureWebPLossless.encode(width: Int.max, height: 64, bgra: []))
    }

    func testNativeDecoderRoundTripsTopDownColorAndAlphaBeyondFixtureCap() throws {
        let width = 97
        let height = 79
        var bgra: [UInt8] = []
        var expected: [UInt8] = []
        for y in 0..<height {
            for x in 0..<width {
                let blue: UInt8 = x.isMultiple(of: 2) ? 255 : 0
                let green: UInt8 = y.isMultiple(of: 2) ? 0 : 255
                let red: UInt8 = y < height / 2 ? 255 : 0
                let alpha: UInt8 = x % 3 == 0 ? 128 : (x % 3 == 1 ? 0 : 255)
                bgra += [blue, green, red, alpha]
                expected += [red == 0 ? 0 : alpha, green == 0 ? 0 : alpha, blue == 0 ? 0 : alpha, alpha]
            }
        }
        let encoded = try XCTUnwrap(CaptureWebPLossless.encode(width: width, height: height, bgra: bgra))
        let source = try XCTUnwrap(CGImageSourceCreateWithData(Data(encoded) as CFData, nil))
        XCTAssertEqual(CGImageSourceGetType(source) as String?, UTType.webP.identifier)
        XCTAssertEqual(CGImageSourceGetCount(source), 1)
        let image = try XCTUnwrap(CGImageSourceCreateImageAtIndex(source, 0, nil))
        XCTAssertEqual(image.width, width)
        XCTAssertEqual(image.height, height)
        let color = try XCTUnwrap(CGColorSpace(name: CGColorSpace.sRGB))
        let info = CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue
        var actual = [UInt8](repeating: 0, count: expected.count)
        try actual.withUnsafeMutableBytes { raw in
            let context = try XCTUnwrap(CGContext(data: raw.baseAddress, width: width, height: height,
                bitsPerComponent: 8, bytesPerRow: width * 4, space: color, bitmapInfo: info))
            context.setBlendMode(.copy)
            context.interpolationQuality = .none
            context.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
        }
        XCTAssertEqual(actual, expected)
    }

    func testAlreadyCancelledTaskProducesNoOutput() async {
        let result = await Task.detached {
            withUnsafeCurrentTask { $0?.cancel() }
            return CaptureWebPLossless.encode(width: 1, height: 1, bgra: [11, 22, 33, 255])
        }.value
        XCTAssertNil(result)
    }

    private func hex(_ bytes: [UInt8]) -> String {
        let digits = Array("0123456789abcdef".utf8)
        return String(decoding: bytes.flatMap { [digits[Int($0 >> 4)], digits[Int($0 & 15)]] }, as: UTF8.self)
    }
}
