import PinoraCaptureCore
import XCTest

final class AnnotationLinePatternTests: XCTestCase {
    func testPatternDefaultsAndPixelLengths() throws {
        XCTAssertEqual(AnnotationStrokeChoice.defaultStyle.linePattern, .solid)
        XCTAssertEqual(AnnotationDocument.LinePattern.solid.lengths(width: 4), [])
        XCTAssertEqual(AnnotationDocument.LinePattern.dashed.lengths(width: 4), [16, 12])
        XCTAssertEqual(AnnotationDocument.LinePattern.dotted.lengths(width: 4), [0.08, 8])
        XCTAssertEqual(AnnotationDocument.LinePattern.dotted.lengths(width: 1), [0.02, 3])
        let style = try XCTUnwrap(AnnotationStrokeChoice.Color.white.style(width: 3, linePattern: .dotted))
        XCTAssertEqual(style.linePattern, .dotted)
    }
}
