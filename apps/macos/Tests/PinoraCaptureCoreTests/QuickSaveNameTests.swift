import Foundation
import XCTest
@testable import PinoraCaptureCore

final class QuickSaveNameTests: XCTestCase {
    private let utc = TimeZone(secondsFromGMT: 0)!
    private let stamp = Date(timeIntervalSince1970: 1794589445) // 2026-11-13 17:04:05Z.

    func testWindowsReferenceTemplatesAndCollisionSequences() throws {
        let vectors: [(String, Int, String)] = [
            (QuickSaveName.defaultPattern, 1, "Pinora_20261113170405.png"),
            ("name.with.dots", 2, "name.with.dots-1.png"),
            ("$yyyy-MM-dd$_$yy$.$HH-mm-ss$.$hh$", 1, "2026-11-13_26.17-04-05.17.png"),
            ("留存.$$.$yyyy年MM月dd日$$seq$_%title%", 42, "留存.$.2026年11月13日042_%title%.png"),
            ("$$seq$$", 1_000, "$seq$-999.png"),
            ("$seq$", 1_000, "1000.png")
        ]
        for (input, number, expected) in vectors {
            XCTAssertEqual(try name(input, sequence: number), expected, input)
        }
    }

    func testUnsafeNamesFailBeforePublishing() {
        for input in ["", ".", "..", "末尾 ", "../test", "a\\b", "a:b", "AUX.txt", "cOn .etc",
                      "PRN", "COM1", "lpt9.a", "LPT³.png", "conout$$.txt", "unfinished$", "$yyy$", "$yyyy-02$",
                      "$---$", "$seq:1$", "x?y", "x\ny", String(repeating: "字", count: 81), "x\0y"] {
            XCTAssertThrowsError(try name(input, sequence: 1_000), input)
        }
        for sequence in [Int.min, 0, 1_001, Int.max] {
            XCTAssertThrowsError(try name("test", sequence: sequence))
        }
    }

    func testTimeZoneAndFormatAreExplicit() throws {
        let asia = try XCTUnwrap(TimeZone(secondsFromGMT: 8 * 60 * 60))
        XCTAssertEqual(try QuickSaveName.render(at: stamp, timeZone: asia, format: .jpeg), "Pinora_20261114010405.jpg")
        XCTAssertEqual(try QuickSaveName.render("plain", at: stamp, timeZone: utc, format: .webp), "plain.webp")
    }

    func testFullSequenceProvidesUniqueSingleComponentCandidates() throws {
        let implicit = try (1...QuickSaveName.maximumSequence).map { try name("a.txt", sequence: $0) }
        let explicit = try (1...QuickSaveName.maximumSequence).map { try name("prefix_$seq$", sequence: $0) }
        XCTAssertEqual(Set(implicit).count, 1_000)
        XCTAssertEqual(Set(explicit).count, 1_000)
        XCTAssertEqual(implicit.first, "a.txt.png")
        XCTAssertEqual(implicit.last, "a.txt-999.png")
        XCTAssertEqual(explicit.first, "prefix_001.png")
        XCTAssertEqual(explicit.last, "prefix_1000.png")
    }

    private func name(_ pattern: String, sequence: Int) throws -> String {
        try QuickSaveName.render(pattern, at: stamp, timeZone: utc, sequence: sequence)
    }
}
