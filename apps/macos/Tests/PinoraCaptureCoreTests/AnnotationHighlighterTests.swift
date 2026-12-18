import Foundation
import XCTest
@testable import PinoraCaptureCore

final class AnnotationHighlighterTests: XCTestCase {
    func testWidthOpacityAndBoundedLayer() throws {
        let marks = [AnnotationDocument.Point(x: 10, y: 10), .init(x: 30, y: 20)]
        let light = AnnotationDocument.Style(red: 255, green: 255, blue: 0, alpha: 128, strokeWidth: 1)
        let wide = AnnotationDocument.Style(red: 255, green: 255, blue: 0, strokeWidth: 16)
        let a = try XCTUnwrap(AnnotationHighlighter(points: marks, style: light))
        let b = try XCTUnwrap(AnnotationHighlighter(points: marks, style: wide))
        XCTAssertEqual(a.width, 5)
        XCTAssertEqual(a.opacity, CGFloat(128.0 / 255 * 0.4), accuracy: 0.0001)
        XCTAssertEqual(a.bounds, CGRect(x: 5.5, y: 5.5, width: 29, height: 19))
        XCTAssertEqual(b.width, 80)
        XCTAssertEqual(b.opacity, 0.4, accuracy: 0.0001)
        XCTAssertNil(AnnotationHighlighter(points: [.init(x: .infinity, y: 3)], style: light))
    }

    func testPreviewCommitUndoRedoAndTap() throws {
        let ink = AnnotationStrokeChoice.defaultStyle
        var session = AnnotationDraftSession(document: try .init(width: 100, height: 100))
        let viewport = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 100, height: 100))
        let a = AnnotationDocument.Point(x: 10, y: 20)
        let b = AnnotationDocument.Point(x: 70, y: 80)
        XCTAssertTrue(session.begin(.highlighter, style: ink, at: a, in: viewport))
        XCTAssertEqual(session.preview?.geometry, .highlight([a]))
        session.update(to: b, in: viewport)
        let preview = try XCTUnwrap(session.preview)
        XCTAssertEqual(preview.geometry, .highlight([a, b]))
        XCTAssertTrue(try session.finish(at: b, in: viewport))
        XCTAssertEqual(session.document.marks, [preview])
        session.undo()
        XCTAssertTrue(session.document.marks.isEmpty)
        session.redo()
        XCTAssertEqual(session.document.marks, [preview])
        XCTAssertTrue(session.begin(.highlighter, style: ink, at: a, in: viewport))
        session.cancel()
        XCTAssertEqual(session.document.marks, [preview])
    }

    func testHighlighterSharesStrokeLimit() throws {
        var session = AnnotationDraftSession(document: try .init(width: 100, height: 100))
        let viewport = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 100, height: 100))
        let a = AnnotationDocument.Point(x: 10, y: 20)
        let b = AnnotationDocument.Point(x: 70, y: 80)
        XCTAssertTrue(session.begin(.highlighter, style: AnnotationStrokeChoice.defaultStyle, at: a, in: viewport))
        for index in 0..<AnnotationDocument.maximumPencilPoints {
            session.update(to: index.isMultiple(of: 2) ? b : a, in: viewport)
        }
        XCTAssertThrowsError(try session.finish(at: b, in: viewport))
        XCTAssertTrue(session.document.marks.isEmpty)
    }
}
