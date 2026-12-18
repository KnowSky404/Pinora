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

    package static func languages(preferred: [String], supported: [String]) -> [String] {
        let chineseFirst = preferred.first?.lowercased().hasPrefix("zh") == true
        let wanted = chineseFirst ? ["zh-Hans", "en-US"] : ["en-US", "zh-Hans"]
        return wanted.filter { supported.contains($0) }
    }
}
