import Foundation
import XCTest
@testable import PinoraCaptureCore

final class KeyboardSelectionResizeTests: XCTestCase {
    private let image = CGRect(x: 0, y: 0, width: 317, height: 207)
    private let view = CGRect(x: 0, y: 0, width: 165.5, height: 103.25)

    func testWindowsContractMovesOnlyNamedEdgeAndReverses() throws {
        let start = CGRect(x: 30, y: 40, width: 50, height: 60)
        let edges: [(KeyboardSelectionResize.Edge, CGRect)] = [
            (.left, CGRect(x: 29, y: 40, width: 51, height: 60)),
            (.right, CGRect(x: 30, y: 40, width: 51, height: 60)),
            (.top, CGRect(x: 30, y: 39, width: 50, height: 61)),
            (.bottom, CGRect(x: 30, y: 40, width: 50, height: 61))
        ]
        for (edge, expected) in edges {
            let grown = try XCTUnwrap(KeyboardSelectionResize.target(start, edge: edge, shrinking: false, within: image))
            XCTAssertEqual(grown, expected)
            XCTAssertEqual(KeyboardSelectionResize.target(grown, edge: edge, shrinking: true, within: image), start)
        }
    }

    func testOnePixelMinimumAndEachImageBoundary() {
        let one = CGRect(x: 2, y: 2, width: 1, height: 1)
        for edge: KeyboardSelectionResize.Edge in [.left, .right, .top, .bottom] {
            XCTAssertNil(KeyboardSelectionResize.target(one, edge: edge, shrinking: true, within: image))
            XCTAssertNil(KeyboardSelectionResize.target(image, edge: edge, shrinking: false, within: image))
        }
    }

    func testFractionalScaleRepeatedRoundTripsThroughActualCrop() throws {
        let original = CGRect(x: 100, y: 60, width: 1, height: 31)
        for edge: KeyboardSelectionResize.Edge in [.left, .right, .top, .bottom] {
            var current = original
            for _ in 0..<12 {
                for shrinking in [false, true] {
                    let wanted = try XCTUnwrap(KeyboardSelectionResize.target(current, edge: edge,
                                                                               shrinking: shrinking, within: image))
                    let box = try XCTUnwrap(KeyboardSelectionResize.viewBox(for: wanted, in: view, image: image.size))
                    current = try XCTUnwrap(CaptureImage.pixelCrop(from: box.origin,
                                                                  to: CGPoint(x: box.maxX, y: box.maxY),
                                                                  displaySize: view.size, imageWidth: Int(image.width),
                                                                  imageHeight: Int(image.height)))
                    XCTAssertEqual(current, wanted)
                }
            }
            XCTAssertEqual(current, original)
        }
    }
}
