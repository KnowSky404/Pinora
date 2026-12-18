import Foundation

/// Pure filename planning. The file publisher must still claim candidates without replacing files.
public enum QuickSaveName {
    public static let defaultPattern = "Pinora_$yyyyMMddhhmmss$"
    public static let maximumSequence = 1_000

    public enum Format: String, Sendable {
        case png
        case jpeg
        case webp

        fileprivate var fileExtension: String { self == .jpeg ? "jpg" : rawValue }
    }

    public enum ValidationError: Error, Equatable {
        case invalidInput
        case unclosedField
        case unknownDateField
        case missingDateField
        case invalidName
        case reservedName
    }

    /// A single portable filename including the extension. Supply one timestamp and timezone for all retries.
    public static func render(
        _ pattern: String = defaultPattern, at date: Date, timeZone: TimeZone = .current,
        format: Format = .png, sequence: Int = 1
    ) throws -> String {
        guard (1...maximumSequence).contains(sequence),
              !pattern.isEmpty, pattern.utf8.count <= 480,
              date.timeIntervalSinceReferenceDate.isFinite else { throw ValidationError.invalidInput }
        let input = Array(pattern.utf8)
        var output: [UInt8] = []
        var fieldStart: Int?
        var numbered = false
        var fields: [(token: [UInt8], value: [UInt8])]?

        for index in input.indices {
            if input[index] != 36 { // "$" is a single byte in UTF-8.
                if fieldStart == nil { output.append(input[index]) }
                continue
            }

            if let start = fieldStart {
                let group = input[start..<index]
                if group.isEmpty {
                    output.append(36)
                } else if group.elementsEqual("seq".utf8) {
                    numbered = true
                    output.append(contentsOf: padded(sequence, to: 3).utf8)
                } else {
                    let replacements = try (fields ?? dateFields(at: date, timeZone: timeZone))
                    fields = replacements
                    try appendDate(group, fields: replacements, to: &output)
                }
                fieldStart = nil
            } else {
                fieldStart = index + 1
            }
        }

        guard fieldStart == nil else { throw ValidationError.unclosedField }
        try validateStem(output)
        var stem = String(decoding: output, as: UTF8.self)
        if !numbered && sequence > 1 { stem += "-\(sequence - 1)" }
        return stem + "." + format.fileExtension
    }

    private static func dateFields(at date: Date, timeZone: TimeZone) throws -> [(token: [UInt8], value: [UInt8])] {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = timeZone
        let parts = calendar.dateComponents([.era, .year, .month, .day, .hour, .minute, .second], from: date)
        guard parts.era == 1, let year = parts.year, (1...9999).contains(year),
              let month = parts.month, let day = parts.day, let hour = parts.hour,
              let minute = parts.minute, let second = parts.second else { throw ValidationError.invalidInput }
        return [
            ("yyyy", year, 4), ("yy", year % 100, 2), ("MM", month, 2), ("dd", day, 2),
            ("HH", hour, 2), ("hh", hour, 2), ("mm", minute, 2), ("ss", second, 2)
        ].map { (Array($0.0.utf8), Array(padded($0.1, to: $0.2).utf8)) }
    }

    private static func appendDate(
        _ group: ArraySlice<UInt8>, fields: [(token: [UInt8], value: [UInt8])], to output: inout [UInt8]
    ) throws {
        var index = group.startIndex
        var found = false
        while index < group.endIndex {
            let byte = group[index]
            if !(48...57).contains(byte) && !(65...90).contains(byte) && !(97...122).contains(byte) {
                output.append(byte)
                index += 1
                continue
            }
            guard let field = fields.first(where: { group[index...].starts(with: $0.token) }) else {
                throw ValidationError.unknownDateField
            }
            output.append(contentsOf: field.value)
            index += field.token.count
            found = true
        }
        guard found else { throw ValidationError.missingDateField }
    }

    private static func validateStem(_ output: [UInt8]) throws {
        let stem = String(decoding: output, as: UTF8.self)
        let forbidden = CharacterSet(charactersIn: "<>:\"/\\|?*")
        guard !output.isEmpty, output.count <= 240, output.last != 32, output.last != 46,
              !stem.unicodeScalars.contains(where: {
                  forbidden.contains($0) || $0.properties.generalCategory == .control
              }) else { throw ValidationError.invalidName }

        var first = Array(output.prefix { $0 != 46 }) // Portion before the first ".".
        while first.last == 32 { first.removeLast() }
        let base = String(decoding: first, as: UTF8.self).uppercased()
        let deviceNumber = base.last.map { "123456789¹²³".contains($0) } ?? false
        let numberedDevice = base.count == 4 && deviceNumber && (base.hasPrefix("COM") || base.hasPrefix("LPT"))
        if ["CON", "PRN", "AUX", "NUL", "CLOCK$", "CONIN$", "CONOUT$"].contains(base) || numberedDevice {
            throw ValidationError.reservedName
        }
    }

    private static func padded(_ number: Int, to width: Int) -> String {
        let digits = String(number)
        return String(repeating: "0", count: max(0, width - digits.count)) + digits
    }
}
