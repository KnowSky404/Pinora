import XCTest
@testable import PinoraCaptureCore

final class AnnotationRecolorTests: XCTestCase {
    func testRecolorRetainsGeometryAlphaWidthPatternAndOrderAndIsUndoable() throws {
        typealias D = AnnotationDocument
        let previous = D.Style(red: 34, green: 55, blue: 12, alpha: 128, strokeWidth: 5, linePattern: .dashed)
        let new = D.Style(red: 17, green: 88, blue: 132, alpha: 128, strokeWidth: 5, linePattern: .dashed)
        let original = D.Mark(geometry: .line(from: .init(x: 5, y: 5), to: .init(x: 10, y: 10)), style: previous)
        let later = D.Mark(geometry: .step(center: .init(x: 15, y: 15), value: 1), style: previous)
        var document = try D(width: 40, height: 40)
        try document.append(original)
        try document.append(later)
        XCTAssertTrue(try document.recolorVectorMark(id: original.id, red: 17, green: 88, blue: 132))
        let recolored = D.Mark(id: original.id, geometry: original.geometry, style: new)
        XCTAssertEqual(document.marks, [recolored, later])
        document.undo()
        XCTAssertEqual(document.marks, [original, later])
        XCTAssertFalse(try document.recolorVectorMark(id: original.id, red: 34, green: 55, blue: 12))
        XCTAssertFalse(try document.recolorVectorMark(id: later.id, red: 17, green: 88, blue: 132))
        XCTAssertTrue(document.canRedo)
        document.redo()
        XCTAssertEqual(document.marks, [recolored, later])
    }
}
