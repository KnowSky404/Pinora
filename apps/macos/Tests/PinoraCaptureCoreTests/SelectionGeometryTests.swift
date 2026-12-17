import CoreGraphics
import XCTest
import PinoraCaptureCore

final class SelectionGeometryTests: XCTestCase {
    private let geometry = SelectionGeometry(bounds: CGRect(x: 0, y: 0, width: 300, height: 200),
                                             imageWidth: 300, imageHeight: 200)

    func testReverseDrawClipsAndConvertsAtNormalAndRetinaScale() {
        let start = CGPoint(x: 50.5, y: 40.5)
        let box = geometry.update(geometry.begin(at: start, selection: nil), to: CGPoint(x: -30, y: -4))
        XCTAssertEqual(box, CGRect(x: 0, y: 0, width: 50.5, height: 40.5))
        XCTAssertTrue(geometry.isValid(box))
        for (scale, expected) in [(1, CGRect(x: 0, y: 0, width: 51, height: 41)),
                                  (2, CGRect(x: 0, y: 0, width: 101, height: 81))] {
            XCTAssertEqual(CaptureImage.pixelCrop(from: box.origin, to: CGPoint(x: box.maxX, y: box.maxY),
                                                   displaySize: geometry.bounds.size,
                                                   imageWidth: 300 * scale, imageHeight: 200 * scale), expected)
        }
    }

    func testMoveClampsWithoutShrinkingAndConvertsAtRetinaScale() {
        let box = CGRect(x: 25, y: 40, width: 100, height: 80)
        let drag = geometry.begin(at: CGPoint(x: 80, y: 80), selection: box)
        let moved = geometry.update(drag, to: CGPoint(x: 500, y: -50))
        XCTAssertEqual(moved, CGRect(x: 200, y: 0, width: 100, height: 80))
        XCTAssertEqual(CaptureImage.pixelCrop(from: moved.origin, to: CGPoint(x: moved.maxX, y: moved.maxY),
                                               displaySize: geometry.bounds.size, imageWidth: 600, imageHeight: 400),
                       CGRect(x: 400, y: 0, width: 200, height: 160))
    }

    func testResizingPreservesInitialGrabOffsetClipsAndDoesNotInvert() {
        let box = CGRect(x: 30, y: 50, width: 90, height: 80)
        let grab = CGPoint(x: 33, y: 51)
        let drag = geometry.begin(at: grab, selection: box)
        XCTAssertEqual(geometry.update(drag, to: grab), box)
        XCTAssertEqual(geometry.update(drag, to: CGPoint(x: -20, y: -10)), CGRect(x: 0, y: 0, width: 120, height: 130))
        XCTAssertEqual(geometry.update(drag, to: CGPoint(x: 290, y: 190)),
                       CGRect(x: 119, y: 129, width: 1, height: 1))
    }

    func testOutsideClickCannotProduceValidSelection() {
        let outside = CGPoint(x: 190, y: 190)
        let drag = geometry.begin(at: outside, selection: CGRect(x: 30, y: 50, width: 90, height: 80))
        XCTAssertFalse(geometry.isValid(geometry.update(drag, to: outside)))
        XCTAssertFalse(geometry.isValid(geometry.update(drag, to: CGPoint(x: 190, y: 195))))
        XCTAssertTrue(geometry.isValid(geometry.update(drag, to: CGPoint(x: 195, y: 195))))
    }

    func testSmallSelectionCenterCanStillMove() {
        let box = CGRect(x: 30, y: 50, width: 4, height: 4)
        let drag = geometry.begin(at: CGPoint(x: 32, y: 52), selection: box)
        XCTAssertEqual(geometry.update(drag, to: CGPoint(x: 33, y: 54)), box.offsetBy(dx: 1, dy: 2))
    }

    func testAlignedHalfPointRetinaRedrawProducesExactlyOnePixel() {
        let retina = SelectionGeometry(bounds: geometry.bounds, imageWidth: 600, imageHeight: 400)
        let previous = CGRect(x: 20, y: 20, width: 100, height: 60)
        let start = CGPoint(x: 200.5, y: 150)
        let end = CGPoint(x: 200, y: 150.5)
        for existing in [nil, previous] {
            let redraw = retina.begin(at: start, selection: existing)
            XCTAssertFalse(retina.isValid(retina.update(redraw, to: start)))
            let box = retina.update(redraw, to: end)
            XCTAssertTrue(retina.isValid(box))
            XCTAssertEqual(CaptureImage.pixelCrop(from: box.origin, to: CGPoint(x: box.maxX, y: box.maxY),
                                                   displaySize: retina.bounds.size, imageWidth: 600, imageHeight: 400),
                           CGRect(x: 400, y: 300, width: 1, height: 1))
        }
    }

    func testTinyHandleClickAndAxisMovementDoNotInflateOtherAxis() {
        let retina = SelectionGeometry(bounds: geometry.bounds, imageWidth: 600, imageHeight: 400)
        let box = CGRect(x: 30, y: 50, width: 0.25, height: 0.25)
        let drag = retina.begin(at: box.origin, selection: box)
        XCTAssertEqual(retina.update(drag, to: box.origin), box)
        XCTAssertEqual(retina.update(drag, to: CGPoint(x: 29.5, y: 50)),
                       CGRect(x: 29.5, y: 50, width: 0.75, height: 0.25))
    }

    func testNudgeUsesActualCapturePixelPitch() {
        let box = CGRect(x: 10, y: 10, width: 20, height: 20)
        let retina = SelectionGeometry(bounds: geometry.bounds, imageWidth: 600, imageHeight: 400)
        XCTAssertEqual(geometry.nudged(box, pixelsX: 1, pixelsY: -1), box.offsetBy(dx: 1, dy: -1))
        XCTAssertEqual(retina.nudged(box, pixelsX: 1, pixelsY: -1), box.offsetBy(dx: 0.5, dy: -0.5))
    }

}
