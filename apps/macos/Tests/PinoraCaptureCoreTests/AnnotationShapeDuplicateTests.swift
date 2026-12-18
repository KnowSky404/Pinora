import XCTest
@testable import PinoraCaptureCore

final class AnnotationShapeDuplicateTests: XCTestCase {
    func testOffsetCopyPreservesStyleAndUndoIsAtomic() throws {
        var doc = try AnnotationDocument(width: 100, height: 100)
        let style = AnnotationDocument.Style(red: 1, green: 2, blue: 3, strokeWidth: 4, linePattern: .dashed)
        typealias G = AnnotationDocument.Geometry
        let shapes: [(AnnotationDocument.Point, AnnotationDocument.Point) -> G] = [G.rectangle, G.ellipse, G.line, G.arrow]
        for make in shapes {
            let original = AnnotationDocument.Mark(geometry: make(.init(x: 20, y: 25), .init(x: 100, y: 100)), style: style)
            try doc.append(original)
            let before = doc.marks
            XCTAssertTrue(try doc.duplicateShape(id: original.id))
            let copy = try XCTUnwrap(doc.marks.last)
            XCTAssertNotEqual(copy.id, original.id)
            XCTAssertEqual(copy.style, style)
            XCTAssertEqual(copy.geometry, make(.init(x: 12, y: 17), .init(x: 92, y: 92)))
            doc.undo()
            XCTAssertEqual(doc.marks, before)
            doc.redo()
            XCTAssertEqual(doc.marks.last, copy)
        }
    }

    func testFullCanvasAndUnsupportedMarkStayUnchanged() throws {
        var doc = try AnnotationDocument(width: 100, height: 100)
        let style = AnnotationDocument.Style(red: 1, green: 2, blue: 3, strokeWidth: 4)
        let edge = AnnotationDocument.Mark(geometry: .rectangle(from: .init(x: 0, y: 0), to: .init(x: 100, y: 100)), style: style)
        let step = AnnotationDocument.Mark(geometry: .step(center: .init(x: 7, y: 7), value: 1), style: style)
        try doc.append(edge)
        try doc.append(step)
        XCTAssertFalse(try doc.duplicateShape(id: edge.id))
        XCTAssertFalse(try doc.duplicateShape(id: step.id))
        XCTAssertEqual(doc.marks, [edge, step])
    }
}
