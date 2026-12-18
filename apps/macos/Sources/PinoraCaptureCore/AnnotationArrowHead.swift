import Foundation

struct AnnotationArrowHead {
    let left: AnnotationDocument.Point
    let right: AnnotationDocument.Point

    init?(from start: AnnotationDocument.Point, to end: AnnotationDocument.Point, strokeWidth: Double) {
        let dx = end.x - start.x
        let dy = end.y - start.y
        let length = hypot(dx, dy)
        guard length.isFinite, length > 0, (1...16).contains(strokeWidth) else { return nil }
        let extent = min(length, 5 * strokeWidth)
        let x = dx / length * extent
        let y = dy / length * extent
        left = .init(x: end.x - x - y / 2, y: end.y - y + x / 2)
        right = .init(x: end.x - x + y / 2, y: end.y - y - x / 2)
    }
}
