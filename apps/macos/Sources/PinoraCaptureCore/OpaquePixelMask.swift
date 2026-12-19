/// Replaces pixels in an owned copy of top-left RGBA8 raster bytes.
/// Not an export policy; callers must explicitly use the returned raster.
public enum OpaquePixelMask {
    public enum MaskError: Error, Equatable {
        case invalidRaster, emptyMask
    }

    public static func replacing(
        _ source: [UInt8], width: Int, height: Int, bytesPerRow: Int,
        from start: AnnotationDocument.Point, to end: AnnotationDocument.Point
    ) throws -> [UInt8] {
        let maximumPixels = 48_000_000
        guard width > 0, height > 0, width <= maximumPixels / height,
              bytesPerRow >= width * 4, bytesPerRow <= (maximumPixels * 4) / height,
              source.count == bytesPerRow * height else { throw MaskError.invalidRaster }
        guard start.x.isFinite, start.y.isFinite, end.x.isFinite, end.y.isFinite,
              start.x != end.x, start.y != end.y else { throw MaskError.emptyMask }

        let left = Int(max(0, min(Double(width), min(start.x, end.x).rounded(.down))))
        let right = Int(max(0, min(Double(width), max(start.x, end.x).rounded(.up))))
        let top = Int(max(0, min(Double(height), min(start.y, end.y).rounded(.down))))
        let bottom = Int(max(0, min(Double(height), max(start.y, end.y).rounded(.up))))
        guard left < right, top < bottom else { throw MaskError.emptyMask }

        var output = source
        for y in top..<bottom {
            for x in left..<right {
                let i = y * bytesPerRow + x * 4
                output[i] = 0
                output[i + 1] = 0
                output[i + 2] = 0
                output[i + 3] = 255
            }
        }
        return output
    }
}
