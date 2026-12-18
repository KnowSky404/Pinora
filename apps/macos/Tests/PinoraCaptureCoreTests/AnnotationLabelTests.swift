import Foundation
import XCTest
@testable import PinoraCaptureCore

final class AnnotationLabelTests: XCTestCase {
    func testUnicodePreservesMeaningfulTextAndSpaces() {
        XCTAssertTrue(AnnotationLabel.accepts("  西安 e\u{301} 👩‍💻  "))
        XCTAssertTrue(AnnotationLabel.accepts("✈️ abc <text>"))
        XCTAssertTrue(AnnotationLabel.accepts("سلام"))
    }

    func testRejectsInvisibleControlMultilineAndUnsafeBounds() {
        for text in ["", "\u{200D}", "  ", "a\u{202E}b", "a\u{2066}b", "a\u{0000}b",
                     "a\nb", "a\u{2028}b", "a\u{2029}b", "a\tb"] {
            XCTAssertFalse(AnnotationLabel.accepts(text))
        }
        XCTAssertTrue(AnnotationLabel.accepts(String(repeating: "a", count: 160)))
        XCTAssertFalse(AnnotationLabel.accepts(String(repeating: "a", count: 161)))
        XCTAssertTrue(AnnotationLabel.accepts(String(repeating: "👩‍💻", count: 46)))
        XCTAssertFalse(AnnotationLabel.accepts(String(repeating: "👩‍💻", count: 47)))
    }

    func testExplicitPlacementMapsBoundsAndCreatesOneUndoEntry() throws {
        let width = 400
        let height = 200
        var session = AnnotationDraftSession(document: try .init(width: width, height: height))
        let viewport = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 10, y: 10, width: 200, height: 100))
        let style = AnnotationDocument.Style(red: 3, green: 4, blue: 5, strokeWidth: 4)
        let label = "  西安 👩‍💻  "
        XCTAssertFalse(try session.placeLabel(label, style: style, at: .init(x: 210, y: 40), in: viewport))
        XCTAssertFalse(try session.placeLabel(" ", style: style, at: .init(x: 60, y: 35), in: viewport))
        XCTAssertFalse(session.document.canUndo)
        XCTAssertTrue(try session.placeLabel(label, style: style, at: .init(x: 60, y: 35), in: viewport))
        XCTAssertEqual(session.document.marks.last?.geometry, .text(anchor: .init(x: 100, y: 50), plain: label))
        XCTAssertEqual(session.document.marks.last?.style, style)
        session.undo()
        XCTAssertTrue(session.document.marks.isEmpty)
        XCTAssertFalse(session.document.canUndo)
        session.redo()
        XCTAssertEqual(session.document.marks.count, 1)
    }
}
