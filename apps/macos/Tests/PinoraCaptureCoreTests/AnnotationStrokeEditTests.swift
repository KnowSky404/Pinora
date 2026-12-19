import XCTest
@testable import PinoraCaptureCore

final class AnnotationStrokeEditTests: XCTestCase {
    func testStrokeEditPreservesColorAlphaGeometryLayerAndUndo() throws {
        typealias D = AnnotationDocument
        let ink = D.Style(red: 24, green: 75, blue: 201, alpha: 144, strokeWidth: 1)
        let changed = D.Style(red: 24, green: 75, blue: 201, alpha: 144, strokeWidth: 9, linePattern: .dotted)
        let geometry = D.Geometry.polyline([.init(x: 2, y: 2), .init(x: 5, y: 6)])
        let mark = D.Mark(geometry: geometry, style: ink)
        let fixed = D.Mark(geometry: .step(center: .init(x: 8, y: 8), value: 1), style: ink)
        var doc = try D(width: 40, height: 40)
        try doc.append(mark)
        try doc.append(fixed)
        XCTAssertTrue(try doc.restyleVectorStroke(id: mark.id, width: 9, pattern: .dotted))
        let expected = D.Mark(id: mark.id, geometry: geometry, style: changed)
        XCTAssertEqual(doc.marks, [expected, fixed])
        doc.undo()
        XCTAssertEqual(doc.marks, [mark, fixed])
        XCTAssertFalse(try doc.restyleVectorStroke(id: mark.id, width: .nan, pattern: .dotted))
        XCTAssertFalse(try doc.restyleVectorStroke(id: fixed.id, width: 9, pattern: .dotted))
        XCTAssertFalse(try doc.restyleVectorStroke(id: mark.id, width: 1, pattern: .solid))
        XCTAssertTrue(doc.canRedo)
        doc.redo()
        XCTAssertEqual(doc.marks, [expected, fixed])
    }
}
