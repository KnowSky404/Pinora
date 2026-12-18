import Foundation

public enum AnnotationCanvasFit {
    /// Centers the complete source in top-left view space without upscaling.
    public static func rect(imageWidth: Int, imageHeight: Int, in bounds: CGRect) -> CGRect? {
        guard imageWidth > 0, imageHeight > 0, !bounds.isNull,
              [bounds.minX, bounds.minY, bounds.maxX, bounds.maxY, bounds.width, bounds.height]
                .allSatisfy(\.isFinite),
              bounds.size.width > 0, bounds.size.height > 0 else { return nil }
        let width = CGFloat(imageWidth)
        let height = CGFloat(imageHeight)
        let scale = min(1, bounds.width / width, bounds.height / height)
        let size = CGSize(width: min(width * scale, bounds.width), height: min(height * scale, bounds.height))
        let origin = CGPoint(x: bounds.minX + (bounds.width - size.width) / 2,
                             y: bounds.minY + (bounds.height - size.height) / 2)
        guard size.width > 0, size.height > 0,
              origin.x + size.width > origin.x, origin.y + size.height > origin.y else { return nil }
        return CGRect(origin: origin, size: size)
    }
}
