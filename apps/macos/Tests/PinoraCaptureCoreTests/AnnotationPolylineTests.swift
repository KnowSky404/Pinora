import XCTest
@testable import PinoraCaptureCore

final class AnnotationPolylineTests: XCTestCase {
    private let style = AnnotationDocument.Style(red: 10, green: 20, blue: 30, strokeWidth: 3, linePattern: .dashed)

    func testPreviewAndCommittedPathMatchAndUndoOnce() throws {
        let frame = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 20, y: 30, width: 50, height: 50))
        var session = AnnotationDraftSession(document: try AnnotationDocument(width: 100, height: 100))
        for (x, y) in [(25.0, 35.0), (30, 50), (60, 40)] {
            XCTAssertTrue(session.addPolylineVertex(style: style, at: .init(x: x, y: y), in: frame))
        }
        let preview = try XCTUnwrap(session.preview)
        XCTAssertTrue(session.document.marks.isEmpty)
        XCTAssertFalse(try session.finish(at: .init(x: 50, y: 50), in: frame))
        XCTAssertTrue(try session.finishPolyline(in: frame))
        XCTAssertEqual(session.document.marks.first?.geometry, preview.geometry)
        XCTAssertEqual(session.document.marks.first?.style, style)
        session.undo()
        XCTAssertTrue(session.document.marks.isEmpty)
        session.redo()
        XCTAssertEqual(session.document.marks.count, 1)
    }

    func testBoundedDraftCancellationAndStaleViewportNeverCommit() throws {
        let frame = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 100, height: 100))
        let changed = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 90, height: 100))
        var session = AnnotationDraftSession(document: try AnnotationDocument(width: 100, height: 100))
        XCTAssertFalse(session.addPolylineVertex(style: style, at: .init(x: -1, y: 0), in: frame))
        for x in 0..<64 {
            XCTAssertTrue(session.addPolylineVertex(style: style, at: .init(x: Double(x), y: 10), in: frame))
        }
        XCTAssertFalse(session.addPolylineVertex(style: style, at: .init(x: 65, y: 10), in: frame))
        XCTAssertFalse(try session.finishPolyline(in: changed))
        XCTAssertFalse(session.isDrawing)
        XCTAssertTrue(session.addPolylineVertex(style: style, at: .init(x: 10, y: 11), in: frame))
        XCTAssertFalse(session.addPolylineVertex(style: style, at: .init(x: 10, y: 11), in: frame))
        XCTAssertFalse(try session.finishPolyline(in: frame))
        session.cancel()
        XCTAssertFalse(session.isDrawing)
        XCTAssertFalse(session.document.canUndo)
    }

    func testExplicitFinishRequiresTwoDistinctCommittedVerticesAndCannotRepeat() throws {
        let viewport = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 100, height: 100))
        var session = AnnotationDraftSession(document: try AnnotationDocument(width: 100, height: 100))
        let first = AnnotationDocument.Point(x: 25, y: 25)
        let last = AnnotationDocument.Point(x: 50, y: 50)
        XCTAssertTrue(session.addPolylineVertex(style: style, at: first, in: viewport))
        XCTAssertFalse(session.addPolylineVertex(style: style, at: first, in: viewport))
        XCTAssertFalse(session.canFinishPolyline)
        XCTAssertFalse(try session.finishPolyline(in: viewport))
        XCTAssertTrue(session.document.marks.isEmpty)
        XCTAssertTrue(session.addPolylineVertex(style: style, at: last, in: viewport))
        XCTAssertFalse(session.addPolylineVertex(style: style, at: .init(x: 110, y: 50), in: viewport))
        XCTAssertTrue(session.canFinishPolyline)
        XCTAssertTrue(try session.finishPolyline(in: viewport))
        XCTAssertFalse(try session.finishPolyline(in: viewport))
        XCTAssertEqual(session.document.marks.map(\.geometry), [.polyline([first, last])])
        session.undo()
        XCTAssertTrue(session.document.marks.isEmpty)
    }
}
