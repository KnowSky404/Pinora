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
    public var minimum: CGSize { CGSize(width: min(4, bounds.width), height: min(4, bounds.height)) }

    public init(bounds: CGRect) { self.bounds = bounds }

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
            let minX = corner.leads ? bounded(x, lower: bounds.minX, upper: box.maxX - minimum.width) : box.minX
            let maxX = corner.leads ? box.maxX : bounded(x, lower: box.minX + minimum.width, upper: bounds.maxX)
            let minY = corner.tops ? bounded(y, lower: bounds.minY, upper: box.maxY - minimum.height) : box.minY
            let maxY = corner.tops ? box.maxY : bounded(y, lower: box.minY + minimum.height, upper: bounds.maxY)
            return CGRect(x: minX, y: minY, width: maxX - minX, height: maxY - minY)
        }
    }

    public func isValid(_ box: CGRect) -> Bool {
        box.width > 0 && box.height > 0 && box.width >= minimum.width && box.height >= minimum.height
            && bounds.contains(box)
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
