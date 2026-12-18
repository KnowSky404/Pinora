import XCTest
@testable import PinoraCaptureCore

final class CaptureQRResultTests: XCTestCase {
    func testPreservesLiteralURLsAndWhitespaceAndDeduplicates() {
        let link = "https://example.test/path?a=1&b=2"
        let plain = "  line1\nline2  "
        let result = CaptureOCRResult.assembleQR([link, plain, link, ""])
        XCTAssertEqual(result.text, link + "\n\n" + plain)
        XCTAssertFalse(result.truncated)
    }

    func testBoundsUniquePayloadsAndUTF8Bytes() {
        let tooLarge = String(repeating: "西", count: 1_400)
        let result = CaptureOCRResult.assembleQR([tooLarge, "keep"])
        XCTAssertTrue(result.truncated)
        XCTAssertEqual(result.text, "keep")
        let list = CaptureOCRResult.assembleQR((0..<40).map { "payload-\($0)" })
        XCTAssertTrue(list.truncated)
        XCTAssertEqual(list.text.components(separatedBy: "\n\n").count, 32)
        let long = CaptureOCRResult.assembleQR((0..<5).map { String(repeating: "a", count: 4_095) + String($0) })
        XCTAssertTrue(long.truncated)
        XCTAssertLessThanOrEqual(long.text.utf8.count, 16_384)
    }
}
