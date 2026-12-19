import CoreGraphics
import Foundation
import XCTest
@testable import PinoraCaptureCore

final class AnnotationStepResizeTests: XCTestCase {
    private typealias D = AnnotationDocument

    private func style(_ width: Double) -> D.Style {
        .init(red: 18, green: 60, blue: 175, alpha: 190, strokeWidth: width, linePattern: .dotted)
    }

    func testResizeTargetsOneOverlappingSeriesAndPreservesNumbering() throws {
        var doc = try D(width: 240, height: 100)
        let center = D.Point(x: 48.5, y: 50)
        let geometry = D.Geometry.step(center: center, value: 3, series: .a, caption: "  下一步 👩‍💻  ")
        let selected = D.Mark(geometry: geometry, style: style(1))
        let top = D.Mark(geometry: .step(center: center, value: 3, series: .b), style: style(4))
        try doc.append(selected)
        try doc.append(top)
        var session = AnnotationDraftSession(document: doc)
        XCTAssertTrue(session.resizeCommittedStep(id: selected.id, strokeWidth: 16))
        let enlarged = D.Mark(id: selected.id, geometry: geometry, style: style(16))
        XCTAssertEqual(session.document.marks, [enlarged, top])
        XCTAssertEqual(session.document.nextStepValue(in: .a), 4)
        XCTAssertEqual(session.document.nextStepValue(in: .b), 4)
        session.undo()
        XCTAssertEqual(session.document.marks, [selected, top])
        session.redo()
        XCTAssertEqual(session.document.marks, [enlarged, top])
        XCTAssertTrue(session.resizeCommittedStep(id: selected.id, strokeWidth: 1))
        XCTAssertEqual(session.document.marks, [selected, top])
    }

    func testRejectedWidthsTargetsAndActiveDraftPreserveRedo() throws {
        var doc = try D(width: 120, height: 80)
        let step = D.Mark(geometry: .step(center: .init(x: 60, y: 40), value: 1), style: style(4))
        let text = D.Mark(geometry: .text(anchor: .init(x: 3, y: 3), plain: "Hi"), style: style(4))
        let line = D.Mark(geometry: .line(from: .init(x: 2, y: 2), to: .init(x: 8, y: 8)), style: style(4))
        for mark in [step, text, line] { try doc.append(mark) }
        var session = AnnotationDraftSession(document: doc)
        XCTAssertTrue(session.resizeCommittedStep(id: step.id, strokeWidth: 9))
        let after = session.document.marks
        session.undo()
        for width in [0, 4, 17] {
            XCTAssertFalse(session.resizeCommittedStep(id: step.id, strokeWidth: width))
        }
        for id in [UUID(), text.id, line.id] {
            XCTAssertFalse(session.resizeCommittedStep(id: id, strokeWidth: 9))
        }
        XCTAssertFalse(session.resizeCommittedText(id: step.id, strokeWidth: 9))
        let viewport = try XCTUnwrap(AnnotationDraftSession.Viewport(x: 0, y: 0, width: 120, height: 80))
        XCTAssertTrue(session.begin(.line, style: style(2), at: .init(x: 3, y: 3), in: viewport))
        XCTAssertFalse(session.resizeCommittedStep(id: step.id, strokeWidth: 9))
        XCTAssertTrue(session.isDrawing)
        XCTAssertEqual(session.document.marks, doc.marks)
        session.cancel()
        session.redo()
        XCTAssertEqual(session.document.marks, after)
    }

    func testMarkerAndCaptionGrowTogetherAndMatchDirectRendering() throws {
        XCTAssertEqual(AnnotationStepAppearance.pointSize(strokeWidth: 1), 15)
        XCTAssertEqual(AnnotationStepAppearance.pointSize(strokeWidth: 16), 30)
        let space = try XCTUnwrap(CGColorSpace(name: CGColorSpace.sRGB))
        let bitmap = CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.premultipliedLast.rawValue
        let context = try XCTUnwrap(CGContext(data: nil, width: 320, height: 120, bitsPerComponent: 8,
                                              bytesPerRow: 1280, space: space, bitmapInfo: bitmap))
        let source = try XCTUnwrap(context.makeImage())
        func pixels(_ doc: D) throws -> Data {
            let image = try AnnotationRenderer.flatten(doc, over: source)
            return try XCTUnwrap(image.dataProvider?.data) as Data
        }
        func covered(_ data: Data, columns: Range<Int>) -> Int {
            var count = 0
            for row in 0..<120 {
                for x in columns where data[(row * 320 + x) * 4 + 3] > 0 { count += 1 }
            }
            return count
        }
        let geometry = D.Geometry.step(center: .init(x: 60, y: 60), value: 1, series: .a, caption: "Next")
        let step = D.Mark(geometry: geometry, style: style(1))
        var doc = try D(width: 320, height: 120)
        try doc.append(step)
        let small = try pixels(doc)
        XCTAssertTrue(try doc.resizeStep(id: step.id, strokeWidth: 16))
        var reference = try D(width: 320, height: 120)
        try reference.append(.init(geometry: geometry, style: style(16)))
        let large = try pixels(doc)
        XCTAssertEqual(large, try pixels(reference))
        // Isolate the left half of the circle and the caption beyond the circle.
        for columns in [0..<60, 100..<320] {
            XCTAssertGreaterThan(covered(large, columns: columns), covered(small, columns: columns))
        }
        doc.undo()
        XCTAssertEqual(try pixels(doc), small)
        doc.redo()
        XCTAssertEqual(try pixels(doc), large)
    }
}
