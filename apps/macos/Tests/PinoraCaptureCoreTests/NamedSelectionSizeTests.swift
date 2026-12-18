import Foundation
import XCTest
@testable import PinoraCaptureCore

final class NamedSelectionSizeTests: XCTestCase {
    func testEncodesOnlyNamedDimensionsAndCanClear() throws {
        let value = try XCTUnwrap(NamedSelectionSize(name: " 海报 ", width: 1200, height: 600))
        let data = try XCTUnwrap(NamedSelectionSize.encode([value]))
        let objects = try XCTUnwrap(JSONSerialization.jsonObject(with: data) as? [[String: Any]])
        let first = try XCTUnwrap(objects.first)
        XCTAssertEqual(Set(first.keys), ["name", "width", "height"])
        XCTAssertEqual(value.name, "海报")
        XCTAssertEqual(NamedSelectionSize.decode(data), [value])
        XCTAssertEqual(NamedSelectionSize.decode(NamedSelectionSize.encode([])), [])
    }

    func testRejectsMalformedNoncanonicalDuplicateAndOversizedValues() throws {
        XCTAssertNil(NamedSelectionSize(name: "x\ny", width: 1, height: 1))
        XCTAssertNil(NamedSelectionSize(name: String(repeating: "中", count: 22), width: 1, height: 1))
        for input in ["0","01","+1","3.0","8193"," 9","-1"] { XCTAssertNil(NamedSelectionSize.parsePixels(input)) }
        XCTAssertEqual(NamedSelectionSize.parsePixels("8192"), 8192)
        let entry = try XCTUnwrap(NamedSelectionSize(name: "One", width: 1, height: 1))
        XCTAssertNil(NamedSelectionSize.encode([entry, entry]))
        XCTAssertEqual(NamedSelectionSize.decode(Data("[{\"name\":\" padded \",\"width\":1,\"height\":1}]".utf8)), [])
        XCTAssertEqual(NamedSelectionSize.decode(Data(count: 4097)), [])
    }

    func testCustomSizeClampsWithoutFallbackOrRounding() throws {
        let entry = try XCTUnwrap(NamedSelectionSize(name: "Banner", width: 999, height: 100))
        let crop = CGRect(x: 999, y: 299, width: 1, height: 1)
        XCTAssertEqual(entry.crop(centeredOn: crop, within: CGSize(width: 1000, height: 300)),
                       CGRect(x: 1, y: 200, width: 999, height: 100))
        XCTAssertNil(entry.crop(centeredOn: crop, within: CGSize(width: 998, height: 300)))
    }
}
