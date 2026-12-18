#if canImport(CoreGraphics) && canImport(ImageIO)
import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers

package enum MosaicImage {
    /// Core Graphics produces premultiplied sRGB. The portable compositor uses
    /// top-left straight alpha, so conversion happens once at this boundary.
    package static func frame(from image: CGImage, revision: UInt64) -> DisplayMosaic.RGBAFrame? {
        let width = image.width
        let height = image.height
        guard width > 0, height > 0, width <= DisplayMosaic.pixelLimit / height,
              let colorSpace = CGColorSpace(name: CGColorSpace.sRGB),
              let context = CGContext(data: nil, width: width, height: height,
                                      bitsPerComponent: 8, bytesPerRow: width * 4, space: colorSpace,
                                      bitmapInfo: CGBitmapInfo.byteOrder32Big.rawValue |
                                        CGImageAlphaInfo.premultipliedLast.rawValue),
              let data = context.data else { return nil }
        context.setBlendMode(.copy)
        context.draw(image, in: CGRect(x: 0, y: 0, width: CGFloat(width), height: CGFloat(height)))
        let count = width * height * 4
        var bytes = withExtendedLifetime(context) {
            Array(UnsafeBufferPointer(start: data.assumingMemoryBound(to: UInt8.self), count: count))
        }
        for index in stride(from: 0, to: bytes.count, by: 4) {
            let alpha = Int(bytes[index + 3])
            if alpha == 255 { continue }
            for channel in 0..<3 {
                let premultiplied = Int(bytes[index + channel])
                bytes[index + channel] = alpha == 0 ? 0 : UInt8(min(255, (premultiplied * 255 + alpha / 2) / alpha))
            }
        }
        return .init(width: width, height: height, revision: revision, bytes: bytes)
    }

    package static func png(from frame: DisplayMosaic.RGBAFrame) -> Data? {
        guard frame.width > 0, frame.height > 0,
              frame.width <= DisplayMosaic.pixelLimit / frame.height,
              frame.bytes.count == frame.width * frame.height * 4,
              let colorSpace = CGColorSpace(name: CGColorSpace.sRGB),
              let provider = CGDataProvider(data: Data(frame.bytes) as CFData),
              let image = CGImage(width: frame.width, height: frame.height, bitsPerComponent: 8,
                                  bitsPerPixel: 32, bytesPerRow: frame.width * 4, space: colorSpace,
                                  bitmapInfo: CGBitmapInfo.byteOrder32Big.union(
                                    CGBitmapInfo(rawValue: CGImageAlphaInfo.last.rawValue)),
                                  provider: provider, decode: nil, shouldInterpolate: false,
                                  intent: .defaultIntent) else { return nil }
        return CaptureImage.png(from: image, crop: CGRect(x: 0, y: 0, width: CGFloat(frame.width), height: CGFloat(frame.height)))
    }
}
#endif
