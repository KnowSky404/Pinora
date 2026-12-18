import Foundation
import XCTest
@testable import PinoraCaptureCore

final class AnnotationObjectRemovalTests: XCTestCase {
    func testExactIdentityRemovalUndoAndRedoWithoutRetargeting() throws {
        var document = try AnnotationDocument(width: 100, height: 100)
        let style = AnnotationDocument.Style(red: 10, green: 15, blue: 20, strokeWidth: 4)
        let geometry = AnnotationDocument.Geometry.line(from: .init(x: 1, y: 1), to: .init(x: 20, y: 20))
        let back = AnnotationDocument.Mark(geometry: geometry, style: style)
        let middle = AnnotationDocument.Mark(geometry: geometry, style: style)
        let front = AnnotationDocument.Mark(geometry: geometry, style: style)
        for mark in [back, middle, front] { try document.append(mark) }
        var session = AnnotationDraftSession(document: document)
        XCTAssertTrue(session.removeCommittedMark(id: middle.id))
        XCTAssertFalse(session.removeCommittedMark(id: middle.id))
        XCTAssertEqual(session.document.marks, [back, front])
        session.undo()
        XCTAssertEqual(session.document.marks, [back, middle, front])
        session.redo()
        XCTAssertEqual(session.document.marks, [back, front])
    }

    func testCannotRemoveWhileDrawing() throws {
        var document = try AnnotationDocument(width: 100, height: 100)
        let style = AnnotationDocument.Style(red: 10, green: 15, blue: 20, strokeWidth: 4)
        let mark = AnnotationDocument.Mark(geometry: .pencil([.init(x: 5, y: 6)]), style: style)
        try document.append(mark)
        var session = AnnotationDraftSession(document: document)
        let viewport = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 100, height: 100))
        XCTAssertTrue(session.begin(.pencil, style: style, at: .init(x: 6, y: 6), in: viewport))
        XCTAssertFalse(session.removeCommittedMark(id: mark.id))
        XCTAssertEqual(session.document.marks, [mark])
    }
}
