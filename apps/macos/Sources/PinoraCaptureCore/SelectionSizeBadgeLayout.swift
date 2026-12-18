import Foundation

public enum SelectionSizeBadgeLayout {
    /// Positions a noninteractive badge in top-left overlay coordinates.
    public static func frame(for selection: CGRect, within bounds: CGRect, size: CGSize,
                             avoiding toolbar: CGRect? = nil) -> CGRect? {
        let margin: CGFloat = 8
        let safe = bounds.insetBy(dx: margin, dy: margin)
        guard bounds.contains(selection), !selection.isEmpty,
              size.width > 0, size.height > 0,
              safe.width >= size.width, safe.height >= size.height else { return nil }
        let x = min(max(selection.minX, safe.minX), safe.maxX - size.width)
        let above = CGRect(origin: CGPoint(x: x, y: selection.minY - margin - size.height), size: size)
        let below = CGRect(origin: CGPoint(x: x, y: selection.maxY + margin), size: size)
        let inside = CGRect(origin: CGPoint(x: max(x + margin, safe.minX), y: max(selection.minY + margin, safe.minY)),
                            size: size)
        let selectionInterior = selection.insetBy(dx: margin, dy: margin)
        for candidate in [above, below, inside] {
            guard safe.contains(candidate), candidate != inside || selectionInterior.contains(candidate),
                  toolbar?.insetBy(dx: -margin, dy: -margin).intersects(candidate) != true else { continue }
            return candidate
        }
        return nil
    }
}
