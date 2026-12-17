import CoreGraphics

public enum SelectionToolbarLayout {
    /// Anchor a toolbar to the right edge of a selection in a top-left coordinate space.
    public static func origin(for selection: CGRect, within bounds: CGRect, size: CGSize,
                              margin: CGFloat = 12, gap: CGFloat = 8) -> CGPoint {
        let horizontalInset = min(margin, max(0, (bounds.width - size.width) / 2))
        let verticalInset = min(margin, max(0, (bounds.height - size.height) / 2))
        let minX = bounds.minX + horizontalInset
        let minY = bounds.minY + verticalInset
        let maxX = max(minX, bounds.maxX - size.width - horizontalInset)
        let maxY = max(minY, bounds.maxY - size.height - verticalInset)
        let below = selection.maxY + gap
        let above = selection.minY - gap - size.height
        let y: CGFloat
        if below <= maxY {
            y = below
        } else if above >= minY {
            y = above
        } else {
            y = (bounds.maxY - selection.maxY >= selection.minY - bounds.minY) ? maxY : minY
        }
        return CGPoint(x: min(max(selection.maxX - size.width, minX), maxX),
                       y: min(max(y, minY), maxY))
    }
}
