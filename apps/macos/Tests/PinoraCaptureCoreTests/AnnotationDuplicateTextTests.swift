import XCTest
@testable import PinoraCaptureCore

final class AnnotationDuplicateTextTests: XCTestCase {
    func testCopyRetainsTextAndStyleButGetsNewIDAndSafeAnchor() throws {
        typealias D = AnnotationDocument
        let style = D.Style(red: 8, green: 60, blue: 50, alpha: 155, strokeWidth: 8)
        let original = D.Mark(geometry: .text(anchor: .init(x: 38, y: 3), plain: "  傍晚 👩‍💻  "), style: style)
        var doc = try D(width: 40, height: 60)
        try doc.append(original)
        XCTAssertTrue(try doc.duplicateTextMark(id: original.id))
        let copy = try XCTUnwrap(doc.marks.last)
        XCTAssertNotEqual(copy.id, original.id)
        XCTAssertEqual(copy.style, style)
        XCTAssertEqual(copy.geometry, .text(anchor: .init(x: 30, y: 11), plain: "  傍晚 👩‍💻  "))
        XCTAssertEqual(doc.marks, [original, copy])
        doc.undo()
        XCTAssertEqual(doc.marks, [original])
        doc.redo()
        XCTAssertEqual(doc.marks, [original, copy])
    }

    func testNoRoomOrMissingMarkDoesNotConsumeRedo() throws {
        typealias D = AnnotationDocument
        let style = D.Style(red: 20, green: 40, blue: 60, strokeWidth: 3)
        let first = D.Mark(geometry: .text(anchor: .init(x: 3, y: 3), plain: "Test"), style: style)
        let second = D.Mark(geometry: .step(center: .init(x: 5, y: 5), value: 1), style: style)
        var doc = try D(width: 7, height: 7)
        try doc.append(first)
        try doc.append(second)
        doc.undo()
        XCTAssertFalse(try doc.duplicateTextMark(id: first.id))
        XCTAssertFalse(try doc.duplicateTextMark(id: second.id))
        XCTAssertTrue(doc.canRedo)
        doc.redo()
        XCTAssertFalse(try doc.duplicateTextMark(id: second.id))
        XCTAssertEqual(doc.marks, [first, second])
    }
}
