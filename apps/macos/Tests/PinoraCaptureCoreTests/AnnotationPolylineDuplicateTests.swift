import Foundation
import XCTest
@testable import PinoraCaptureCore

final class AnnotationPolylineDuplicateTests: XCTestCase {
    private typealias D = AnnotationDocument
    private let style = D.Style(red: 10, green: 40, blue: 130, alpha: 178, strokeWidth: 5, linePattern: .dashed)

    func testMaximumPathCopiesAsOneIndependentFrontmostEdit() throws {
        let points = (0..<64).map { D.Point(x: Double($0) + 2.5, y: Double($0 % 3) + 10) }
        let path = D.Mark(geometry: .polyline(points), style: style)
        let later = D.Mark(geometry: .line(from: .init(x: 8, y: 8), to: .init(x: 20, y: 20)), style: style)
        var doc = try D(width: 100, height: 80)
        try doc.append(path)
        try doc.append(later)
        var session = AnnotationDraftSession(document: doc)
        XCTAssertTrue(session.duplicateCommittedShape(id: path.id))
        let copy = try XCTUnwrap(session.document.marks.last)
        XCTAssertFalse(doc.marks.contains { $0.id == copy.id })
        XCTAssertEqual(copy.style, style)
        XCTAssertEqual(copy.geometry, .polyline(points.map { .init(x: $0.x + 8, y: $0.y + 8) }))
        XCTAssertEqual(session.document.marks, [path, later, copy])
        session.undo()
        XCTAssertEqual(session.document.marks, doc.marks)
        session.redo()
        XCTAssertEqual(session.document.marks, [path, later, copy])
        XCTAssertTrue(session.moveCommittedShape(id: copy.id, direction: .right))
        XCTAssertEqual(Array(session.document.marks.prefix(2)), doc.marks)
    }

    func testInteriorExtremaControlTheWholeTranslation() throws {
        var doc = try D(width: 100, height: 80)
        let path = D.Mark(geometry: .polyline([.init(x: 20, y: 12), .init(x: 99.5, y: 76.25),
                                              .init(x: 3.75, y: 50), .init(x: 40, y: 20)]), style: style)
        try doc.append(path)
        XCTAssertTrue(try doc.duplicateShape(id: path.id))
        XCTAssertEqual(doc.marks.last?.geometry, .polyline([.init(x: 17, y: 15), .init(x: 96.5, y: 79.25),
                                                           .init(x: 0.75, y: 53), .init(x: 37, y: 23)]))
        let wide = D.Mark(geometry: .polyline([.init(x: 0, y: 10), .init(x: 100, y: 80)]), style: style)
        try doc.append(wide)
        XCTAssertTrue(try doc.duplicateShape(id: wide.id))
        XCTAssertEqual(doc.marks.last?.geometry, .polyline([.init(x: 0, y: 2), .init(x: 100, y: 72)]))
    }

    func testRejectedCopiesPreserveDraftAndRedo() throws {
        let blocked = D.Mark(geometry: .polyline([.init(x: 0, y: 0), .init(x: 100, y: 80)]), style: style)
        let path = D.Mark(geometry: .polyline([.init(x: 4, y: 8), .init(x: 24, y: 44)]), style: style)
        var doc = try D(width: 100, height: 80)
        try doc.append(blocked)
        try doc.append(path)
        var session = AnnotationDraftSession(document: doc)
        XCTAssertTrue(session.duplicateCommittedShape(id: path.id))
        let copied = session.document.marks
        session.undo()
        XCTAssertFalse(session.duplicateCommittedShape(id: blocked.id))
        XCTAssertFalse(session.duplicateCommittedShape(id: UUID()))
        let frame = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 100, height: 80))
        for x in [10.0, 30.0] {
            XCTAssertTrue(session.addPolylineVertex(style: style, at: .init(x: x, y: 20), in: frame))
        }
        let preview = try XCTUnwrap(session.preview)
        XCTAssertFalse(session.duplicateCommittedShape(id: path.id))
        XCTAssertEqual(session.preview?.geometry, preview.geometry)
        XCTAssertEqual(session.preview?.style, preview.style)
        XCTAssertEqual(session.document.marks, doc.marks)
        session.cancel()
        session.redo()
        XCTAssertEqual(session.document.marks, copied)
    }

    func testFullDocumentKeepsRedoAfterRejectedCopy() throws {
        var doc = try D(width: 100, height: 80)
        let path = D.Mark(geometry: .polyline([.init(x: 4, y: 8), .init(x: 24, y: 44)]), style: style)
        try doc.append(path)
        for _ in 1..<D.maximumMarks {
            try doc.append(.init(geometry: path.geometry, style: style))
        }
        var session = AnnotationDraftSession(document: doc)
        XCTAssertTrue(session.moveCommittedShape(id: path.id, direction: .down))
        let moved = session.document.marks
        session.undo()
        XCTAssertFalse(session.duplicateCommittedShape(id: path.id))
        XCTAssertEqual(session.document.marks, doc.marks)
        session.redo()
        XCTAssertEqual(session.document.marks, moved)
    }
}
