import XCTest
@testable import PinoraCaptureCore

final class OpaquePixelMaskTests: XCTestCase {
    func testReversedFractionalClampedMaskPreservesSourceAndPadding() throws {
        let source = Array(UInt8(1)...UInt8(28))
        let masked = try OpaquePixelMask.replacing(
            source, width: 3, height: 2, bytesPerRow: 14,
            from: .init(x: 1.1, y: 0.9), to: .init(x: -2, y: 0.1)
        )
        XCTAssertEqual(masked, [0, 0, 0, 255, 0, 0, 0, 255] + Array(source.dropFirst(8)))
        XCTAssertEqual(source, Array(UInt8(1)...UInt8(28)))

        let overlap = try OpaquePixelMask.replacing(
            masked, width: 3, height: 2, bytesPerRow: 14,
            from: .init(x: 1, y: 0), to: .init(x: 2, y: 2)
        )
        var expected = masked
        expected.replaceSubrange(18..<22, with: [0, 0, 0, 255])
        XCTAssertEqual(overlap, expected)
    }

    func testRejectsInvalidOrEmptyInputsWithoutFallback() throws {
        let source: [UInt8] = [7, 14, 21, 28]
        let start = AnnotationDocument.Point(x: 0, y: 0)
        for end in [
            AnnotationDocument.Point(x: .nan, y: 1),
            .init(x: 0, y: 1), .init(x: -.infinity, y: 1), .init(x: -1, y: 1)
        ] {
            XCTAssertThrowsError(try OpaquePixelMask.replacing(
                source, width: 1, height: 1, bytesPerRow: 4, from: start, to: end
            )) { XCTAssertEqual($0 as? OpaquePixelMask.MaskError, .emptyMask) }
        }
        for (width, stride) in [(Int.max, 4), (1, 3), (1, Int.max), (1, 8)] {
            XCTAssertThrowsError(try OpaquePixelMask.replacing(
                source, width: width, height: 1, bytesPerRow: stride, from: start, to: .init(x: 1, y: 1)
            )) { XCTAssertEqual($0 as? OpaquePixelMask.MaskError, .invalidRaster) }
        }
    }
}
