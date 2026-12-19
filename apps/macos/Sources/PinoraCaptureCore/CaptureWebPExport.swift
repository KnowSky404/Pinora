import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers

/// Adapter for Pinora's own selected PNG; not a decoder for arbitrary imported files.
package enum CaptureWebPExport {
    static let maximumPNGBytes = 40 * 1024 * 1024

    package static func encodeSelectedPNG(_ png: Data) -> Data? {
        guard !Task.isCancelled, png.count <= maximumPNGBytes,
              let source = CGImageSourceCreateWithData(png as CFData,
                   [kCGImageSourceShouldCache: false] as CFDictionary),
              CGImageSourceGetType(source) as String? == UTType.png.identifier,
              CGImageSourceGetCount(source) == 1,
              let info = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [String: Any],
              let width = info[kCGImagePropertyPixelWidth as String] as? Int,
              let height = info[kCGImagePropertyPixelHeight as String] as? Int,
              (1...CaptureWebPLossless.maximumAxis).contains(width),
              (1...CaptureWebPLossless.maximumAxis).contains(height),
              width <= CaptureWebPLossless.maximumPixels / height,
              let image = CGImageSourceCreateImageAtIndex(source, 0, nil),
              image.width == width, image.height == height,
              let space = CGColorSpace(name: CGColorSpace.sRGB),
              !Task.isCancelled else { return nil }

        // Native little-endian premultiplied-first words lay out as BGRA bytes.
        let bitmap = CGBitmapInfo.byteOrder32Little.rawValue | CGImageAlphaInfo.premultipliedFirst.rawValue
        var bgra = [UInt8](repeating: 0, count: width * height * 4)
        let drawn = bgra.withUnsafeMutableBytes { raw -> Bool in
            guard let context = CGContext(data: raw.baseAddress, width: width, height: height,
                bitsPerComponent: 8, bytesPerRow: width * 4, space: space, bitmapInfo: bitmap) else { return false }
            context.setBlendMode(.copy)
            context.interpolationQuality = .none
            context.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
            return true
        }
        guard drawn, !Task.isCancelled else { return nil }
        for offset in stride(from: 0, to: bgra.count, by: 4) {
            if (offset & 0xffff) == 0, Task.isCancelled { return nil }
            let alpha = Int(bgra[offset + 3])
            if alpha == 255 { continue }
            for channel in 0..<3 {
                let index = offset + channel
                // Canonicalize hidden colors to zero; for other pixels round to
                // nearest straight-alpha byte and clamp color-space artifacts.
                bgra[index] = alpha == 0 ? 0 : UInt8(min(255, (Int(bgra[index]) * 255 + alpha / 2) / alpha))
            }
        }
        guard let encoded = CaptureWebPLossless.encode(width: width, height: height, bgra: bgra),
              !Task.isCancelled else { return nil }
        return Data(encoded)
    }
}
