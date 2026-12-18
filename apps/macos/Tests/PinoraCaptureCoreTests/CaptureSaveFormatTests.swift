import Foundation
import XCTest
@testable import PinoraCaptureCore

final class CaptureSaveFormatTests: XCTestCase {
    func testMatchesSelectedCodecAndAcceptsCommonJPEGAliases() {
        XCTAssertTrue(CaptureSaveFormat.png.acceptsDestination(URL(fileURLWithPath: "/tmp/Selected.PNG")))
        for suffix in ["jpg", "JPEG", "jpe"] {
            let url = URL(fileURLWithPath: "/tmp/file.name.\(suffix)")
            XCTAssertTrue(CaptureSaveFormat.jpeg.acceptsDestination(url))
            XCTAssertFalse(CaptureSaveFormat.png.acceptsDestination(url))
        }
    }

    func testRejectsMissingMisleadingAndNonFileExtensions() throws {
        for name in ["image", "image.png", "image.jpeg.exe"] {
            XCTAssertFalse(CaptureSaveFormat.jpeg.acceptsDestination(URL(fileURLWithPath: "/tmp/\(name)")))
        }
        XCTAssertFalse(CaptureSaveFormat.png.acceptsDestination(URL(fileURLWithPath: "/tmp/a.png", isDirectory: true)))
        let remote = try XCTUnwrap(URL(string: "https://example.test/image.png"))
        XCTAssertFalse(CaptureSaveFormat.png.acceptsDestination(remote))
    }
}
