public enum AnnotationStrokeChoice {
    public enum Color: Int, CaseIterable, Sendable {
        case originalRed, crimson, gold, dodgerBlue, limeGreen, white, black

        public var rgb: (UInt8, UInt8, UInt8) {
            switch self {
            case .originalRed: (239, 55, 61)
            case .crimson: (220, 20, 60)
            case .gold: (255, 215, 0)
            case .dodgerBlue: (30, 144, 255)
            case .limeGreen: (50, 205, 50)
            case .white: (255, 255, 255)
            case .black: (0, 0, 0)
            }
        }

        public func style(width: Int, linePattern: AnnotationDocument.LinePattern = .solid) -> AnnotationDocument.Style? {
            guard AnnotationStrokeChoice.widths.contains(width) else { return nil }
            let (red, green, blue) = rgb
            return .init(red: red, green: green, blue: blue, strokeWidth: Double(width), linePattern: linePattern)
        }
    }

    public static let widths = 1...16
    public static let defaultWidth = 4
    public static let defaultStyle = AnnotationDocument.Style(red: 239, green: 55, blue: 61, strokeWidth: 4)
}
