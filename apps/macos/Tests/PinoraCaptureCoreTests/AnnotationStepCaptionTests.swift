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

    func testCaptionUsesAvailableSideWithoutCoveringMarker() throws {
        for (width, x, left) in [(320, 300, true), (320, 20, false), (96, 76, true), (96, 20, false)] {
            let columns = try changedColumns(width: width, x: x, caption: "Continue to next step")
            XCTAssertFalse(columns.isEmpty, "width \(width), x \(x)")
            XCTAssertTrue(columns.allSatisfy { left ? $0 < x - 16 : $0 > x + 16 })
        }
    }

    func testRightRemainsPreferredWhenBothSidesFit() throws {
        let columns = try changedColumns(width: 320, x: 200, caption: "Ready")
        XCTAssertFalse(columns.isEmpty)
        XCTAssertTrue(columns.allSatisfy { $0 > 216 })
    }

    func testNoCaptionSpaceLeavesMarkerIntact() throws {
        XCTAssertTrue(try changedColumns(width: 32, x: 16, caption: "Ready").isEmpty)
    }

    func testPartialPreviewMatchesExportPlacement() throws {
        let exported = try changedColumns(width: 320, x: 200, caption: "Ready")
        let preview = try changedColumns(width: 320, x: 200, caption: "Ready", previewWidth: 245)
        XCTAssertFalse(preview.isEmpty)
        XCTAssertEqual(preview, exported.filter { $0 < 245 })
    }

    private func changedColumns(width: Int, x: Int, caption: String, previewWidth: Int? = nil) throws -> [Int] {
        typealias D = AnnotationDocument
        let height = 80
        let ink = D.Style(red: 48, green: 120, blue: 18, strokeWidth: 4)
        let center = D.Point(x: Double(x), y: 40)
        let space = try XCTUnwrap(CGColorSpace(name: CGColorSpace.sRGB))
        let bitmap = CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue
        let context = try XCTUnwrap(CGContext(data: nil, width: width, height: height,
            bitsPerComponent: 8, bytesPerRow: width * 4, space: space, bitmapInfo: bitmap))
        let source = try XCTUnwrap(context.makeImage())
        func raster(_ caption: String) throws -> Data {
            var doc = try D(width: width, height: height)
            try doc.append(.init(geometry: .step(center: center, value: 1, caption: caption), style: ink))
            let image: CGImage
            if let previewWidth {
                context.saveGState()
                defer { context.restoreGState() }
                context.clear(CGRect(x: 0, y: 0, width: width, height: height))
                context.translateBy(x: 0, y: CGFloat(height))
                context.scaleBy(x: 1, y: -1)
                context.clip(to: CGRect(x: 0, y: 0, width: previewWidth, height: height))
                AnnotationRenderer.drawMarks(doc.marks, imageSize: CGSize(width: width, height: height), in: context)
                image = try XCTUnwrap(context.makeImage())
            } else {
                image = try AnnotationRenderer.flatten(doc, over: source)
            }
            return try XCTUnwrap(image.dataProvider?.data) as Data
        }
        let original = try raster("")
        let captioned = try raster(caption)
        return (0..<width).filter { column in
            (0..<height).contains { row in
                let offset = (row * width + column) * 4
                let pixel = offset..<(offset + 4)
                return original[pixel] != captioned[pixel]
            }
        }
    }
}
