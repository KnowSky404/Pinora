import CoreGraphics
import Foundation
import XCTest
@testable import PinoraCaptureCore

final class AnnotationStepRecolorTests: XCTestCase {
    private typealias D = AnnotationDocument
    private let old = D.Style(red: 8, green: 20, blue: 80, alpha: 190, strokeWidth: 5, linePattern: .dashed)
    private let ink = D.Style(red: 255, green: 230, blue: 50, strokeWidth: 12)
    private let expected = D.Style(red: 255, green: 230, blue: 50, alpha: 190, strokeWidth: 5, linePattern: .dashed)

    func testOnlySelectedSeriesChangesColorInOneEdit() throws {
        var doc = try D(width: 240, height: 120)
        let center = D.Point(x: 60.5, y: 55)
        let step = D.Mark(geometry: .step(center: center, value: 3, series: .a, caption: "  下一步 👩‍💻  "), style: old)
        let top = D.Mark(geometry: .step(center: center, value: 3, series: .b), style: old)
        try doc.append(step)
        try doc.append(top)
        var session = AnnotationDraftSession(document: doc)
        XCTAssertTrue(session.recolorCommittedStep(id: step.id, color: ink))
        let changed = D.Mark(id: step.id, geometry: step.geometry, style: expected)
        XCTAssertEqual(session.document.marks, [changed, top])
        XCTAssertEqual(session.document.nextStepValue(in: .a), 4)
        XCTAssertEqual(session.document.nextStepValue(in: .b), 4)
        XCTAssertEqual(session.document.nextStepValue, 1)
        session.undo()
        XCTAssertEqual(session.document.marks, [step, top])
        session.redo()
        XCTAssertEqual(session.document.marks, [changed, top])
    }

    func testRejectedChangesPreserveDraftAndRedo() throws {
        var doc = try D(width: 160, height: 100)
        let step = D.Mark(geometry: .step(center: .init(x: 40, y: 40), value: 1), style: old)
        let label = D.Mark(geometry: .text(anchor: .init(x: 3, y: 4), plain: "Hi"), style: old)
        let line = D.Mark(geometry: .line(from: .init(x: 2, y: 2), to: .init(x: 8, y: 8)), style: old)
        for mark in [step, label, line] { try doc.append(mark) }
        var session = AnnotationDraftSession(document: doc)
        XCTAssertTrue(session.recolorCommittedStep(id: step.id, color: ink))
        let after = session.document.marks
        session.undo()
        for id in [UUID(), label.id, line.id] {
            XCTAssertFalse(session.recolorCommittedStep(id: id, color: ink))
        }
        let sameRGB = D.Style(red: 8, green: 20, blue: 80, strokeWidth: 1)
        XCTAssertFalse(session.recolorCommittedStep(id: step.id, color: sameRGB))
        XCTAssertFalse(session.recolorCommittedText(id: step.id, color: ink))
        XCTAssertFalse(session.recolorCommittedVectorMark(id: step.id, color: ink))
        let viewport = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 160, height: 100))
        XCTAssertTrue(session.begin(.line, style: old, at: .init(x: 3, y: 3), in: viewport))
        XCTAssertFalse(session.recolorCommittedStep(id: step.id, color: ink))
        XCTAssertTrue(session.isDrawing)
        XCTAssertEqual(session.document.marks, doc.marks)
        session.cancel()
        session.redo()
        XCTAssertEqual(session.document.marks, after)
    }

    func testCaptionAndMarkerMatchDirectRenderingWithUpdatedContrast() throws {
        let space = try XCTUnwrap(CGColorSpace(name: CGColorSpace.sRGB))
        let bitmap = CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue
        let context = try XCTUnwrap(CGContext(data: nil, width: 240, height: 100, bitsPerComponent: 8,
                                              bytesPerRow: 960, space: space, bitmapInfo: bitmap))
        let source = try XCTUnwrap(context.makeImage())
        func pixels(_ doc: D) throws -> Data {
            let image = try AnnotationRenderer.flatten(doc, over: source)
            return try XCTUnwrap(image.dataProvider?.data) as Data
        }
        let geometry = D.Geometry.step(center: .init(x: 40, y: 50), value: 1, series: .a, caption: "Next")
        var reference = try D(width: 240, height: 100)
        try reference.append(.init(geometry: geometry, style: expected))
        var doc = try D(width: 240, height: 100)
        let step = D.Mark(geometry: geometry, style: old)
        try doc.append(step)
        let before = try pixels(doc)
        XCTAssertTrue(try doc.recolorStep(id: step.id, color: ink))
        XCTAssertFalse(AnnotationStepAppearance.usesDarkInk(style: old))
        XCTAssertTrue(AnnotationStepAppearance.usesDarkInk(style: try XCTUnwrap(doc.marks.first).style))
        let after = try pixels(doc)
        XCTAssertEqual(after, try pixels(reference))
        // The circle ends before x=80. Check both it and the separate caption.
        for columns in [0..<64, 80..<240] {
            XCTAssertTrue((0..<100).contains { row in
                let start = row * 960 + columns.lowerBound * 4
                let end = row * 960 + columns.upperBound * 4
                return before[start..<end] != after[start..<end]
            })
        }
        doc.undo()
        XCTAssertEqual(try pixels(doc), before)
        doc.redo()
        XCTAssertEqual(try pixels(doc), after)
    }
}
