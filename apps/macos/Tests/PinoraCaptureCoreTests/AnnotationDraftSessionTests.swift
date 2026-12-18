import XCTest
@testable import PinoraCaptureCore

final class AnnotationDraftSessionTests: XCTestCase {
    private typealias Session = AnnotationDraftSession
    private typealias Viewport = Session.Viewport
    private typealias Point = Session.Point

    private let ink = AnnotationDocument.Style(red: 15, green: 45, blue: 75, strokeWidth: 4)

    func testZoomedAndPannedCoordinatesClampWithoutCreatingPartialHistory() throws {
        var session = Session(document: try AnnotationDocument(width: 200, height: 100))
        let viewport = try XCTUnwrap(Viewport(x: -20, y: 10, width: 100, height: 50))
        XCTAssertTrue(session.begin(.rectangle, style: ink, at: Point(x: 5, y: 20), in: viewport))
        XCTAssertNil(session.preview)
        XCTAssertFalse(session.begin(.pencil, style: ink, at: Point(x: 1, y: 15), in: viewport))
        session.update(to: Point(x: 500, y: 500), in: viewport)

        let mark = try XCTUnwrap(session.preview)
        XCTAssertEqual(mark.geometry, .rectangle(from: Point(x: 50, y: 20), to: Point(x: 200, y: 100)))
        XCTAssertTrue(session.document.marks.isEmpty)
        XCTAssertTrue(try session.finish(at: Point(x: 500, y: 500), in: viewport))
        XCTAssertEqual(session.document.marks, [mark])
        XCTAssertFalse(session.isDrawing)
        session.undo()
        XCTAssertTrue(session.document.marks.isEmpty)
        session.redo()
        XCTAssertEqual(session.document.marks, [mark])
    }

    func testIgnoresLetterboxAndDegenerateRectangleAndLine() throws {
        var session = Session(document: try AnnotationDocument(width: 100, height: 60))
        let viewport = try XCTUnwrap(Viewport(x: 10, y: 20, width: 100, height: 60))
        XCTAssertFalse(session.begin(.pencil, style: ink, at: Point(x: 20, y: 19), in: viewport))
        XCTAssertFalse(session.begin(.line, style: ink, at: Point(x: .infinity, y: 30), in: viewport))
        let start = Point(x: 30, y: 30)
        XCTAssertTrue(session.begin(.rectangle, style: ink, at: start, in: viewport))
        XCTAssertFalse(try session.finish(at: Point(x: 30, y: 55), in: viewport))
        XCTAssertTrue(session.begin(.line, style: ink, at: start, in: viewport))
        XCTAssertFalse(try session.finish(at: start, in: viewport))
        XCTAssertFalse(session.document.canUndo)
    }

    func testChangedViewportAndNonfiniteSampleCancelRatherThanSynthesizeAnEdit() throws {
        var session = Session(document: try AnnotationDocument(width: 100, height: 60))
        let viewport = try XCTUnwrap(Viewport(x: 0, y: 0, width: 100, height: 60))
        let zoomed = try XCTUnwrap(Viewport(x: -20, y: -10, width: 140, height: 84))
        let start = Point(x: 30, y: 30)
        XCTAssertTrue(session.begin(.line, style: ink, at: start, in: viewport))
        session.update(to: Point(x: 50, y: 20), in: viewport)
        XCTAssertNotNil(session.preview)
        XCTAssertFalse(try session.finish(at: Point(x: 50, y: 20), in: zoomed))
        XCTAssertFalse(session.isDrawing)
        XCTAssertTrue(session.begin(.pencil, style: ink, at: start, in: viewport))
        session.update(to: Point(x: .nan, y: 20), in: viewport)
        XCTAssertFalse(session.isDrawing)
        XCTAssertFalse(try session.finish(at: start, in: viewport))
        XCTAssertTrue(session.document.marks.isEmpty)
    }

    func testPencilKeepsOnePointForATapAndUndoCancelsDraftFirst() throws {
        var session = Session(document: try AnnotationDocument(width: 100, height: 60))
        let viewport = try XCTUnwrap(Viewport(x: 0, y: 0, width: 100, height: 60))
        let start = Point(x: 25, y: 30)
        XCTAssertTrue(session.begin(.pencil, style: ink, at: start, in: viewport))
        session.update(to: start, in: viewport)
        XCTAssertTrue(try session.finish(at: start, in: viewport))
        XCTAssertEqual(session.document.marks.first?.geometry, .pencil([start]))
        XCTAssertTrue(session.begin(.line, style: ink, at: start, in: viewport))
        session.undo()
        XCTAssertFalse(session.isDrawing)
        XCTAssertEqual(session.document.marks.count, 1)
        session.undo()
        XCTAssertTrue(session.document.marks.isEmpty)
    }

    func testOverBudgetStrokeDiscardsEntireDraft() throws {
        let maxPoints = AnnotationDocument.maximumPencilPoints
        var session = Session(document: try AnnotationDocument(width: maxPoints, height: 60))
        let viewport = try XCTUnwrap(Viewport(x: 0, y: 0, width: Double(maxPoints), height: 60))
        XCTAssertTrue(session.begin(.pencil, style: ink, at: Point(x: 0, y: 30), in: viewport))
        for x in 1..<maxPoints {
            session.update(to: Point(x: Double(x), y: 30), in: viewport)
        }
        XCTAssertNotNil(session.preview)
        XCTAssertThrowsError(try session.finish(at: Point(x: Double(maxPoints), y: 30), in: viewport)) {
            XCTAssertEqual($0 as? Session.DraftError, .tooManyPencilPoints)
        }
        XCTAssertFalse(session.isDrawing)
        XCTAssertTrue(session.document.marks.isEmpty)
    }

    func testViewportRejectsCollapsedAndOverflowingBounds() {
        XCTAssertNil(Viewport(x: 0, y: 0, width: 0, height: 1))
        XCTAssertNil(Viewport(x: 0, y: 0, width: 1, height: -1))
        XCTAssertNil(Viewport(x: .nan, y: 0, width: 10, height: 10))
        XCTAssertNil(Viewport(x: .greatestFiniteMagnitude, y: 0, width: .greatestFiniteMagnitude, height: 1))
        XCTAssertNil(Viewport(x: .greatestFiniteMagnitude, y: 0, width: 1, height: 1))
    }
}
