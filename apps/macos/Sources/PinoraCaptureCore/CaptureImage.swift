import CoreGraphics
import Foundation
import ImageIO
import UniformTypeIdentifiers

public enum CaptureImage {
    /// Coordinates are in display-local points with the origin at the top left.
    public static func pixelCrop(from start: CGPoint, to end: CGPoint,
                                 displaySize: CGSize, imageWidth: Int, imageHeight: Int) -> CGRect? {
        guard [start.x, start.y, end.x, end.y, displaySize.width, displaySize.height]
            .allSatisfy(\.isFinite),
            displaySize.width > 0, displaySize.height > 0,
            imageWidth > 0, imageHeight > 0 else { return nil }

        func pixelBounds(_ a: CGFloat, _ b: CGFloat, points: CGFloat, pixels: Int) -> (CGFloat, CGFloat)? {
            let low = min(max(min(a, b), 0), points)
            let high = min(max(max(a, b), 0), points)
            guard high > low else { return nil }
            let dimension = CGFloat(pixels)
            let scale = dimension / points
            guard scale.isFinite else { return nil }
            return (floor(low * scale), min(dimension, ceil(high * scale)))
        }

        guard let (left, right) = pixelBounds(start.x, end.x, points: displaySize.width, pixels: imageWidth),
              let (top, bottom) = pixelBounds(start.y, end.y, points: displaySize.height, pixels: imageHeight),
              right > left, bottom > top else { return nil }
        return CGRect(x: left, y: top, width: right - left, height: bottom - top)
    }

    /// Accept the view bounds only when the ordinary crop path yields the exact frozen raster.
    public static func fullDisplaySelection(in bounds: CGRect, imageWidth: Int, imageHeight: Int) -> CGRect? {
        guard bounds.origin == .zero,
              let crop = pixelCrop(from: bounds.origin, to: CGPoint(x: bounds.maxX, y: bounds.maxY),
                                   displaySize: bounds.size, imageWidth: imageWidth, imageHeight: imageHeight),
              crop == CGRect(x: 0, y: 0, width: imageWidth, height: imageHeight) else { return nil }
        return bounds
    }

    public static func png(from image: CGImage, crop: CGRect) -> Data? {
        guard crop == crop.integral,
              crop.width > 0, crop.height > 0,
              CGRect(x: 0, y: 0, width: image.width, height: image.height).contains(crop),
              let cropped = image.cropping(to: crop) else { return nil }
        let data = NSMutableData()
        guard let encoder = CGImageDestinationCreateWithData(data, UTType.png.identifier as CFString, 1, nil) else {
            return nil
        }
        CGImageDestinationAddImage(encoder, cropped, nil)
        guard CGImageDestinationFinalize(encoder) else { return nil }
        return data as Data
    }
}
