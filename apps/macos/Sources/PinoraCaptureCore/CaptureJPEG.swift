import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers

/// Encodes an already-selected raster. It does not crop, resize, or publish files.
public enum CaptureJPEG {
    public static let defaultQuality = 90

    public static func encode(from image: CGImage, quality: Int = defaultQuality) -> Data? {
        guard let compressionQuality = Self.compressionQuality(for: quality),
              supportsDimensions(width: image.width, height: image.height) else { return nil }

        let bytes = NSMutableData()
        guard let destination = CGImageDestinationCreateWithData(
            bytes, UTType.jpeg.identifier as CFString, 1, nil
        ) else { return nil }

        // ImageIO composites over white by default when the destination cannot store alpha.
        // Pass only encoding options; no source metadata or destination paths enter this API.
        let properties = [kCGImageDestinationLossyCompressionQuality as String: compressionQuality]
        CGImageDestinationAddImage(destination, image, properties as CFDictionary)
        guard CGImageDestinationFinalize(destination), bytes.length > 0 else { return nil }
        return bytes as Data
    }

    static func compressionQuality(for quality: Int) -> Double? {
        guard (1...100).contains(quality) else { return nil }
        return Double(quality) / 100
    }

    static func supportsDimensions(width: Int, height: Int) -> Bool {
        // JPEG uses 16-bit dimensions. Retain the Windows captured-raster pixel budget.
        guard (1...65_535).contains(width), (1...65_535).contains(height) else { return false }
        return width <= 48_000_000 / height
    }
}
