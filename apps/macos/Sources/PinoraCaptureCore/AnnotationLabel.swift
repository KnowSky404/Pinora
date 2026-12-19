public enum AnnotationLabel {
    public static let maximumUTF8Bytes = 512
    public static let maximumCharacters = 160

    /// Matches the Windows label scale while retaining the mark's per-gesture style.
    package static func pointSize(strokeWidth: Double) -> Double { 12 + 4 * strokeWidth }

    /// Empty is an explicit removal. Nonempty captions are plain, short and single-line.
    package static func acceptsCaption(_ text: String) -> Bool {
        text.isEmpty || (text.utf8.prefix(193).count <= 192 && text.prefix(49).count <= 48 && accepts(text))
    }

    /// Keep meaningful spaces and Unicode grapheme clusters; never interpret labels as markup.
    public static func accepts(_ text: String) -> Bool {
        guard text.utf8.prefix(maximumUTF8Bytes + 1).count <= maximumUTF8Bytes,
              text.prefix(maximumCharacters + 1).count <= maximumCharacters else { return false }
        var visible = false
        for scalar in text.unicodeScalars {
            switch scalar.properties.generalCategory {
            case .control, .lineSeparator, .paragraphSeparator:
                return false
            case .format:
                // Preserve joiners and emoji tags, not bidi controls or invisible separators.
                if scalar.value != 0x200C && scalar.value != 0x200D && !(0xE0020...0xE007F).contains(scalar.value) {
                    return false
                }
            case .nonspacingMark, .enclosingMark, .spacingMark:
                break
            default:
                if !scalar.properties.isWhitespace { visible = true }
            }
        }
        return visible
    }
}
