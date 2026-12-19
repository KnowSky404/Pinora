import CoreGraphics
import Foundation
import XCTest
@testable import PinoraCaptureCore

final class AnnotationTextRecolorTests: XCTestCase {
    private typealias D = AnnotationDocument
    private let old = D.Style(red: 255, green: 0, blue: 0, alpha: 128, strokeWidth: 4, linePattern: .dotted)
    private let ink = D.Style(red: 0, green: 0, blue: 255, strokeWidth: 16)
    private let geometry = D.Geometry.text(anchor: .init(x: 4.5, y: 6), plain: "  示例 👩‍💻  ")

    func testOnlySelectedOverlappingLabelChangesRGBInOneEdit() throws {
        var doc = try D(width: 240, height: 100)
        let selected = D.Mark(geometry: geometry, style: old)
        let top = D.Mark(geometry: geometry, style: old)
        try doc.append(selected)
        try doc.append(top)
        var session = AnnotationDraftSession(document: doc)
        XCTAssertTrue(session.recolorCommittedText(id: selected.id, color: ink))
        let expected = D.Mark(id: selected.id, geometry: geometry,
                              style: .init(red: 0, green: 0, blue: 255, alpha: 128, strokeWidth: 4, linePattern: .dotted))
        XCTAssertEqual(session.document.marks, [expected, top])
        session.undo()
        XCTAssertEqual(session.document.marks, [selected, top])
        session.redo()
        XCTAssertEqual(session.document.marks, [expected, top])
    }

    func testRejectedRecolorsKeepDraftAndRedo() throws {
        var doc = try D(width: 240, height: 100)
        let label = D.Mark(geometry: geometry, style: old)
        let line = D.Mark(geometry: .line(from: .init(x: 5, y: 5), to: .init(x: 10, y: 20)), style: old)
        try doc.append(label)
        try doc.append(line)
        XCTAssertTrue(try doc.recolorText(id: label.id, color: ink))
        let expected = doc.marks
        doc.undo()
        XCTAssertFalse(try doc.recolorVectorMark(id: label.id, red: 0, green: 0, blue: 255))
        var session = AnnotationDraftSession(document: doc)
        let sameRGB = D.Style(red: 255, green: 0, blue: 0, strokeWidth: 1)
        XCTAssertFalse(session.recolorCommittedText(id: label.id, color: sameRGB))
        XCTAssertFalse(session.recolorCommittedText(id: line.id, color: ink))
        XCTAssertFalse(session.recolorCommittedText(id: UUID(), color: ink))
        let viewport = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 240, height: 100))
        XCTAssertTrue(session.begin(.line, style: old, at: .init(x: 3, y: 3), in: viewport))
        XCTAssertFalse(session.recolorCommittedText(id: label.id, color: ink))
        XCTAssertTrue(session.isDrawing)
        XCTAssertEqual(session.document.marks, [label, line])
        session.cancel()
        session.redo()
        XCTAssertEqual(session.document.marks, expected)
    }

    func testRecoloredRasterMatchesDirectBlueLabelAcrossUndoAndRedo() throws {
        let space = try XCTUnwrap(CGColorSpace(name: CGColorSpace.sRGB))
        let bitmap = CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue
        let context = try XCTUnwrap(CGContext(data: nil, width: 120, height: 80, bitsPerComponent: 8,
                                              bytesPerRow: 480, space: space, bitmapInfo: bitmap))
        let source = try XCTUnwrap(context.makeImage())
        func pixels(_ doc: D) throws -> Data {
            let image = try AnnotationRenderer.flatten(doc, over: source)
            return try XCTUnwrap(image.dataProvider?.data) as Data
        }
        var doc = try D(width: 120, height: 80)
        let label = D.Mark(geometry: .text(anchor: .init(x: 8, y: 8), plain: "Hi"), style: old)
        try doc.append(label)
        let before = try pixels(doc)
        XCTAssertTrue(try doc.recolorText(id: label.id, color: ink))
        let after = try pixels(doc)

        // Glyph antialiasing can depend on the ink color. Render the target color directly.
        var reference = try D(width: 120, height: 80)
        let blue = D.Style(red: 0, green: 0, blue: 255, alpha: 128, strokeWidth: 4, linePattern: .dotted)
        try reference.append(D.Mark(geometry: .text(anchor: .init(x: 8, y: 8), plain: "Hi"), style: blue))
        let expected = try pixels(reference)
        XCTAssertNotEqual(before, after)
        XCTAssertEqual(after, expected)
        doc.undo()
        XCTAssertEqual(try pixels(doc), before)
        doc.redo()
        XCTAssertEqual(try pixels(doc), expected)
    }
}
