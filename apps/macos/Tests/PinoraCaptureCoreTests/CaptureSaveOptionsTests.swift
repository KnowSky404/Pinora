import Foundation
import XCTest
@testable import PinoraCaptureCore

final class CaptureSaveOptionsTests: XCTestCase {
    func testJPEGDefaultsAndKeepsExactExplicitQuality() {
        XCTAssertEqual(CaptureSaveOptions(format: .jpeg), .jpeg(quality: 90))
        XCTAssertEqual(CaptureSaveOptions(format: .jpeg, jpegQuality: 1), .jpeg(quality: 1))
        XCTAssertEqual(CaptureSaveOptions(format: .jpeg, jpegQuality: 100), .jpeg(quality: 100))
        XCTAssertNil(CaptureSaveOptions(format: .jpeg, jpegQuality: 0))
        XCTAssertNil(CaptureSaveOptions(format: .jpeg, jpegQuality: 101))
    }

    func testPNGDoesNotReadJPEGQualityOrChangeDestinationContract() throws {
        let png = try XCTUnwrap(CaptureSaveOptions(format: .png, jpegQuality: 0))
        let jpeg = try XCTUnwrap(CaptureSaveOptions(format: .jpeg, jpegQuality: 17))
        XCTAssertEqual(png, .png)
        XCTAssertTrue(png.format.acceptsDestination(URL(fileURLWithPath: "/synthetic/crop.png")))
        XCTAssertFalse(jpeg.format.acceptsDestination(URL(fileURLWithPath: "/synthetic/crop.png")))
        XCTAssertTrue(jpeg.format.acceptsDestination(URL(fileURLWithPath: "/synthetic/crop.jpeg")))
    }

    func testImageIOQualityConversionDoesNotClamp() {
        XCTAssertEqual(CaptureSaveOptions.compressionQuality(for: 1), 0.01)
        XCTAssertEqual(CaptureSaveOptions.compressionQuality(for: 90), 0.90)
        XCTAssertEqual(CaptureSaveOptions.compressionQuality(for: 100), 1)
        XCTAssertNil(CaptureSaveOptions.compressionQuality(for: -1))
        XCTAssertNil(CaptureSaveOptions.compressionQuality(for: 101))
    }
}
