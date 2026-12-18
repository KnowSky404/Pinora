import Foundation
import XCTest
@testable import PinoraCaptureCore

final class AnnotationShapeToolsTests: XCTestCase {
    private typealias Point = AnnotationDocument.Point
    private let style = AnnotationDocument.Style(red: 200, green: 40, blue: 30, strokeWidth: 4)

    func testReverseEllipsePreviewCommitUndoRedo() throws {
        var session = AnnotationDraftSession(document: try .init(width: 100, height: 100))
        let viewport = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 100, height: 100))
        let start = Point(x: 70, y: 80)
        let end = Point(x: 10, y: 20)
        XCTAssertTrue(session.begin(.ellipse, style: style, at: start, in: viewport))
        session.update(to: end, in: viewport)
        let preview = try XCTUnwrap(session.preview)
        XCTAssertEqual(preview.geometry, .ellipse(from: start, to: end))
        XCTAssertTrue(try session.finish(at: end, in: viewport))
        XCTAssertEqual(session.document.marks, [preview])
        session.undo()
        XCTAssertTrue(session.document.marks.isEmpty)
        session.redo()
        XCTAssertEqual(session.document.marks, [preview])
    }

    func testArrowDraftClampsToImageAndCancelDoesNotCommit() throws {
        var session = AnnotationDraftSession(document: try .init(width: 100, height: 100))
        let viewport = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 100, height: 100))
        let start = Point(x: 20, y: 30)
        XCTAssertTrue(session.begin(.arrow, style: style, at: start, in: viewport))
        XCTAssertNil(session.preview)
        session.update(to: Point(x: 120, y: -1), in: viewport)
        XCTAssertEqual(session.preview?.geometry, .arrow(from: start, to: Point(x: 100, y: 0)))
        session.cancel()
        XCTAssertFalse(session.document.canUndo)
        XCTAssertTrue(session.document.marks.isEmpty)
    }

    func testRejectsDegenerateMarksWithoutCreatingHistory() throws {
        var document = try AnnotationDocument(width: 100, height: 100)
        let start = Point(x: 20, y: 30)
        XCTAssertThrowsError(try document.append(.init(geometry: .ellipse(from: start, to: Point(x: 20, y: 45)), style: style)))
        XCTAssertThrowsError(try document.append(.init(geometry: .arrow(from: start, to: start), style: style)))
        XCTAssertFalse(document.canUndo)
        XCTAssertTrue(document.marks.isEmpty)
    }

    func testOpenArrowHeadCapsLengthAndPreservesDirection() throws {
        let start = Point(x: 10, y: 20)
        let long = try XCTUnwrap(AnnotationArrowHead(from: start, to: Point(x: 70, y: 20), strokeWidth: 4))
        XCTAssertEqual(long.left, Point(x: 50, y: 30))
        XCTAssertEqual(long.right, Point(x: 50, y: 10))
        let short = try XCTUnwrap(AnnotationArrowHead(from: start, to: Point(x: 4, y: 20), strokeWidth: 4))
        XCTAssertEqual(short.left, Point(x: 10, y: 17))
        XCTAssertEqual(short.right, Point(x: 10, y: 23))
        let vertical = try XCTUnwrap(AnnotationArrowHead(from: start, to: Point(x: 10, y: 80), strokeWidth: 4))
        XCTAssertEqual(vertical.left, Point(x: 0, y: 60))
        XCTAssertEqual(vertical.right, Point(x: 20, y: 60))
        XCTAssertNil(AnnotationArrowHead(from: start, to: start, strokeWidth: 4))
        XCTAssertNil(AnnotationArrowHead(from: start, to: Point(x: .infinity, y: 10), strokeWidth: 4))
    }
}
