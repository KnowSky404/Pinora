import Foundation
import XCTest
@testable import PinoraCaptureCore

final class AnnotationStrokeChoiceTests: XCTestCase {
    func testPaletteMatchesWindowsPresetsAndRetainsOriginalDefault() {
        XCTAssertEqual(AnnotationStrokeChoice.Color.allCases.map { color -> [UInt8] in
            let (r, g, b) = color.rgb
            return [r, g, b]
        }, [[239, 55, 61], [220, 20, 60], [255, 215, 0], [30, 144, 255],
            [50, 205, 50], [255, 255, 255], [0, 0, 0]])
        XCTAssertEqual(AnnotationStrokeChoice.Color.originalRed.style(width: AnnotationStrokeChoice.defaultWidth),
                       AnnotationStrokeChoice.defaultStyle)
        XCTAssertEqual(AnnotationStrokeChoice.defaultStyle.strokeWidth, 4)
    }

    func testWidthBoundAndOpaqueStyle() throws {
        XCTAssertNil(AnnotationStrokeChoice.Color.gold.style(width: 0))
        XCTAssertNil(AnnotationStrokeChoice.Color.gold.style(width: 17))
        let thin = try XCTUnwrap(AnnotationStrokeChoice.Color.white.style(width: 1))
        let thick = try XCTUnwrap(AnnotationStrokeChoice.Color.black.style(width: 16))
        XCTAssertEqual(thin.strokeWidth, 1)
        XCTAssertEqual(thick.strokeWidth, 16)
        XCTAssertEqual(thin.alpha, 255)
        XCTAssertEqual(thick.alpha, 255)
    }

    func testNextGestureStyleDoesNotMutateEarlierMarkOrHistory() throws {
        let original = AnnotationStrokeChoice.defaultStyle
        let next = try XCTUnwrap(AnnotationStrokeChoice.Color.dodgerBlue.style(width: 16))
        var session = AnnotationDraftSession(document: try .init(width: 100, height: 100))
        let viewport = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 100, height: 100))
        let a = AnnotationDocument.Point(x: 10, y: 20)
        let b = AnnotationDocument.Point(x: 50, y: 60)
        XCTAssertTrue(session.begin(.arrow, style: original, at: a, in: viewport))
        session.update(to: b, in: viewport)
        XCTAssertEqual(session.preview?.style, original)
        XCTAssertTrue(try session.finish(at: b, in: viewport))
        XCTAssertTrue(session.begin(.ellipse, style: next, at: b, in: viewport))
        session.update(to: a, in: viewport)
        XCTAssertEqual(session.preview?.style, next)
        XCTAssertTrue(try session.finish(at: a, in: viewport))
        XCTAssertEqual(session.document.marks.map(\.style), [original, next])
        session.undo()
        XCTAssertEqual(session.document.marks.map(\.style), [original])
        session.redo()
        XCTAssertEqual(session.document.marks.map(\.style), [original, next])
    }
}
