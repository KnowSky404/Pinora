import XCTest
@testable import PinoraCaptureCore

final class AnnotationDocumentTests: XCTestCase {
    private typealias Document = AnnotationDocument
    private typealias Point = Document.Point
    private typealias Mark = Document.Mark

    private let ink = Document.Style(red: 23, green: 45, blue: 67, alpha: 123, strokeWidth: 4)

    func testPhysicalPixelGeometryKeepsEdgesAndSinglePointPencil() throws {
        var document = try Document(width: 80, height: 40)
        let corner = Point(x: 80, y: 40)
        let rectangle = Mark(geometry: .rectangle(from: corner, to: Point(x: 0, y: 0)), style: ink)
        let line = Mark(geometry: .line(from: Point(x: 0, y: 0), to: corner), style: ink)
        let dot = Mark(geometry: .pencil([Point(x: 8.5, y: 9.25)]), style: ink)
        let path = Mark(geometry: .pencil([Point(x: 4, y: 8), Point(x: 5, y: 10)]), style: ink)
        try [rectangle, line, dot, path].forEach { try document.append($0) }
        XCTAssertEqual(document.marks, [rectangle, line, dot, path])
        XCTAssertFalse(document.canRedo)
    }

    func testReplacementAndRemoveEachUndoWithoutChangingOriginalOrder() throws {
        var document = try Document(width: 80, height: 40)
        let first = pencil(x: 5)
        let second = pencil(x: 8)
        let replacement = Mark(id: first.id, geometry: .pencil([Point(x: 12, y: 10)]), style: ink)
        try document.append(first)
        try document.append(second)
        try document.replace(replacement)
        try document.remove(id: second.id)
        XCTAssertEqual(document.marks, [replacement])
        document.undo()
        XCTAssertEqual(document.marks, [replacement, second])
        document.undo()
        XCTAssertEqual(document.marks, [first, second])
        document.redo()
        document.redo()
        XCTAssertEqual(document.marks, [replacement])
        XCTAssertFalse(document.canRedo)
    }

    func testNoOpOrRejectedEditDoesNotDiscardRedoAndNewEditDoes() throws {
        var document = try Document(width: 80, height: 40)
        let first = pencil(x: 5)
        let second = pencil(x: 8)
        try document.append(first)
        try document.append(second)
        document.undo()
        try document.replace(first)
        let wrongTool = Mark(id: first.id, geometry: .line(from: Point(x: 1, y: 1), to: Point(x: 2, y: 2)), style: ink)
        XCTAssertThrowsError(try document.replace(wrongTool)) { XCTAssertEqual($0 as? Document.EditError, .differentTool) }
        XCTAssertThrowsError(try document.remove(id: second.id)) { XCTAssertEqual($0 as? Document.EditError, .missingMark) }
        XCTAssertThrowsError(try document.append(first)) { XCTAssertEqual($0 as? Document.EditError, .duplicateMark) }
        XCTAssertEqual(document.marks, [first])
        XCTAssertTrue(document.canRedo)
        try document.append(pencil(x: 13))
        XCTAssertFalse(document.canRedo)
    }

    func testRejectsInvalidCanvasGeometryAndStylesAtomically() throws {
        XCTAssertThrowsError(try Document(width: 0, height: 1))
        var document = try Document(width: 80, height: 40)
        let start = Point(x: 1, y: 1)
        let invalid: [Document.Geometry] = [
            .rectangle(from: start, to: Point(x: 1, y: 2)), .line(from: start, to: start),
            .pencil([]), .pencil([Point(x: .nan, y: 1)]), .pencil([Point(x: 0, y: .infinity)]),
            .pencil([Point(x: -0.01, y: 40)]), .pencil([Point(x: 80.01, y: 10)]),
            .pencil(Array(repeating: start, count: Document.maximumPencilPoints + 1))
        ]
        for geometry in invalid {
            XCTAssertThrowsError(try document.append(Mark(geometry: geometry, style: ink))) {
                XCTAssertEqual($0 as? Document.EditError, .invalidGeometry)
            }
        }
        for width in [Double.nan, Double.infinity, 0, 16.01] {
            let style = Document.Style(red: 0, green: 0, blue: 0, strokeWidth: width)
            XCTAssertThrowsError(try document.append(Mark(geometry: .pencil([start]), style: style))) {
                XCTAssertEqual($0 as? Document.EditError, .invalidStyle)
            }
        }
        XCTAssertTrue(document.marks.isEmpty)
        XCTAssertFalse(document.canUndo)
        XCTAssertFalse(document.canRedo)
    }

    func testStackAndVisibleMarkLimits() throws {
        var document = try Document(width: 80, height: 40)
        let initial = pencil(x: 0)
        try document.append(initial)
        for index in 1...512 {
            try document.replace(Mark(id: initial.id, geometry: .pencil([Point(x: Double(index % 79), y: 1)]), style: ink))
        }
        for _ in 0..<512 { document.undo() }
        XCTAssertEqual(document.marks, [initial])
        XCTAssertFalse(document.canUndo)
        for _ in 0..<512 { document.redo() }
        XCTAssertFalse(document.canRedo)
        for _ in 1..<Document.maximumMarks { try document.append(pencil(x: 0)) }
        XCTAssertThrowsError(try document.append(pencil(x: 0))) {
            XCTAssertEqual($0 as? Document.EditError, .markLimitReached)
        }
    }

    private func pencil(x: Double) -> Mark {
        Mark(geometry: .pencil([Point(x: x, y: 0)]), style: ink)
    }
}
