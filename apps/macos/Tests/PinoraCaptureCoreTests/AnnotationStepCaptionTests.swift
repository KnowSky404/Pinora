import CoreGraphics
import Foundation
import XCTest
@testable import PinoraCaptureCore

final class AnnotationStepCaptionTests: XCTestCase {
    func testCaptionPreservesNumberSeriesAnchorStyleAndUndo() throws {
        typealias D = AnnotationDocument
        let ink = D.Style(red: 4, green: 128, blue: 22, strokeWidth: 5)
        let center = D.Point(x: 30, y: 30)
        let original = D.Mark(geometry: .step(center: center, value: 1, series: .b), style: ink)
        let later = D.Mark(geometry: .step(center: center, value: 2, series: .b), style: ink)
        var doc = try D(width: 100, height: 80)
        try doc.append(original)
        try doc.append(later)
        XCTAssertTrue(try doc.editStepCaption(expected: original, plain: "  下一步 👩‍💻  "))
        let updated = D.Mark(id: original.id, geometry: .step(center: center, value: 1, series: .b,
                                                            caption: "  下一步 👩‍💻  "), style: ink)
        XCTAssertEqual(doc.marks, [updated, later])
        XCTAssertEqual(doc.nextStepValue(in: .b), 3)
        XCTAssertFalse(try doc.editStepCaption(expected: original, plain: "Stale"))
        XCTAssertFalse(try doc.editStepCaption(expected: updated, plain: "bad\nstep"))
        XCTAssertFalse(try doc.editStepCaption(expected: updated, plain: String(repeating: "a", count: 49)))
        XCTAssertTrue(try doc.editStepCaption(expected: updated, plain: ""))
        XCTAssertEqual(doc.marks, [original, later])
        doc.undo()
        XCTAssertEqual(doc.marks, [updated, later])
        doc.undo()
        XCTAssertEqual(doc.marks, [original, later])
    }

    func testCaptionAddsActualPixelsToTheRightWithoutChangingMarkerPixels() throws {
        typealias D = AnnotationDocument
        let width = 160, height = 80
        let ink = D.Style(red: 48, green: 120, blue: 18, strokeWidth: 4)
        let center = D.Point(x: 30, y: 40)
        let space = try XCTUnwrap(CGColorSpace(name: CGColorSpace.sRGB))
        let bitmap = CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue
        let context = try XCTUnwrap(CGContext(data: nil, width: width, height: height,
            bitsPerComponent: 8, bytesPerRow: width * 4, space: space, bitmapInfo: bitmap))
        let source = try XCTUnwrap(context.makeImage())
        func raster(_ caption: String) throws -> Data {
            var doc = try D(width: width, height: height)
            try doc.append(.init(geometry: .step(center: center, value: 1, caption: caption), style: ink))
            let image = try AnnotationRenderer.flatten(doc, over: source)
            return try XCTUnwrap(image.dataProvider?.data) as Data
        }
        let original = try raster("")
        let captioned = try raster("Ready")
        for row in 0..<height {
            let left = (row * width * 4)..<((row * width + 30) * 4)
            XCTAssertEqual(original[left], captioned[left])
        }
        let laterColumn = 65
        XCTAssertTrue((0..<height).contains { y in
            (laterColumn..<width).contains { x in captioned[(y * width + x) * 4 + 3] > original[(y * width + x) * 4 + 3] }
        })
    }
}
