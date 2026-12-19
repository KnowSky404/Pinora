import XCTest
@testable import PinoraCaptureCore

final class AnnotationRenderExtentTests: XCTestCase {
    func testRejectsMismatchesAndInvalidExtentsBeforeAllocation() {
        XCTAssertNil(AnnotationRenderExtent(width: 80, height: 40, sourceWidth: 79, sourceHeight: 40))
        XCTAssertNil(AnnotationRenderExtent(width: 80, height: 40, sourceWidth: 80, sourceHeight: 39))
        XCTAssertNil(AnnotationRenderExtent(width: 0, height: 40, sourceWidth: 0, sourceHeight: 40))
        XCTAssertNil(AnnotationRenderExtent(width: 1, height: -1, sourceWidth: 1, sourceHeight: -1))
        XCTAssertNil(AnnotationRenderExtent(width: Int.max, height: Int.max, sourceWidth: Int.max, sourceHeight: Int.max))
    }

    func testPixelBudgetAtBoundaryIncludesAValidRowStride() {
        XCTAssertEqual(
            AnnotationRenderExtent(width: 8_000, height: 6_000, sourceWidth: 8_000, sourceHeight: 6_000)?.rowBytes,
            32_000
        )
        XCTAssertNil(AnnotationRenderExtent(width: 8_001, height: 6_000, sourceWidth: 8_001, sourceHeight: 6_000))
        XCTAssertNil(AnnotationRenderExtent(width: 48_000_001, height: 1, sourceWidth: 48_000_001, sourceHeight: 1))
    }
}

#if canImport(CoreGraphics)
import CoreGraphics
import Foundation

final class AnnotationRendererTests: XCTestCase {
    private let red = AnnotationDocument.Style(red: 255, green: 0, blue: 0, strokeWidth: 4)
    private let translucentBlue = AnnotationDocument.Style(red: 0, green: 0, blue: 255, alpha: 128, strokeWidth: 4)
    private let green = AnnotationDocument.Style(red: 0, green: 255, blue: 0, strokeWidth: 4)

    func testEmptyDocumentReturnsOriginalAndRejectsMismatchedSource() throws {
        let source = try makeSource()
        let empty = try AnnotationDocument(width: 16, height: 16)
        XCTAssertTrue(try AnnotationRenderer.flatten(empty, over: source) === source)
        let smaller = try AnnotationDocument(width: 15, height: 16)
        XCTAssertThrowsError(try AnnotationRenderer.flatten(smaller, over: source)) {
            XCTAssertEqual($0 as? AnnotationRenderer.RenderError, .invalidExtent)
        }
    }

    func testLayeredLinesRespectTopLeftCoordinatesAndSourceAlpha() throws {
        let source = try makeSource()
        var document = try AnnotationDocument(width: 16, height: 16)
        let line: AnnotationDocument.Geometry = .line(from: .init(x: 1, y: 4), to: .init(x: 14, y: 4))
        try document.append(.init(geometry: line, style: red))
        try document.append(.init(geometry: line, style: translucentBlue))
        let output = try AnnotationRenderer.flatten(document, over: source)
        XCTAssertEqual(output.width, 16)
        XCTAssertEqual(output.height, 16)
        let layered = try pixel(output, x: 8, y: 4)
        XCTAssertLessThanOrEqual(abs(Int(layered[0]) - 127), 2)
        XCTAssertEqual(layered[1], 0)
        XCTAssertLessThanOrEqual(abs(Int(layered[2]) - 128), 2)
        XCTAssertEqual(layered[3], 255)
        XCTAssertEqual(try pixel(output, x: 8, y: 12), [0, 0, 0, 0])
        XCTAssertEqual(try pixel(output, x: 0, y: 0), [0, 255, 0, 255])
        XCTAssertEqual(try pixel(source, x: 8, y: 4), [0, 0, 0, 0])
    }

    func testReversedRectangleAndPencilTapAreClipped() throws {
        let source = try makeSource()
        var document = try AnnotationDocument(width: 16, height: 16)
        try document.append(.init(geometry: .rectangle(from: .init(x: 16, y: 13), to: .init(x: 6, y: 7)), style: red))
        try document.append(.init(geometry: .pencil([.init(x: 0, y: 16), .init(x: 0, y: 16)]), style: green))
        let output = try AnnotationRenderer.flatten(document, over: source)
        XCTAssertEqual(try pixel(output, x: 10, y: 7), [255, 0, 0, 255])
        XCTAssertEqual(try pixel(output, x: 10, y: 10), [0, 0, 0, 0])
        XCTAssertEqual(try pixel(output, x: 0, y: 15), [0, 255, 0, 255])
        XCTAssertEqual(try pixel(output, x: 2, y: 14), [0, 0, 0, 0])
    }

