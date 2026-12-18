import CoreGraphics

/// Geometry in display-local points (top-left origin). Pixel conversion belongs at export.
public struct SelectionGeometry: Sendable {
    public enum Corner: CaseIterable, Sendable {
        case topLeft, topRight, bottomLeft, bottomRight

        public func point(in rect: CGRect) -> CGPoint {
            CGPoint(x: leads ? rect.minX : rect.maxX, y: tops ? rect.minY : rect.maxY)
        }

        fileprivate var leads: Bool { self == .topLeft || self == .bottomLeft }
        fileprivate var tops: Bool { self == .topLeft || self == .topRight }
    }

    public enum Drag: Sendable {
        case draw(start: CGPoint)
        case move(selection: CGRect, start: CGPoint)
        case resize(selection: CGRect, corner: Corner, start: CGPoint)
    }

    public let bounds: CGRect
    public let pixelStep: CGSize

    public init(bounds: CGRect, imageWidth: Int, imageHeight: Int) {
        self.bounds = bounds
        self.pixelStep = CGSize(width: bounds.width / CGFloat(max(1, imageWidth)),
                                height: bounds.height / CGFloat(max(1, imageHeight)))
    }

    public func begin(at point: CGPoint, selection: CGRect?) -> Drag {
        if let selection {
            let hitRadius = min(6, selection.width / 3, selection.height / 3)
            if let corner = Corner.allCases.first(where: {
                let anchor = $0.point(in: selection)
                return abs(anchor.x - point.x) <= hitRadius && abs(anchor.y - point.y) <= hitRadius
            }) {
                return .resize(selection: selection, corner: corner, start: point)
            }
            if selection.contains(point) { return .move(selection: selection, start: point) }
        }
        return .draw(start: point)
    }

    public func update(_ drag: Drag, to point: CGPoint) -> CGRect {
        switch drag {
        case .draw(let start):
            let start = clamp(start)
            let end = clamp(point)
            return CGRect(x: min(start.x, end.x), y: min(start.y, end.y),
                          width: abs(end.x - start.x), height: abs(end.y - start.y))
        case .move(let selection, let start):
            return moved(selection, dx: point.x - start.x, dy: point.y - start.y)
        case .resize(let box, let corner, let start):
            let anchor = corner.point(in: box)
            let x = anchor.x + (point.x - start.x)
            let y = anchor.y + (point.y - start.y)
            // A crop may already include one pixel with a subpixel point extent. Never inflate it on a click.
            if point == start { return box }
            let minimumWidth = min(pixelStep.width, box.width)
            let minimumHeight = min(pixelStep.height, box.height)
            let minX = corner.leads ? bounded(x, lower: bounds.minX, upper: box.maxX - minimumWidth) : box.minX
            let maxX = corner.leads ? box.maxX : bounded(x, lower: box.minX + minimumWidth, upper: bounds.maxX)
            let minY = corner.tops ? bounded(y, lower: bounds.minY, upper: box.maxY - minimumHeight) : box.minY
            let maxY = corner.tops ? box.maxY : bounded(y, lower: box.minY + minimumHeight, upper: bounds.maxY)
            return CGRect(x: minX, y: minY, width: maxX - minX, height: maxY - minY)
        }
    }

    public func isValid(_ box: CGRect) -> Bool {
        box.width > 0 && box.height > 0 && bounds.contains(box)
    }

    public func nudged(_ box: CGRect, pixelsX: Int, pixelsY: Int) -> CGRect {
        moved(box, dx: CGFloat(pixelsX) * pixelStep.width, dy: CGFloat(pixelsY) * pixelStep.height)
    }

    /// The keyboard moves one axis by ten physical pixels when Shift is held.
    public func keyboardNudged(_ box: CGRect, dx: Int, dy: Int, fast: Bool) -> CGRect {
        switch (dx, dy) {
        case (-1, 0), (1, 0), (0, -1), (0, 1):
            let step = fast ? 10 : 1
            return nudged(box, pixelsX: dx * step, pixelsY: dy * step)
        default: return box
        }
    }

    public func moved(_ box: CGRect, dx: CGFloat, dy: CGFloat) -> CGRect {
        CGRect(x: bounded(box.minX + dx, lower: bounds.minX, upper: bounds.maxX - box.width),
               y: bounded(box.minY + dy, lower: bounds.minY, upper: bounds.maxY - box.height),
               width: box.width, height: box.height)
    }

    private func clamp(_ point: CGPoint) -> CGPoint {
        CGPoint(x: bounded(point.x, lower: bounds.minX, upper: bounds.maxX),
                y: bounded(point.y, lower: bounds.minY, upper: bounds.maxY))
    }

    private func bounded(_ value: CGFloat, lower: CGFloat, upper: CGFloat) -> CGFloat {
        min(max(value, lower), upper)
    }
}
