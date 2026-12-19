import Foundation
import XCTest
@testable import PinoraCaptureCore

final class AnnotationPolylineMovementTests: XCTestCase {
    private typealias D = AnnotationDocument
    private let style = D.Style(red: 18, green: 60, blue: 175, alpha: 190, strokeWidth: 5, linePattern: .dashed)

    func testEachDirectionMovesOnlySelectedPathAndAllowsExactEdges() throws {
        let points: [D.Point] = [.init(x: 8, y: 8), .init(x: 32.5, y: 24.25), .init(x: 92, y: 72)]
        let selected = D.Mark(geometry: .polyline(points), style: style)
        let top = D.Mark(geometry: .polyline(points), style: style)
        var doc = try D(width: 100, height: 80)
        try doc.append(selected)
        try doc.append(top)
        let moves: [(D.ShapeDirection, Double, Double)] = [(.left, -8, 0), (.right, 8, 0), (.up, 0, -8), (.down, 0, 8)]
        for (direction, dx, dy) in moves {
            var session = AnnotationDraftSession(document: doc)
            XCTAssertTrue(session.moveCommittedShape(id: selected.id, direction: direction))
            let shifted = points.map { D.Point(x: $0.x + dx, y: $0.y + dy) }
            let moved = D.Mark(id: selected.id, geometry: .polyline(shifted), style: style)
            XCTAssertEqual(session.document.marks, [moved, top])
            session.undo()
            XCTAssertEqual(session.document.marks, [selected, top])
            session.redo()
            XCTAssertEqual(session.document.marks, [moved, top])
        }
    }

    func testInteriorVertexBlocksWholeMoveAndRejectedActionsPreserveDraftAndRedo() throws {
        let path = D.Mark(geometry: .polyline([.init(x: 20, y: 30), .init(x: 7.5, y: 12),
                                                .init(x: 60, y: 40)]), style: style)
        var doc = try D(width: 100, height: 80)
        try doc.append(path)
        var session = AnnotationDraftSession(document: doc)
        XCTAssertTrue(session.moveCommittedShape(id: path.id, direction: .right))
        let moved = session.document.marks
        session.undo()
        XCTAssertFalse(session.moveCommittedShape(id: path.id, direction: .left))
        XCTAssertFalse(session.moveCommittedShape(id: UUID(), direction: .right))
        let frame = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 100, height: 80))
        for x in [10.0, 30.0] {
            XCTAssertTrue(session.addPolylineVertex(style: style, at: .init(x: x, y: 20), in: frame))
        }
        let preview = try XCTUnwrap(session.preview)
        XCTAssertFalse(session.moveCommittedShape(id: path.id, direction: .right))
        let retained = try XCTUnwrap(session.preview)
        XCTAssertEqual(retained.geometry, preview.geometry)
        XCTAssertEqual(retained.style, preview.style)
        XCTAssertEqual(session.document.marks, [path])
        session.cancel()
        session.redo()
        XCTAssertEqual(session.document.marks, moved)
    }
}
