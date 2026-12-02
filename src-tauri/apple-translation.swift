import Darwin
import Foundation
import NaturalLanguage
import Translation

@main
struct PinoraAppleTranslation {
    static func main() async {
        let code = await run()
        if code != 0 { exit(code) }
    }

    private static func run() async -> Int32 {
        let arguments = CommandLine.arguments
        guard arguments.count == 2 else { return 2 }
        do {
            let input = try readText()
            guard let input,
                  let recognized = NLLanguageRecognizer.dominantLanguage(for: input) else {
                return 4
            }
            let source = Locale.Language(identifier: recognized.rawValue)
            let target = Locale.Language(identifier: arguments[1])
            let result: String
            if source.minimalIdentifier == target.minimalIdentifier {
                result = input
            } else {
                let availability = await LanguageAvailability().status(from: source, to: target)
                guard availability == .installed else { return 3 }
                let session = TranslationSession(installedSource: source, target: target)
                let response = try await session.translate(input)
                result = response.targetText
            }
            let bytes = Data(result.utf8)
            guard !bytes.isEmpty, bytes.count <= 1024 * 1024 else { return 5 }
            try FileHandle.standardOutput.write(contentsOf: bytes)
            return 0
        } catch {
            return 5
        }
    }

    private static func readText() throws -> String? {
        let maximum = 32 * 1024
        let input = FileHandle.standardInput
        var bytes = Data()
        while bytes.count <= maximum {
            guard let chunk = try input.read(upToCount: maximum + 1 - bytes.count),
                  !chunk.isEmpty else {
                return String(data: bytes, encoding: .utf8)
            }
            bytes.append(chunk)
        }
        return nil
    }
}
