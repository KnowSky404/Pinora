import Foundation

public struct NamedSelectionSize: Equatable, Codable {
    public static let maxCount = 8
    private static let maxBytes = 4096
    public let name: String
    public let width: Int
    public let height: Int

    public init?(name: String, width: Int, height: Int) {
        guard name.utf8.count <= 128, !name.unicodeScalars.contains(where: {
            switch $0.properties.generalCategory {
            case .control, .format, .lineSeparator, .paragraphSeparator: true
            default: false
            }
        }) else { return nil }
        let clean = name.trimmingCharacters(in: .whitespaces).precomposedStringWithCanonicalMapping
        guard !clean.isEmpty, clean.utf8.count <= 64, (1...8192).contains(width), (1...8192).contains(height) else {
            return nil
        }
        self.name = clean
        self.width = width
        self.height = height
    }

    public static func parsePixels(_ value: String) -> Int? {
        guard value.utf8.count <= 4, let parsed = Int(value), String(parsed) == value,
              (1...8192).contains(parsed) else { return nil }
        return parsed
    }

    public static func encode(_ presets: [Self]) -> Data? {
        guard valid(presets) else { return nil }
        return try? JSONEncoder().encode(presets)
    }

    public static func decode(_ data: Data?) -> [Self] {
        guard let data, data.count <= maxBytes,
              let entries = try? JSONDecoder().decode([Self].self, from: data), valid(entries) else { return [] }
        return entries
    }

    private static func valid(_ entries: [Self]) -> Bool {
        entries.count <= maxCount && Set(entries.map(\.name)).count == entries.count &&
            entries.allSatisfy { Self(name: $0.name, width: $0.width, height: $0.height) == $0 }
    }

    public var title: String { "\(name) · \(width) × \(height) px" }

    public func crop(centeredOn selection: CGRect, within image: CGSize) -> CGRect? {
        SelectionSizePreset.crop(size: CGSize(width: width, height: height), centeredOn: selection, within: image)
    }
}
