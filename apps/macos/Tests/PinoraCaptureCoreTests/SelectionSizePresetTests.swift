import Foundation
import XCTest
@testable import PinoraCaptureCore

final class SelectionSizePresetTests: XCTestCase {
    func testCentersOrClampsWithoutResizingPreset() {
        let screen = CGSize(width: 2200, height: 1400)
        XCTAssertEqual(SelectionSizePreset.hd.crop(centeredOn: CGRect(x: 1000, y: 600, width: 201, height: 101), within: screen),
                       CGRect(x: 460, y: 290, width: 1280, height: 720))
        XCTAssertEqual(SelectionSizePreset.fullHD.crop(centeredOn: CGRect(x: 2199, y: 1399, width: 1, height: 1), within: screen),
                       CGRect(x: 280, y: 320, width: 1920, height: 1080))
        XCTAssertEqual(SelectionSizePreset.square.crop(centeredOn: CGRect(x: 0, y: 0, width: 1, height: 1), within: screen),
                       CGRect(x: 0, y: 0, width: 512, height: 512))
    }

    func testNonIntegerScaleRoundTripsThroughActualCrop() throws {
        let image = CGSize(width: 2200, height: 1400)
        let view = CGRect(x: 0, y: 0, width: 1311.75, height: 703.125)
        for selection in [CGRect(x: 900, y: 500, width: 87, height: 75),
                          CGRect(x: 2199, y: 1399, width: 1, height: 1)] {
            for preset in SelectionSizePreset.allCases {
                let target = try XCTUnwrap(preset.crop(centeredOn: selection, within: image))
                let box = try XCTUnwrap(KeyboardSelectionResize.viewBox(for: target, in: view, image: image))
                XCTAssertEqual(CaptureImage.pixelCrop(from: box.origin, to: CGPoint(x: box.maxX, y: box.maxY),
                                                      displaySize: view.size, imageWidth: 2200, imageHeight: 1400),
                               target)
            }
        }
    }

    func testRejectsUnavailableOrInvalidGeometry() {
        XCTAssertNil(SelectionSizePreset.hd.crop(centeredOn: CGRect(x: 0, y: 0, width: 1, height: 1),
                                                within: CGSize(width: 1279, height: 720)))
        for selection in [CGRect.zero, CGRect(x: -1, y: 0, width: 2, height: 2), CGRect(x: 0.25, y: 0, width: 1, height: 1)] {
            XCTAssertNil(SelectionSizePreset.square.crop(centeredOn: selection, within: CGSize(width: 512, height: 512)))
        }
    }
}
