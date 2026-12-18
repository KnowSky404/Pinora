import Foundation

struct AnnotationHighlighter {
    let width: CGFloat
    let opacity: CGFloat
    let bounds: CGRect

    init?(points: [AnnotationDocument.Point], style: AnnotationDocument.Style) {
        guard let first = points.first, points.count <= AnnotationDocument.maximumPencilPoints,
              (1...16).contains(style.strokeWidth), style.alpha > 0 else { return nil }
        width = CGFloat(style.strokeWidth * 5)
        opacity = CGFloat(style.alpha) / 255 * 0.4
        var minX = first.x, minY = first.y
        var maxX = first.x, maxY = first.y
        for point in points {
            guard point.x.isFinite, point.y.isFinite else { return nil }
            minX = min(minX, point.x)
            minY = min(minY, point.y)
            maxX = max(maxX, point.x)
            maxY = max(maxY, point.y)
        }
        let padding = Double(width / 2) + 2
        let extent = CGRect(x: minX - padding, y: minY - padding,
                            width: maxX - minX + 2 * padding, height: maxY - minY + 2 * padding)
        guard extent.width.isFinite, extent.height.isFinite else { return nil }
        bounds = extent
    }
}
