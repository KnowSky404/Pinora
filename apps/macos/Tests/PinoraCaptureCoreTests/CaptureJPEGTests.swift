import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers
import XCTest
@testable import PinoraCaptureCore

final class CaptureJPEGTests: XCTestCase {
    func testDefaultJPEGIsSingleFrameAtOriginalPixelSize() throws {
        let image = try makeRGBAFixture()
        let data = try XCTUnwrap(CaptureJPEG.encode(from: image))
        XCTAssertEqual(Array(data.prefix(2)), [0xff, 0xd8])
        let source = try XCTUnwrap(CGImageSourceCreateWithData(data as CFData, nil))
        XCTAssertEqual(CGImageSourceGetType(source) as String?, UTType.jpeg.identifier)
        XCTAssertEqual(CGImageSourceGetCount(source), 1)
        let decoded = try XCTUnwrap(CGImageSourceCreateImageAtIndex(source, 0, nil))
        XCTAssertEqual(decoded.width, image.width)
        XCTAssertEqual(decoded.height, image.height)
    }

    func testJPEGCompositesTransparentAndSemitransparentPixelsOverWhite() throws {
        let data = try XCTUnwrap(CaptureJPEG.encode(from: makeRGBAFixture(), quality: 100))
        let source = try XCTUnwrap(CGImageSourceCreateWithData(data as CFData, nil))
        let decoded = try XCTUnwrap(CGImageSourceCreateImageAtIndex(source, 0, nil))
        // Sample well inside 32-pixel bands to avoid JPEG block/chroma boundary effects.
        for (x, expected) in [(16, [255, 255, 255]), (48, [127, 127, 255]), (80, [32, 120, 56])] {
            let actual = try sampleRGB(from: decoded, x: x, y: 16)
            for (channel, target) in zip(actual, expected) {
                XCTAssertLessThanOrEqual(abs(Int(channel) - target), 12, "JPEG sample at x=\(x)")
            }
        }
    }

    func testJPEGQualityMatchesWindowsRangeAndDefault() throws {
        let image = try makeRGBAFixture()
        XCTAssertEqual(CaptureJPEG.defaultQuality, 90)
        XCTAssertEqual(CaptureJPEG.compressionQuality(for: 1), 0.01)
        XCTAssertEqual(CaptureJPEG.compressionQuality(for: 90), 0.9)
        XCTAssertEqual(CaptureJPEG.compressionQuality(for: 100), 1)
        XCTAssertNotNil(CaptureJPEG.encode(from: image, quality: 1))
        XCTAssertNil(CaptureJPEG.encode(from: image, quality: 0))
        XCTAssertNil(CaptureJPEG.encode(from: image, quality: 101))
    }

    func testDimensionsAreBoundedWithoutAllocatingAnImage() {
        XCTAssertTrue(CaptureJPEG.supportsDimensions(width: 8_000, height: 6_000))
        XCTAssertTrue(CaptureJPEG.supportsDimensions(width: 6_000, height: 8_000))
        XCTAssertFalse(CaptureJPEG.supportsDimensions(width: 8_001, height: 6_000))
        XCTAssertFalse(CaptureJPEG.supportsDimensions(width: 65_536, height: 1))
        XCTAssertFalse(CaptureJPEG.supportsDimensions(width: 1, height: 0))
        XCTAssertFalse(CaptureJPEG.supportsDimensions(width: Int.max, height: Int.max))
    }

    func testAlreadyCroppedPNGTranscodesAtNativeSizeAndRejectsOtherInputs() throws {
        let raster = try makeRGBAFixture()
        let crop = CGRect(x: 32, y: 0, width: 32, height: 32)
        let png = try XCTUnwrap(CaptureImage.png(from: raster, crop: crop))
        let jpeg = try XCTUnwrap(CaptureJPEG.encode(fromPNG: png))
        let source = try XCTUnwrap(CGImageSourceCreateWithData(jpeg as CFData, nil))
        XCTAssertEqual(CGImageSourceGetType(source) as String?, UTType.jpeg.identifier)
        let image = try XCTUnwrap(CGImageSourceCreateImageAtIndex(source, 0, nil))
        XCTAssertEqual(image.width, 32)
        XCTAssertEqual(image.height, 32)
        XCTAssertNil(CaptureJPEG.encode(fromPNG: jpeg))
        XCTAssertNil(CaptureJPEG.encode(fromPNG: Data([0, 1, 2])))
    }

    private func makeRGBAFixture() throws -> CGImage {
        let width = 96
        let height = 32
        let bands: [[UInt8]] = [[255, 0, 0, 0], [0, 0, 255, 128], [32, 120, 56, 255]]
        var bytes = Data()
        for _ in 0..<height {
            for x in 0..<width { bytes.append(contentsOf: bands[x / 32]) }
        }
        let space = try XCTUnwrap(CGColorSpace(name: CGColorSpace.sRGB))
        let provider = try XCTUnwrap(CGDataProvider(data: bytes as CFData))
        return try XCTUnwrap(CGImage(
            width: width, height: height, bitsPerComponent: 8, bitsPerPixel: 32,
            bytesPerRow: width * 4, space: space,
            bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.last.rawValue),
            provider: provider, decode: nil, shouldInterpolate: false, intent: .defaultIntent
        ))
    }

    private func sampleRGB(from image: CGImage, x: Int, y: Int) throws -> [UInt8] {
        let pixel = try XCTUnwrap(image.cropping(to: CGRect(x: x, y: y, width: 1, height: 1)))
        let space = try XCTUnwrap(CGColorSpace(name: CGColorSpace.sRGB))
        var bytes = [UInt8](repeating: 0, count: 4)
        try bytes.withUnsafeMutableBytes { (buffer: UnsafeMutableRawBufferPointer) in
            let context = try XCTUnwrap(CGContext(
                data: buffer.baseAddress, width: 1, height: 1, bitsPerComponent: 8,
                bytesPerRow: 4, space: space,
                bitmapInfo: CGBitmapInfo.byteOrder32Big.rawValue | CGImageAlphaInfo.noneSkipLast.rawValue
            ))
            context.draw(pixel, in: CGRect(x: 0, y: 0, width: 1, height: 1))
            context.flush()
        }
        return Array(bytes.prefix(3))
    }
}
