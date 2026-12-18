import Foundation
import XCTest
@testable import PinoraCaptureCore

final class AboutMetadataTests: XCTestCase {
    func testReadsVersionAndBuildIndependently() {
        let value = AboutMetadata(info: ["CFBundleShortVersionString": "1.2.3-rc.1+build", "CFBundleVersion": "42"])
        XCTAssertEqual(value.version, "1.2.3-rc.1+build")
        XCTAssertEqual(value.build, "42")
        let unbundled = AboutMetadata(info: [:])
        XCTAssertNil(unbundled.version)
        XCTAssertNil(unbundled.build)
    }

    func testDoesNotEchoMalformedBundleValues() {
        for bad in [47, "", "1.2\nInjected", "1.2 /path", String(repeating: "1", count: 65)] as [Any] {
            let value = AboutMetadata(info: ["CFBundleShortVersionString": bad, "CFBundleVersion": "7.2"])
            XCTAssertNil(value.version)
            XCTAssertEqual(value.build, "7.2")
        }
    }
}
