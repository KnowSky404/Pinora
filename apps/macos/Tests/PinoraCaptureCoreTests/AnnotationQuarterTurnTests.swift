import XCTest
@testable import PinoraCaptureCore

final class AnnotationQuarterTurnTests: XCTestCase {
    func testClockwiseRotationPreservesDirectionIdentityStyleAndLayer() throws {
        typealias D = AnnotationDocument
        let style = D.Style(red: 40, green: 70, blue: 80, strokeWidth: 3, linePattern: .dashed)
        for make in [D.Geometry.line, D.Geometry.arrow] {
            var document = try D(width: 100, height: 100)
            let original = D.Mark(geometry: make(.init(x: 10, y: 20), .init(x: 30, y: 20)), style: style)
            let later = D.Mark(geometry: .step(center: .init(x: 50, y: 50), value: 1), style: style)
            try document.append(original)
            try document.append(later)
            XCTAssertTrue(try document.rotateDirectedMarkClockwise(id: original.id))
            let rotated = D.Mark(id: original.id, geometry: make(.init(x: 20, y: 10), .init(x: 20, y: 30)), style: style)
            XCTAssertEqual(document.marks, [rotated, later])
            document.undo()
            XCTAssertEqual(document.marks, [original, later])
            document.redo()
            XCTAssertEqual(document.marks, [rotated, later])
        }
    }

    func testOutOfBoundsAndIncompatibleMarkDoNotChangeHistory() throws {
        typealias D = AnnotationDocument
        let style = D.Style(red: 1, green: 2, blue: 3, strokeWidth: 3)
        var d = try D(width: 100, height: 100)
        let edge = D.Mark(geometry: .arrow(from: .init(x: 10, y: 1), to: .init(x: 30, y: 1)), style: style)
        let step = D.Mark(geometry: .step(center: .init(x: 50, y: 50), value: 1), style: style)
        try d.append(edge)
        try d.append(step)
        d.undo()
        XCTAssertFalse(try d.rotateDirectedMarkClockwise(id: edge.id))
        XCTAssertTrue(d.canRedo)
        d.redo()
        XCTAssertFalse(try d.rotateDirectedMarkClockwise(id: step.id))
        XCTAssertEqual(d.marks, [edge, step])
    }
}
