import XCTest
@testable import PinoraCaptureCore

final class AnnotationMarkRowTests: XCTestCase {
    private typealias D = AnnotationDocument
    private let style = AnnotationStrokeChoice.defaultStyle

    private func step(_ series: D.StepSeries, _ value: Int) -> D.Mark {
        .init(geometry: .step(center: .init(x: 40, y: 40), value: value, series: series,
                              caption: "Synthetic caption"), style: style)
    }

    func testTitlesMatchCanvasNumbersWithoutExposingTextOrCaptions() throws {
        var doc = try D(width: 160, height: 100)
        try doc.append(.init(geometry: .text(anchor: .init(x: 5, y: 5), plain: "Synthetic text"), style: style))
        for mark in [step(.plain, 3), step(.a, 3), step(.b, 3), step(.c, 999)] {
            try doc.append(mark)
        }
        let english = doc.markRows { $0 == .step ? "Numbered step" : "Text" }
        XCTAssertEqual(english.map(\.title), [
            "5. Numbered step C999", "4. Numbered step B3", "3. Numbered step A3",
            "2. Numbered step 3", "1. Text"
        ])
        let chinese = doc.markRows { $0 == .step ? "步骤编号" : "文字" }
        XCTAssertEqual(chinese.map(\.title), [
            "5. 步骤编号 C999", "4. 步骤编号 B3", "3. 步骤编号 A3", "2. 步骤编号 3", "1. 文字"
        ])
        XCTAssertEqual(english.map(\.id), doc.marks.reversed().map(\.id))
        XCTAssertEqual(chinese.map(\.id), english.map(\.id))
    }

    func testSelectionFollowsUUIDAcrossLayerChangesRemovalAndUndo() throws {
        var doc = try D(width: 160, height: 100)
        let a = step(.a, 3), b = step(.b, 3)
        try doc.append(a)
        try doc.append(b)
        let rows = doc.markRows { _ in "Step" }
        let selected = try XCTUnwrap(rows.first { $0.title == "1. Step A3" })
        XCTAssertTrue(doc.moveLayer(id: selected.id, direction: .raise))
        let raised = doc.markRows { _ in "Step" }
        XCTAssertEqual(raised.first?.title, "2. Step A3")
        XCTAssertEqual(raised.first?.id, selected.id)
        try doc.remove(id: selected.id)
        XCTAssertEqual(doc.marks, [b])
        doc.undo()
        XCTAssertEqual(doc.markRows { _ in "Step" }, raised)
        doc.undo()
        XCTAssertEqual(doc.markRows { _ in "Step" }, rows)
    }

    func testReusedDuplicateNumberCannotRetargetStaleSelection() throws {
        var doc = try D(width: 160, height: 100)
        let original = step(.b, 3)
        try doc.append(original)
        XCTAssertTrue(try doc.duplicateStep(id: original.id))
        let copy = try XCTUnwrap(doc.markRows { _ in "Step" }.first)
        XCTAssertEqual(copy.title, "2. Step B4")
        XCTAssertNotEqual(copy.id, original.id)
        doc.undo()
        doc.redo()
        XCTAssertEqual(doc.markRows { _ in "Step" }.first, copy)
        try doc.remove(id: copy.id)
        XCTAssertTrue(try doc.duplicateStep(id: original.id))
        let replacement = try XCTUnwrap(doc.markRows { _ in "Step" }.first)
        XCTAssertEqual(replacement.title, copy.title)
        XCTAssertNotEqual(replacement.id, copy.id)
        let before = doc.marks
        XCTAssertFalse(try doc.moveShape(id: copy.id, direction: .right))
        XCTAssertEqual(doc.marks, before)
    }
}
