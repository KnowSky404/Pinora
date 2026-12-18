import Foundation
#if canImport(CoreGraphics)
import CoreGraphics
#endif

public struct WhiteboardRaster: Sendable {
    public enum InputError: Error, Equatable {
        case invalidNumber, dimensionsOutOfRange, pixelLimit
    }

    public static let defaultWidth = 800
    public static let defaultHeight = 600
    public static let maximumSide = 8_192
    public static let maximumPixels = 16_000_000

    public let width: Int
    public let height: Int
    public let transparent: Bool
    public var bytesPerRow: Int { width * 4 }

    public init(width: String, height: String, transparent: Bool) throws {
        let w = try Self.dimension(width)
        let h = try Self.dimension(height)
        guard w <= Self.maximumPixels / h else { throw InputError.pixelLimit }
        self.width = w
        self.height = h
        self.transparent = transparent
    }

    private static func dimension(_ input: String) throws -> Int {
        let digits = input.utf8.prefix(5)
        guard !digits.isEmpty, digits.allSatisfy({ (48...57).contains($0) }) else {
            throw InputError.invalidNumber
        }
        guard digits.count <= 4 else { throw InputError.dimensionsOutOfRange }
        guard let value = Int(input), (1...maximumSide).contains(value) else {
            throw InputError.dimensionsOutOfRange
        }
        return value
    }

    /// Tightly packed premultiplied RGBA8 (transparent pixels are all zero).
    public func packedPixels() -> Data {
        Data(repeating: transparent ? 0 : 255, count: bytesPerRow * height)
    }

    #if canImport(CoreGraphics)
    public func image() -> CGImage? {
        guard let colorSpace = CGColorSpace(name: CGColorSpace.sRGB),
              let provider = CGDataProvider(data: packedPixels() as CFData) else { return nil }
        let bitmapInfo = CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedLast.rawValue |
                                     CGBitmapInfo.byteOrder32Big.rawValue)
        return CGImage(width: width, height: height, bitsPerComponent: 8, bitsPerPixel: 32,
                       bytesPerRow: bytesPerRow, space: colorSpace, bitmapInfo: bitmapInfo,
                       provider: provider, decode: nil, shouldInterpolate: false, intent: .defaultIntent)
    }
    #endif
}
