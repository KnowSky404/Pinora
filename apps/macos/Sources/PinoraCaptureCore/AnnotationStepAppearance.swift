import Foundation

package enum AnnotationStepAppearance {
    package static func pointSize(strokeWidth: Double) -> Double { 14 + strokeWidth }

    /// Chooses the higher-contrast black/white foreground on an opaque sRGB marker.
    static func usesDarkInk(style: AnnotationDocument.Style) -> Bool {
        func linear(_ value: UInt8) -> Double {
            let s = Double(value) / 255
            return s <= 0.04045 ? s / 12.92 : pow((s + 0.055) / 1.055, 2.4)
        }
        let luminance = 0.2126 * linear(style.red) + 0.7152 * linear(style.green) + 0.0722 * linear(style.blue)
        return luminance >= 0.179
    }
}
