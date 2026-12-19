import Foundation
import XCTest
@testable import PinoraCaptureCore

final class AnnotationStepDuplicateTests: XCTestCase {
    private typealias D = AnnotationDocument
    private let style = D.Style(red: 11, green: 47, blue: 120, alpha: 175, strokeWidth: 5)
    private let caption = "  下一步 👩‍💻  "

    func testCopyUsesOriginalSeriesMaximumAndIsOneIndependentEdit() throws {
        var doc = try D(width: 200, height: 160)
        let first = D.Mark(geometry: .step(center: .init(x: 50, y: 50), value: 1, series: .a,
                                           caption: caption), style: style)
        try doc.append(first)
        try doc.append(.init(geometry: .step(center: .init(x: 120, y: 100), value: 2, series: .a), style: style))
        var session = AnnotationDraftSession(document: doc)
        let viewport = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 200, height: 160))
        XCTAssertTrue(try session.placeStep(style: style, at: .init(x: 160, y: 40), in: viewport, series: .b))
        let before = session.document.marks
        XCTAssertTrue(session.duplicateCommittedStep(id: first.id))
        let copy = try XCTUnwrap(session.document.marks.last)
        XCTAssertFalse(before.contains { $0.id == copy.id })
        XCTAssertEqual(copy.geometry, .step(center: .init(x: 62, y: 62), value: 3, series: .a, caption: caption))
        XCTAssertEqual(copy.style, style)
        XCTAssertEqual(session.document.marks, before + [copy])
        XCTAssertEqual(session.document.nextStepValue(in: .b), 2)
        XCTAssertEqual(session.document.nextStepValue, 1)
        session.undo()
        XCTAssertEqual(session.document.marks, before)
        XCTAssertEqual(session.document.nextStepValue(in: .a), 3)
        session.redo()
        XCTAssertEqual(session.document.marks, before + [copy])
    }

    func testReverseAtFarEdgesAndKeepAnAxisWhenTooNarrow() throws {
        for (width, x, expectedX) in [(100, 88.0, 76.0), (10, 4.5, 4.5)] {
            var doc = try D(width: width, height: 80)
            let mark = D.Mark(geometry: .step(center: .init(x: x, y: 79.5), value: 1), style: style)
            try doc.append(mark)
            XCTAssertTrue(try doc.duplicateStep(id: mark.id))
            XCTAssertEqual(doc.marks.last?.geometry, .step(center: .init(x: expectedX, y: 67.5), value: 2))
        }
    }

    func testRejectionsPreserveRedo() throws {
        for (size, value, full) in [(10, 1, false), (100, 999, false), (100, 1, true)] {
            var doc = try D(width: size, height: size)
            let step = D.Mark(geometry: .step(center: .init(x: 5, y: 5), value: value, series: .c), style: style)
            try doc.append(step)
            if full {
                for _ in 1..<D.maximumMarks {
                    try doc.append(.init(geometry: .text(anchor: .init(x: 1, y: 1), plain: "x"), style: style))
                }
            }
            XCTAssertTrue(try doc.editStepCaption(expected: step, plain: caption))
            let edited = doc.marks
            doc.undo()
            let before = doc.marks
            XCTAssertFalse(try doc.duplicateStep(id: step.id))
            XCTAssertEqual(doc.marks, before)
            doc.redo()
            XCTAssertEqual(doc.marks, edited)
        }
    }

    func testMissingWrongKindAndActiveDraftPreserveRedo() throws {
        var doc = try D(width: 100, height: 100)
        let step = D.Mark(geometry: .step(center: .init(x: 30, y: 30), value: 1), style: style)
        let text = D.Mark(geometry: .text(anchor: .init(x: 5, y: 5), plain: "x"), style: style)
        try doc.append(step)
        try doc.append(text)
        try doc.remove(id: text.id)
        doc.undo()
        var session = AnnotationDraftSession(document: doc)
        XCTAssertFalse(session.duplicateCommittedStep(id: UUID()))
        XCTAssertFalse(session.duplicateCommittedStep(id: text.id))
        let viewport = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 100, height: 100))
        XCTAssertTrue(session.begin(.line, style: style, at: .init(x: 2, y: 2), in: viewport))
        XCTAssertFalse(session.duplicateCommittedStep(id: step.id))
        XCTAssertTrue(session.isDrawing)
        XCTAssertEqual(session.document.marks, [step, text])
        session.cancel()
        session.redo()
        XCTAssertEqual(session.document.marks, [step])
    }
}
