import Foundation
#if canImport(CoreGraphics)
import CoreGraphics
#endif

public enum WhiteboardRaster {
    public static let width = 800
    public static let height = 600
    public static let bytesPerRow = width * 4

    /// Offscreen bounded RGBA8. No captured data or display geometry is involved.
    public static func packedOpaqueWhite() -> Data {
        Data(repeating: 255, count: bytesPerRow * height)
    }

    #if canImport(CoreGraphics)
    public static func image() -> CGImage? {
        guard let colorSpace = CGColorSpace(name: CGColorSpace.sRGB),
              let provider = CGDataProvider(data: packedOpaqueWhite() as CFData) else { return nil }
        let bitmapInfo = CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedLast.rawValue |
                                     CGBitmapInfo.byteOrder32Big.rawValue)
        return CGImage(width: width, height: height, bitsPerComponent: 8, bitsPerPixel: 32,
                       bytesPerRow: bytesPerRow, space: colorSpace, bitmapInfo: bitmapInfo,
                       provider: provider, decode: nil, shouldInterpolate: false, intent: .defaultIntent)
    }
    #endif
}
