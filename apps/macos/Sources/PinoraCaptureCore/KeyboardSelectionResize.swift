import Foundation

public enum KeyboardSelectionResize {
    public enum Edge {
        case left, right, top, bottom
    }

    /// The active edge advances by one physical pixel; all other raster edges are fixed.
    public static func target(_ crop: CGRect, edge: Edge, shrinking: Bool,
                              within image: CGRect) -> CGRect? {
        guard !crop.isEmpty, crop == crop.integral, image.contains(crop) else { return nil }
        let step: CGFloat = shrinking ? -1 : 1
        var target = crop
        switch edge {
        case .left: target = CGRect(x: crop.minX - step, y: crop.minY, width: crop.width + step, height: crop.height)
        case .right: target.size.width += step
        case .top: target = CGRect(x: crop.minX, y: crop.minY - step, width: crop.width, height: crop.height + step)
        case .bottom: target.size.height += step
        }
        guard target.size.width >= 1, target.size.height >= 1, image.contains(target) else { return nil }
        return target
    }

    /// Choose view points just inside each pixel's rounding interval.
    /// The caller independently verifies the raster round trip before accepting them.
    public static func viewBox(for target: CGRect, in bounds: CGRect, image: CGSize) -> CGRect? {
        guard bounds.width > 0, bounds.height > 0, image.width > 0, image.height > 0 else { return nil }
        let pointX = bounds.width / image.width
        let pointY = bounds.height / image.height
        let minX = bounds.minX + (target.minX + 0.25) * pointX
        let minY = bounds.minY + (target.minY + 0.25) * pointY
        let maxX = bounds.minX + (target.maxX - 0.25) * pointX
        let maxY = bounds.minY + (target.maxY - 0.25) * pointY
        let result = CGRect(x: minX, y: minY, width: maxX - minX, height: maxY - minY)
        return !result.isEmpty && bounds.contains(result) ? result : nil
    }
}
