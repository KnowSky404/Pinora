import Foundation
import XCTest
@testable import PinoraCaptureCore

final class AnnotationStepsTests: XCTestCase {
    private let style = AnnotationStrokeChoice.defaultStyle

    func testOneStepPerClickAndUndoRedoReusesOnlyRemovedHighest() throws {
        var session = AnnotationDraftSession(document: try .init(width: 100, height: 100))
        let viewport = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 10, y: 20, width: 200, height: 200))
        let point = AnnotationDocument.Point(x: 30, y: 60)
        XCTAssertFalse(try session.placeStep(style: style, at: .init(x: 210, y: 60), in: viewport))
        XCTAssertEqual(session.document.nextStepValue, 1)
        XCTAssertTrue(try session.placeStep(style: style, at: point, in: viewport))
        XCTAssertTrue(try session.placeStep(style: style, at: point, in: viewport))
        let original = try XCTUnwrap(session.document.marks.last)
        XCTAssertEqual(original.geometry, .step(center: .init(x: 10, y: 20), value: 2))
        session.undo()
        XCTAssertEqual(session.document.nextStepValue, 2)
        session.redo()
        XCTAssertEqual(session.document.marks.last, original)
        session.undo()
        let changed = try XCTUnwrap(AnnotationStrokeChoice.Color.gold.style(width: 8))
        XCTAssertTrue(try session.placeStep(style: changed, at: point, in: viewport))
        XCTAssertEqual(session.document.marks.last?.geometry, original.geometry)
        XCTAssertEqual(session.document.marks.last?.style, changed)
        XCTAssertFalse(session.document.canRedo)
    }

    func testNoDuplicateInvalidOrUnboundedNumber() throws {
        var document = try AnnotationDocument(width: 40, height: 40)
        let center = AnnotationDocument.Point(x: 20, y: 20)
        try document.append(.init(geometry: .step(center: center, value: AnnotationDocument.maximumStepValue), style: style))
        XCTAssertNil(document.nextStepValue)
        XCTAssertThrowsError(try document.append(.init(geometry: .step(center: center, value: 999), style: style)))
        XCTAssertThrowsError(try document.append(.init(geometry: .step(center: center, value: 1000), style: style)))
        XCTAssertEqual(document.marks.count, 1)
        XCTAssertFalse(document.canRedo)
    }

    func testOpaquePaletteGivesWhiteAndGoldReadableDarkDigits() throws {
        XCTAssertTrue(AnnotationStepAppearance.usesDarkInk(style: try XCTUnwrap(AnnotationStrokeChoice.Color.white.style(width: 4))))
        XCTAssertTrue(AnnotationStepAppearance.usesDarkInk(style: try XCTUnwrap(AnnotationStrokeChoice.Color.gold.style(width: 4))))
        XCTAssertFalse(AnnotationStepAppearance.usesDarkInk(style: try XCTUnwrap(AnnotationStrokeChoice.Color.black.style(width: 4))))
    }

    func testIndependentStepSeriesAndUndoRedo() throws {
        let viewport = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 100, height: 100))
        let ink = AnnotationDocument.Style(red: 12, green: 22, blue: 32, strokeWidth: 3)
        let center = AnnotationDocument.Point(x: 25, y: 25)
        var session = AnnotationDraftSession(document: try AnnotationDocument(width: 100, height: 100))
        for series in [AnnotationDocument.StepSeries.a, .plain, .b, .a, .c] {
            XCTAssertTrue(try session.placeStep(style: ink, at: center, in: viewport, series: series))
        }
        XCTAssertEqual(session.document.marks.map(\.geometry), [
            .step(center: center, value: 1, series: .a), .step(center: center, value: 1),
            .step(center: center, value: 1, series: .b), .step(center: center, value: 2, series: .a),
            .step(center: center, value: 1, series: .c)
        ])
        session.undo()
        XCTAssertEqual(session.document.nextStepValue(in: .c), 1)
        XCTAssertEqual(session.document.nextStepValue(in: .a), 3)
        session.redo()
        XCTAssertEqual(session.document.nextStepValue(in: .c), 2)
        XCTAssertEqual(AnnotationDocument.StepSeries.a.label(2), "A2")
    }
}