    func testHighlighterUsesWholeMarkOpacityAndCompoundsDistinctMarks() throws {
        let source = try makeSource()
        let ink = AnnotationDocument.Style(red: 255, green: 225, blue: 0, strokeWidth: 1)
        var document = try AnnotationDocument(width: 16, height: 16)
        let stroke: AnnotationDocument.Geometry = .highlight([
            .init(x: 2, y: 8), .init(x: 14, y: 8), .init(x: 2, y: 8)
        ])
        try document.append(.init(geometry: stroke, style: ink))
        let first = try AnnotationRenderer.flatten(document, over: source)
        XCTAssertLessThanOrEqual(abs(Int(try pixel(first, x: 8, y: 8)[3]) - 102), 2)
        XCTAssertEqual(try pixel(first, x: 8, y: 14), [0, 0, 0, 0])
        try document.append(.init(geometry: stroke, style: ink))
        try document.append(.init(geometry: .highlight([.init(x: 0, y: 0)]), style: ink))
        let second = try AnnotationRenderer.flatten(document, over: source)
        XCTAssertLessThanOrEqual(abs(Int(try pixel(second, x: 8, y: 8)[3]) - 163), 2)
        XCTAssertEqual(try pixel(second, x: 0, y: 0)[3], 255)
        XCTAssertEqual(try pixel(source, x: 8, y: 8), [0, 0, 0, 0])
    }

    func testTextSizeUsesCapturedStrokeWidthAndChangesRasterFootprint() throws {
        XCTAssertEqual(AnnotationLabel.pointSize(strokeWidth: 1), 16)
        XCTAssertEqual(AnnotationLabel.pointSize(strokeWidth: 16), 76)
        let width = 128, height = 128
        let color = try XCTUnwrap(CGColorSpace(name: CGColorSpace.sRGB))
        let context = try XCTUnwrap(CGContext(data: nil, width: width, height: height,
            bitsPerComponent: 8, bytesPerRow: width * 4, space: color, bitmapInfo: bitmap))
        let source = try XCTUnwrap(context.makeImage())
        func inkPixels(strokeWidth: Double) throws -> Int {
            var doc = try AnnotationDocument(width: width, height: height)
            try doc.append(.init(geometry: .text(anchor: .init(x: 5, y: 5), plain: "Hi"),
                                 style: .init(red: 0, green: 0, blue: 0, strokeWidth: strokeWidth)))
            let output = try AnnotationRenderer.flatten(doc, over: source)
            let bytes = try XCTUnwrap(output.dataProvider?.data) as Data
            return stride(from: 3, to: bytes.count, by: 4).reduce(0) { $0 + (bytes[$1] > 0 ? 1 : 0) }
        }
        let small = try inkPixels(strokeWidth: 1)
        XCTAssertGreaterThan(small, 0)
        XCTAssertGreaterThan(try inkPixels(strokeWidth: 16), small * 4)
    }

    private var bitmap: UInt32 {
        CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue
    }

    private func makeSource() throws -> CGImage {
        var bytes = [UInt8](repeating: 0, count: 16 * 16 * 4)
        bytes[1] = 255
        bytes[3] = 255
        let provider = try XCTUnwrap(CGDataProvider(data: Data(bytes) as CFData))
        let colorSpace = try XCTUnwrap(CGColorSpace(name: CGColorSpace.sRGB))
        return try XCTUnwrap(CGImage(width: 16, height: 16, bitsPerComponent: 8, bitsPerPixel: 32,
                                    bytesPerRow: 64, space: colorSpace,
                                    bitmapInfo: CGBitmapInfo(rawValue: bitmap), provider: provider,
                                    decode: nil, shouldInterpolate: false, intent: .defaultIntent))
    }

    private func pixel(_ image: CGImage, x: Int, y: Int) throws -> [UInt8] {
        let cropped = try XCTUnwrap(image.cropping(to: CGRect(x: x, y: y, width: 1, height: 1)))
        let colorSpace = try XCTUnwrap(CGColorSpace(name: CGColorSpace.sRGB))
        var bytes = [UInt8](repeating: 0, count: 4)
        return try bytes.withUnsafeMutableBytes { rgba in
            let context = try XCTUnwrap(CGContext(data: rgba.baseAddress, width: 1, height: 1, bitsPerComponent: 8,
                                                bytesPerRow: 4, space: colorSpace, bitmapInfo: bitmap))
            context.setBlendMode(.copy)
            context.draw(cropped, in: CGRect(x: 0, y: 0, width: 1, height: 1))
            return Array(rgba)
        }
    }
}
#endif
