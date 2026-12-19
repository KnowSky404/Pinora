import XCTest

/// Test-only adaptation of Pinora.Core/WebpLossless.cs (introduced in 9d32c56).
/// Same BGRA8 straight-alpha channel contract and literal subset, fixture-size cap only.
private enum FixtureVP8L {
    static func encode(width: Int, height: Int, bgra: [UInt8]) -> [UInt8]? {
        guard (1...64).contains(width), (1...64).contains(height),
              bgra.count == width * height * 4 else { return nil }
        var bits = Bits()
        bits.put(0, 3) // No transforms, cache, or spatial entropy codes.
        var literals: [Int] = []
        for channel in [1, 2, 0, 3] {
            let first = bgra[channel]
            if stride(from: channel + 4, to: bgra.count, by: 4).allSatisfy({ bgra[$0] == first }) {
                bits.constant(first)
            } else {
                literals.append(channel)
                bits.put(0, 1)
                bits.put(8, 4)
                for index in 0..<12 { bits.put(index == 2 || index == 11 ? 1 : 0, 3) }
                bits.put(0, 1)
                for _ in 0..<32 { bits.put(255, 8) }
                if channel == 1 { bits.put(0, 24) }
            }
        }
        bits.constant(0) // Distance tree (no back-references).
        for offset in stride(from: 0, to: bgra.count, by: 4) {
            for channel in literals {
                let value = UInt32(bgra[offset + channel])
                var reversed: UInt32 = 0
                for bit in 0..<8 { reversed |= ((value >> bit) & 1) << (7 - bit) }
                bits.put(reversed, 8)
            }
        }
        if bits.count > 0 { bits.put(0, 8 - bits.count) }
        var chunk: [UInt8] = [0x2f]
        chunk += littleEndian(UInt32((width - 1) | ((height - 1) << 14) | (1 << 28)))
        chunk += bits.bytes
        let size = chunk.count
        if !size.isMultiple(of: 2) { chunk.append(0) }
        return Array("RIFF".utf8) + littleEndian(UInt32(12 + chunk.count))
            + Array("WEBPVP8L".utf8) + littleEndian(UInt32(size)) + chunk
    }

    private static func littleEndian(_ value: UInt32) -> [UInt8] {
        (0..<4).map { UInt8(truncatingIfNeeded: value >> ($0 * 8)) }
    }

    private struct Bits {
        var bytes: [UInt8] = []
        var count = 0
        private var word: UInt32 = 0

        mutating func constant(_ value: UInt8) {
            put(5, 3)
            put(UInt32(value), 8)
        }

        mutating func put(_ value: UInt32, _ width: Int) {
            word |= value << count
            count += width
            while count >= 8 {
                bytes.append(UInt8(truncatingIfNeeded: word))
                word >>= 8
                count -= 8
            }
        }
    }
}

final class VP8LFeasibilityTests: XCTestCase {
    func testConstantPixelAndAsymmetricAlphaMatchIndependentReferenceBytes() throws {
        // Reference bytes reproduced with a separate bit-list implementation of the Windows
        // subset and independently decoded as exact BGRA with FFmpeg. No decoder dependency here.
        let constant = try XCTUnwrap(FixtureVP8L.encode(width: 1, height: 1, bgra: [11, 22, 33, 255]))
        XCTAssertEqual(hex(constant), "524946461a000000574542505650384c0d0000002f00000010a84543bad0ff020000")

        let alpha = try XCTUnwrap(FixtureVP8L.encode(width: 2, height: 2, bgra: [
            11, 22, 33, 255, 99, 22, 44, 128,
            1, 22, 2, 0, 70, 22, 90, 255
        ]))
        XCTAssertEqual(hex(alpha),
            "5249464690000000574542505650384c840000002f01400010a8050402000010" +
            String(repeating: "ff", count: 32) + "1008000040fc" +
            String(repeating: "ff", count: 31) + "4320000000f1" +
            String(repeating: "ff", count: 31) + "5f0042e87f1ae3002040002db17f")
    }

    func testNoiseWorstCaseIsBoundedByRawBytesPlusSmallHeader() throws {
        let bgra = (0..<(64 * 64 * 4)).map { UInt8(truncatingIfNeeded: ($0 * 71) ^ ($0 / 4)) }
        let encoded = try XCTUnwrap(FixtureVP8L.encode(width: 64, height: 64, bgra: bgra))
        XCTAssertLessThanOrEqual(encoded.count, bgra.count + 256)
        XCTAssertNil(FixtureVP8L.encode(width: 65, height: 64, bgra: []))
    }

    private func hex(_ bytes: [UInt8]) -> String {
        let digits = Array("0123456789abcdef".utf8)
        return String(decoding: bytes.flatMap { [digits[Int($0 >> 4)], digits[Int($0 & 15)]] }, as: UTF8.self)
    }
}
