import Foundation

public struct AboutMetadata {
    public let version: String?
    public let build: String?

    public init(info: [String: Any]) {
        version = Self.label(info["CFBundleShortVersionString"])
        build = Self.label(info["CFBundleVersion"])
    }

    private static func label(_ value: Any?) -> String? {
        guard let text = value as? String, !text.isEmpty, text.utf8.count <= 64,
              text.utf8.allSatisfy({ (48...57).contains($0) || (65...90).contains($0) ||
                  (97...122).contains($0) || [43, 45, 46].contains($0) }),
              text.utf8.first.map({ (48...57).contains($0) }) == true else { return nil }
        return text
    }
}
