/// Adaptation of Pinora.Core/WebpLossless.cs (introduced in 9d32c56).
/// Same BGRA8 straight-alpha channel contract and literal subset.
public enum CaptureWebPLossless {
    public static let maximumAxis = 16_384
    public static let maximumPixels = 8_294_400
    public static let maximumEncodedBytes = maximumPixels * 4 + 256

    /// Consumes tightly packed, top-down straight-alpha BGRA8 without converting
    /// or copying the input. Cancellation discards the unexposed local result.
    public static func encode(width: Int, height: Int, bgra: [UInt8]) -> [UInt8]? {
        guard (1...maximumAxis).contains(width), (1...maximumAxis).contains(height),
              width <= maximumPixels / height,
              bgra.count == width * height * 4,
              !Task.isCancelled else { return nil }
        var bits = Bits()
        bits.bytes = Array("RIFF".utf8) + [0, 0, 0, 0] + Array("WEBPVP8L".utf8) + [0, 0, 0, 0, 0x2f]
        bits.bytes += littleEndian(UInt32((width - 1) | ((height - 1) << 14) | (1 << 28)))
        bits.put(0, 3) // No transforms, cache, or spatial entropy codes.
        var literals: [Int] = []
        for channel in [1, 2, 0, 3] {
            let first = bgra[channel]
            var constant = true
            for offset in stride(from: channel + 4, to: bgra.count, by: 4) {
                if (offset & 0xffff) < 4, Task.isCancelled { return nil }
                if bgra[offset] != first { constant = false; break }
            }
            if constant {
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
        if !literals.isEmpty {
            bits.bytes.reserveCapacity(width * height * literals.count + 256)
            for offset in stride(from: 0, to: bgra.count, by: 4) {
                if (offset & 0xffff) == 0, Task.isCancelled { return nil }
                for channel in literals { bits.put(reverse[Int(bgra[offset + channel])], 8) }
            }
        }
        if bits.count > 0 { bits.put(0, 8 - bits.count) }
        let payloadSize = bits.bytes.count - 20
        if !payloadSize.isMultiple(of: 2) { bits.bytes.append(0) }
        guard bits.bytes.count <= maximumEncodedBytes, !Task.isCancelled else { return nil }
        bits.bytes.replaceSubrange(4..<8, with: littleEndian(UInt32(bits.bytes.count - 8)))
        bits.bytes.replaceSubrange(16..<20, with: littleEndian(UInt32(payloadSize)))
        return bits.bytes
    }

    private static let reverse: [UInt32] = (0..<256).map { raw in
        let value = UInt32(raw)
        var reversed: UInt32 = 0
        for bit in 0..<8 { reversed |= ((value >> bit) & 1) << (7 - bit) }
        return reversed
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
