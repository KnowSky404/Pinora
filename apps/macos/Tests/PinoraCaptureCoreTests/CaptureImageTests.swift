import CoreGraphics
import Foundation
import ImageIO
import XCTest
@testable import PinoraCaptureCore

final class CaptureImageTests: XCTestCase {
    func testReverseRetinaDragRoundsOutward() {
        let crop = CaptureImage.pixelCrop(from: CGPoint(x: 15.1, y: 7.6), to: CGPoint(x: 10.4, y: 2.2),
                                          displaySize: CGSize(width: 100, height: 50), imageWidth: 200, imageHeight: 100)
        XCTAssertEqual(crop, CGRect(x: 20, y: 4, width: 11, height: 12))
    }

    func testAlignedRetinaEdgesDoNotIncludeAdjacentPixels() {
        let crop = CaptureImage.pixelCrop(from: CGPoint(x: 123, y: 123), to: CGPoint(x: 124, y: 124),
                                          displaySize: CGSize(width: 1920, height: 1080),
                                          imageWidth: 3840, imageHeight: 2160)
        XCTAssertEqual(crop, CGRect(x: 246, y: 246, width: 2, height: 2))
    }

    func testClippingUsesActualCapturedDimensions() {
        let crop = CaptureImage.pixelCrop(from: CGPoint(x: -25, y: 1), to: CGPoint(x: 999, y: 999),
                                          displaySize: CGSize(width: 100, height: 50), imageWidth: 151, imageHeight: 80)
        XCTAssertEqual(crop, CGRect(x: 0, y: 1, width: 151, height: 79))
    }

    func testClickOutsideAndNonFiniteFailClosed() {
        let size = CGSize(width: 100, height: 50)
        for (start, end) in [(CGPoint.zero, CGPoint.zero),
                             (CGPoint(x: -2, y: 1), CGPoint(x: -1, y: 5)),
                             (CGPoint(x: CGFloat.nan, y: 1), CGPoint(x: 5, y: 5))] {
            XCTAssertNil(CaptureImage.pixelCrop(from: start, to: end, displaySize: size, imageWidth: 200, imageHeight: 100))
        }
    }

    func testFullDisplaySelectionProducesExactFrozenRaster() throws {
        for (points, pixels) in [
            (CGSize(width: 1440, height: 900), CGSize(width: 2880, height: 1800)),
            (CGSize(width: 100.37, height: 50.81), CGSize(width: 151, height: 80))
        ] {
            let bounds = CGRect(origin: .zero, size: points)
            let box = try XCTUnwrap(CaptureImage.fullDisplaySelection(in: bounds,
                                                                      imageWidth: Int(pixels.width),
                                                                      imageHeight: Int(pixels.height)))
            XCTAssertEqual(box, bounds)
            XCTAssertEqual(CaptureImage.pixelCrop(from: box.origin, to: CGPoint(x: box.maxX, y: box.maxY),
                                                  displaySize: points, imageWidth: Int(pixels.width),
                                                  imageHeight: Int(pixels.height)),
                           CGRect(origin: .zero, size: pixels))
        }
    }

    func testFullDisplaySelectionRejectsInvalidLocalGeometry() {
        for bounds in [CGRect.zero, CGRect(x: 1, y: 0, width: 100, height: 50),
                       CGRect(x: 0, y: 0, width: CGFloat.infinity, height: 50)] {
            XCTAssertNil(CaptureImage.fullDisplaySelection(in: bounds, imageWidth: 200, imageHeight: 100))
        }
        XCTAssertNil(CaptureImage.fullDisplaySelection(in: CGRect(x: 0, y: 0, width: 100, height: 50),
                                                        imageWidth: 0, imageHeight: 100))
    }

    func testPNGCropsTopRowWithoutIncludingBottomRow() throws {
        let pixels: [UInt8] = [255, 0, 0, 255, 0, 255, 0, 255,
                               0, 0, 255, 255, 255, 255, 255, 255]
        let provider = try XCTUnwrap(CGDataProvider(data: Data(pixels) as CFData))
        let image = try XCTUnwrap(CGImage(width: 2, height: 2, bitsPerComponent: 8, bitsPerPixel: 32,
                                         bytesPerRow: 8, space: CGColorSpaceCreateDeviceRGB(),
                                         bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.last.rawValue),
                                         provider: provider, decode: nil, shouldInterpolate: false, intent: .defaultIntent))
        XCTAssertNil(CaptureImage.png(from: image, crop: CGRect(x: 0, y: 0, width: 3, height: 1)))
        let png = try XCTUnwrap(CaptureImage.png(from: image, crop: CGRect(x: 0, y: 0, width: 1, height: 1)))
        let source = try XCTUnwrap(CGImageSourceCreateWithData(png as CFData, nil))
        XCTAssertEqual(CGImageSourceGetType(source) as String?, "public.png")
        let decoded = try XCTUnwrap(CGImageSourceCreateImageAtIndex(source, 0, nil))
        XCTAssertEqual(decoded.width, 1)
        XCTAssertEqual(decoded.height, 1)
        let bytes = try XCTUnwrap(decoded.dataProvider?.data)
        XCTAssertGreaterThanOrEqual(CFDataGetLength(bytes), 3)
        XCTAssertEqual(Array(UnsafeBufferPointer(start: CFDataGetBytePtr(bytes), count: 3)), [255, 0, 0])
    }
}
