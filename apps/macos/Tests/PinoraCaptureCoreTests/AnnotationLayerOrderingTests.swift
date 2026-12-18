import XCTest
@testable import PinoraCaptureCore

final class AnnotationLayerOrderingTests: XCTestCase {
    func testSwapsOneNeighborAndUndoRedoPreserveMarks() throws {
        var doc = try AnnotationDocument(width: 50, height: 50)
        let marks = (1...3).map { x in
            AnnotationDocument.Mark(geometry: .line(from: .init(x: Double(x), y: 1), to: .init(x: 40, y: 40)),
                                     style: .init(red: UInt8(x), green: 2, blue: 3, strokeWidth: 4))
        }
        for mark in marks { try doc.append(mark) }
        XCTAssertFalse(doc.moveLayer(id: marks[0].id, direction: .lower))
        XCTAssertFalse(doc.moveLayer(id: marks[2].id, direction: .raise))
        XCTAssertTrue(doc.moveLayer(id: marks[0].id, direction: .raise))
        XCTAssertEqual(doc.marks, [marks[1], marks[0], marks[2]])
        doc.undo()
        XCTAssertEqual(doc.marks, marks)
        doc.redo()
        XCTAssertEqual(doc.marks, [marks[1], marks[0], marks[2]])
        XCTAssertTrue(doc.moveLayer(id: marks[2].id, direction: .lower))
        XCTAssertEqual(doc.marks, [marks[1], marks[2], marks[0]])
        XCTAssertFalse(doc.canRedo)
    }
}
