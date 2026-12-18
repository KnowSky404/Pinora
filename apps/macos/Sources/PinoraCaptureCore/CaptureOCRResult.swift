import Foundation

package struct CaptureOCRResult: Equatable, Sendable {
    package let text: String
    package let truncated: Bool
    package static let maximumInputPixels = 16_000_000

    package static func assemble(_ lines: [String]) -> Self {
        var output = ""
        var bytes = 0
        var count = 0
        for raw in lines {
            let line = raw.trimmingCharacters(in: .whitespacesAndNewlines)
            if line.isEmpty { continue }
            let separator = count == 0 ? 0 : 1
            guard count < 512, line.utf8.count <= 65_536 - bytes - separator else {
                return .init(text: output, truncated: true)
            }
            if count != 0 { output.append("\n") }
            output.append(line)
            bytes += line.utf8.count + separator
            count += 1
        }
        return .init(text: output, truncated: false)
    }

    package static func assembleQR(_ payloads: [String]) -> Self {
        var seen: Set<Data> = []
        var accepted: [String] = []
        var bytes = 0
        var truncated = false
        for payload in payloads {
            let length = payload.utf8.count
            if length == 0 { continue }
            guard length <= 4_096 else {
                truncated = true
                continue
            }
            // Compare UTF-8 bytes, not canonically equivalent Swift strings.
            let key = Data(payload.utf8)
            if seen.contains(key) { continue }
            let separator = accepted.isEmpty ? 0 : 2
            guard accepted.count < 32, length <= 16_384 - bytes - separator else {
                truncated = true
                break
            }
            seen.insert(key)
            accepted.append(payload)
            bytes += length + separator
        }
        return .init(text: accepted.joined(separator: "\n\n"), truncated: truncated)
    }

    package static func languages(preferred: [String], supported: [String]) -> [String] {
        let chineseFirst = preferred.first?.lowercased().hasPrefix("zh") == true
        let wanted = chineseFirst ? ["zh-Hans", "en-US"] : ["en-US", "zh-Hans"]
        return wanted.filter { supported.contains($0) }
    }
}
