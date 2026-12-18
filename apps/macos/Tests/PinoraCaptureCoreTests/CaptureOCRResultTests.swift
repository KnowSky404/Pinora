import XCTest
@testable import PinoraCaptureCore

final class CaptureOCRResultTests: XCTestCase {
    func testTrimsIndividualLinesAndKeepsOrder() {
        let result = CaptureOCRResult.assemble(["  Hello ", "\n", "西安 123", " A,  B "])
        XCTAssertEqual(result.text, "Hello\n西安 123\nA,  B")
        XCTAssertFalse(result.truncated)
    }

    func testBoundsUTF8AndLineCountAndMarksTruncation() {
        let lines = Array(repeating: "行", count: 513)
        let many = CaptureOCRResult.assemble(lines)
        XCTAssertEqual(many.text.split(separator: "\n").count, 512)
        XCTAssertTrue(many.truncated)
        let large = CaptureOCRResult.assemble(["valid", String(repeating: "西", count: 24_000)])
        XCTAssertEqual(large.text, "valid")
        XCTAssertTrue(large.truncated)
    }

    func testLanguageUsesAvailableModelsInPreferredOrder() {
        XCTAssertEqual(CaptureOCRResult.languages(preferred: ["zh-CN"], supported: ["en-US", "zh-Hans"]), ["zh-Hans", "en-US"])
        XCTAssertEqual(CaptureOCRResult.languages(preferred: ["en-US"], supported: ["zh-Hans"]), ["zh-Hans"])
        XCTAssertEqual(CaptureOCRResult.languages(preferred: ["fr"], supported: ["fr-FR"]), [])
    }
}
