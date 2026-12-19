import XCTest
@testable import PinoraCaptureCore

final class AnnotationStepMovementTests: XCTestCase {
    private typealias D = AnnotationDocument
    private let style = D.Style(red: 30, green: 80, blue: 90, alpha: 190, strokeWidth: 4)
    private let caption = "  下一步 👩‍💻  "

    func testMovingStepPreservesSeriesCaptionLayerAndHistory() throws {
        let first = D.Mark(geometry: .step(center: .init(x: 40, y: 40), value: 1, series: .a,
                                           caption: caption), style: style)
        let top = D.Mark(geometry: .step(center: .init(x: 48, y: 40), value: 2, series: .a), style: style)
        let moves: [(D.ShapeDirection, Double, Double)] = [
            (.left, 32, 40), (.right, 48, 40), (.up, 40, 32), (.down, 40, 48)
        ]
        for (direction, x, y) in moves {
            var doc = try D(width: 120, height: 100)
            try doc.append(first)
            try doc.append(top)
            XCTAssertTrue(try doc.moveShape(id: first.id, direction: direction))
            let moved = D.Mark(id: first.id, geometry: .step(center: .init(x: x, y: y), value: 1,
                                                             series: .a, caption: caption), style: style)
            XCTAssertEqual(doc.marks, [moved, top])
            XCTAssertEqual(doc.nextStepValue(in: .a), 3)
            XCTAssertEqual(doc.nextStepValue(in: .b), 1)
            doc.undo()
            XCTAssertEqual(doc.marks, [first, top])
            doc.redo()
            XCTAssertEqual(doc.marks, [moved, top])
        }
    }

    func testMovingCopyToZeroDoesNotRenumberOrMoveOriginal() throws {
        var doc = try D(width: 32, height: 32)
        let original = D.Mark(geometry: .step(center: .init(x: 20, y: 20), value: 998, series: .b), style: style)
        try doc.append(original)
        XCTAssertTrue(try doc.duplicateStep(id: original.id))
        let copy = try XCTUnwrap(doc.marks.last)
        XCTAssertNil(doc.nextStepValue(in: .b))
        var session = AnnotationDraftSession(document: doc)
        let viewport = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 32, height: 32))
        XCTAssertTrue(session.begin(.line, style: style, at: .init(x: 2, y: 2), in: viewport))
        XCTAssertFalse(session.moveCommittedShape(id: copy.id, direction: .left))
        XCTAssertTrue(session.isDrawing)
        XCTAssertEqual(session.document.marks, [original, copy])
        session.cancel()
        XCTAssertTrue(session.moveCommittedShape(id: copy.id, direction: .left))
        XCTAssertTrue(session.moveCommittedShape(id: copy.id, direction: .up))
        let moved = D.Mark(id: copy.id, geometry: .step(center: .init(x: 0, y: 0), value: 999, series: .b),
                           style: style)
        XCTAssertEqual(session.document.marks, [original, moved])
        XCTAssertNil(session.document.nextStepValue(in: .b))
    }

    func testInvalidCentersPreserveRedo() throws {
        var doc = try D(width: 15, height: 15)
        let step = D.Mark(geometry: .step(center: .init(x: 7, y: 7), value: 1), style: style)
        try doc.append(step)
        XCTAssertTrue(try doc.editStepCaption(expected: step, plain: caption))
        let edited = doc.marks
        doc.undo()
        for direction in [D.ShapeDirection.left, .right, .up, .down] {
            XCTAssertFalse(try doc.moveShape(id: step.id, direction: direction))
        }
        XCTAssertEqual(doc.marks, [step])
        doc.redo()
        XCTAssertEqual(doc.marks, edited)
    }
}
