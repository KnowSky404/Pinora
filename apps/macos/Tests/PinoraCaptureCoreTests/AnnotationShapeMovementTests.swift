import XCTest
@testable import PinoraCaptureCore

final class AnnotationShapeMovementTests: XCTestCase {
    func testMovementPreservesIdentityStyleOrderAndIsUndoable() throws {
        typealias D = AnnotationDocument
        let style = D.Style(red: 44, green: 30, blue: 20, strokeWidth: 3, linePattern: .dashed)
        let shapes: [(D.Point, D.Point) -> D.Geometry] = [D.Geometry.rectangle, D.Geometry.ellipse, D.Geometry.line, D.Geometry.arrow]
        let directions: [(D.ShapeDirection, Double, Double)] = [(.left, -8, 0), (.right, 8, 0), (.up, 0, -8), (.down, 0, 8)]
        for make in shapes {
            for (direction, dx, dy) in directions {
                var doc = try D(width: 100, height: 100)
                let mark = D.Mark(geometry: make(.init(x: 20, y: 20), .init(x: 40, y: 40)), style: style)
                let step = D.Mark(geometry: .step(center: .init(x: 50, y: 50), value: 1), style: style)
                try doc.append(mark)
                try doc.append(step)
                XCTAssertTrue(try doc.moveShape(id: mark.id, direction: direction))
                let moved = D.Mark(id: mark.id, geometry: make(.init(x: 20 + dx, y: 20 + dy), .init(x: 40 + dx, y: 40 + dy)), style: style)
                XCTAssertEqual(doc.marks, [moved, step])
                doc.undo()
                XCTAssertEqual(doc.marks, [mark, step])
                XCTAssertFalse(try doc.moveShape(id: step.id, direction: direction))
                doc.redo()
                XCTAssertEqual(doc.marks, [moved, step])
            }
        }
    }

    func testOutOfBoundsIsNoOp() throws {
        var doc = try AnnotationDocument(width: 40, height: 40)
        let mark = AnnotationDocument.Mark(geometry: .line(from: .init(x: 2, y: 2), to: .init(x: 30, y: 30)),
                                           style: .init(red: 1, green: 2, blue: 3, strokeWidth: 4))
        try doc.append(mark)
        XCTAssertFalse(try doc.moveShape(id: mark.id, direction: .left))
        XCTAssertEqual(doc.marks, [mark])
        doc.undo()
        XCTAssertTrue(doc.marks.isEmpty)
    }
}
