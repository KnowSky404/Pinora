import XCTest
@testable import PinoraCaptureCore

final class AnnotationTextMovementTests: XCTestCase {
    private typealias D = AnnotationDocument
    private let style = D.Style(red: 15, green: 45, blue: 75, alpha: 173, strokeWidth: 6)
    private let text = "  位置 👩‍💻  "

    func testMovingTextPreservesIdentityLayerAndStyleAcrossUndoRedo() throws {
        let directions: [(D.ShapeDirection, Double, Double)] = [
            (.left, 0, 8), (.right, 16, 8), (.up, 8, 0), (.down, 8, 16)
        ]
        let label = D.Mark(geometry: .text(anchor: .init(x: 8, y: 8), plain: text), style: style)
        let other = D.Mark(geometry: .step(center: .init(x: 40, y: 40), value: 1), style: style)
        for (direction, x, y) in directions {
            var doc = try D(width: 120, height: 80)
            try doc.append(label)
            try doc.append(other)
            XCTAssertTrue(try doc.moveShape(id: label.id, direction: direction))
            let moved = D.Mark(id: label.id, geometry: .text(anchor: .init(x: x, y: y), plain: text), style: style)
            XCTAssertEqual(doc.marks, [moved, other])
            doc.undo()
            XCTAssertEqual(doc.marks, [label, other])
            doc.redo()
            XCTAssertEqual(doc.marks, [moved, other])
        }
    }

    func testOutOfBoundsMovesKeepRedo() throws {
        var doc = try D(width: 15, height: 15)
        let label = D.Mark(geometry: .text(anchor: .init(x: 7, y: 7), plain: text), style: style)
        try doc.append(label)
        XCTAssertTrue(try doc.editText(expected: label, plain: "Next"))
        let edited = doc.marks
        doc.undo()
        var session = AnnotationDraftSession(document: doc)
        for direction in [D.ShapeDirection.left, .right, .up, .down] {
            XCTAssertFalse(session.moveCommittedShape(id: label.id, direction: direction))
        }
        XCTAssertEqual(session.document.marks, [label])
        session.redo()
        XCTAssertEqual(session.document.marks, edited)
    }

    func testDraftBlocksMovementUntilCancelled() throws {
        var doc = try D(width: 100, height: 80)
        let label = D.Mark(geometry: .text(anchor: .init(x: 20.5, y: 12), plain: text), style: style)
        try doc.append(label)
        var session = AnnotationDraftSession(document: doc)
        let viewport = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 50, height: 40))
        XCTAssertTrue(session.begin(.line, style: style, at: .init(x: 5, y: 5), in: viewport))
        XCTAssertFalse(session.moveCommittedShape(id: label.id, direction: .right))
        XCTAssertTrue(session.isDrawing)
        XCTAssertEqual(session.document.marks, [label])
        session.cancel()
        XCTAssertTrue(session.moveCommittedShape(id: label.id, direction: .right))
        XCTAssertEqual(session.document.marks.first?.geometry, .text(anchor: .init(x: 28.5, y: 12), plain: text))
    }
}
