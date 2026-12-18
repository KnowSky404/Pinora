import XCTest
@testable import PinoraCaptureCore

final class AnnotationTextEditTests: XCTestCase {
    typealias Document = AnnotationDocument

    private let style = Document.Style(red: 17, green: 34, blue: 51, strokeWidth: 4)
    private let anchor = Document.Point(x: 12, y: 17)

    func testTextReplacementPreservesIdentityAnchorStyleAndStacking() throws {
        var document = try Document(width: 80, height: 80)
        let text = Document.Mark(geometry: .text(anchor: anchor, plain: "Original"), style: style)
        let step = Document.Mark(geometry: .step(center: anchor, value: 1), style: style)
        try document.append(text)
        try document.append(step)
        let updated = Document.Mark(id: text.id, geometry: .text(anchor: anchor, plain: " 文字 👩‍💻 "), style: style)

        XCTAssertTrue(try document.editText(expected: text, plain: " 文字 👩‍💻 "))
        XCTAssertEqual(document.marks, [updated, step])
        document.undo()
        XCTAssertEqual(document.marks, [text, step])
        document.redo()
        XCTAssertEqual(document.marks, [updated, step])
    }

    func testInvalidUnchangedAndStaleSnapshotsKeepRedo() throws {
        var document = try Document(width: 80, height: 80)
        let original = Document.Mark(geometry: .text(anchor: anchor, plain: "Original"), style: style)
        let step = Document.Mark(geometry: .step(center: anchor, value: 1), style: style)
        try document.append(original)
        XCTAssertTrue(try document.editText(expected: original, plain: "New"))
        try document.append(step)
        document.undo()
        let current = try XCTUnwrap(document.marks.first)

        XCTAssertFalse(try document.editText(expected: original, plain: "Stale"))
        XCTAssertFalse(try document.editText(expected: current, plain: "New"))
        XCTAssertFalse(try document.editText(expected: current, plain: "bad\nlabel"))
        XCTAssertFalse(try document.editText(expected: step, plain: "Not text"))
        XCTAssertTrue(document.canRedo)
        document.redo()
        XCTAssertFalse(try document.editText(expected: step, plain: "Still not text"))
        XCTAssertEqual(document.marks, [current, step])
    }
}
