import CoreGraphics
import Foundation
import XCTest
@testable import PinoraCaptureCore

final class AnnotationTextResizeTests: XCTestCase {
    private typealias D = AnnotationDocument

    private func style(_ width: Double) -> D.Style {
        .init(red: 30, green: 65, blue: 170, alpha: 190, strokeWidth: width, linePattern: .dotted)
    }

    func testResizesOnlySelectedLabelAndRestoresItInOneUndo() throws {
        var doc = try D(width: 240, height: 120)
        let geometry = D.Geometry.text(anchor: .init(x: 10.5, y: 7), plain: "  示例 👩‍💻  ")
        let first = D.Mark(geometry: geometry, style: style(1))
        let top = D.Mark(geometry: geometry, style: style(1))
        try doc.append(first)
        try doc.append(top)
        XCTAssertTrue(try doc.resizeText(id: first.id, strokeWidth: 16))
        let resized = D.Mark(id: first.id, geometry: geometry, style: style(16))
        XCTAssertEqual(doc.marks, [resized, top])
        doc.undo()
        XCTAssertEqual(doc.marks, [first, top])
        doc.redo()
        XCTAssertEqual(doc.marks, [resized, top])
        XCTAssertTrue(try doc.resizeText(id: first.id, strokeWidth: 1))
        XCTAssertEqual(doc.marks, [first, top])
    }

    func testRejectedSizesStaleSelectionAndActiveDrawingPreserveRedo() throws {
        var doc = try D(width: 120, height: 80)
        let label = D.Mark(geometry: .text(anchor: .init(x: 4, y: 4), plain: "Label"), style: style(4))
        let step = D.Mark(geometry: .step(center: .init(x: 70, y: 40), value: 1), style: style(4))
        try doc.append(label)
        try doc.append(step)
        XCTAssertTrue(try doc.resizeText(id: label.id, strokeWidth: 8))
        let expected = doc.marks
        doc.undo()
        var session = AnnotationDraftSession(document: doc)
        for width in [0, 4, 17] {
            XCTAssertFalse(session.resizeCommittedText(id: label.id, strokeWidth: width))
        }
        XCTAssertFalse(session.resizeCommittedText(id: UUID(), strokeWidth: 8))
        XCTAssertFalse(session.resizeCommittedText(id: step.id, strokeWidth: 8))
        let viewport = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 120, height: 80))
        XCTAssertTrue(session.begin(.line, style: style(4), at: .init(x: 3, y: 3), in: viewport))
        XCTAssertFalse(session.resizeCommittedText(id: label.id, strokeWidth: 8))
        XCTAssertTrue(session.isDrawing)
        XCTAssertEqual(session.document.marks, [label, step])
        session.cancel()
        session.redo()
        XCTAssertEqual(session.document.marks, expected)
    }

    func testLargerLabelCoversMorePixelsAndUndoRestoresRaster() throws {
        let space = try XCTUnwrap(CGColorSpace(name: CGColorSpace.sRGB))
        let bitmap = CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue
        let context = try XCTUnwrap(CGContext(data: nil, width: 200, height: 120, bitsPerComponent: 8,
                                              bytesPerRow: 800, space: space, bitmapInfo: bitmap))
        let source = try XCTUnwrap(context.makeImage())
        func raster(_ doc: D) throws -> Data {
            let image = try AnnotationRenderer.flatten(doc, over: source)
            return try XCTUnwrap(image.dataProvider?.data) as Data
        }
        func covered(_ pixels: Data) -> Int {
            stride(from: 3, to: pixels.count, by: 4).filter { pixels[$0] > 0 }.count
        }
        var doc = try D(width: 200, height: 120)
        let label = D.Mark(geometry: .text(anchor: .init(x: 8, y: 8), plain: "Hi"), style: style(1))
        try doc.append(label)
        let small = try raster(doc)
        XCTAssertGreaterThan(covered(small), 0)
        XCTAssertTrue(try doc.resizeText(id: label.id, strokeWidth: 16))
        XCTAssertGreaterThan(covered(try raster(doc)), covered(small))
        doc.undo()
        XCTAssertEqual(try raster(doc), small)
    }
}
