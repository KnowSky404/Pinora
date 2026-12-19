import Foundation

/// An in-memory annotation layer in top-left, physical image-pixel coordinates.
/// The original raster is kept by the caller and never stored in the edit history.
public struct AnnotationDocument: Sendable {
    public struct Point: Equatable, Sendable {
        public let x: Double
        public let y: Double

        public init(x: Double, y: Double) {
            self.x = x
            self.y = y
        }
    }

    public enum LinePattern: Int, CaseIterable, Sendable {
        case solid, dashed, dotted

        public func lengths(width: Double) -> [Double] {
            switch self {
            case .solid: []
            case .dashed: [4 * width, 3 * width]
            case .dotted: [0.02 * width, max(3, 2 * width)]
            }
        }
    }

    public struct Style: Equatable, Sendable {
        public let red: UInt8
        public let green: UInt8
        public let blue: UInt8
        public let alpha: UInt8
        public let strokeWidth: Double
        public let linePattern: LinePattern

        public init(red: UInt8, green: UInt8, blue: UInt8, alpha: UInt8 = 255, strokeWidth: Double,
                    linePattern: LinePattern = .solid) {
            self.red = red
            self.green = green
            self.blue = blue
            self.alpha = alpha
            self.strokeWidth = strokeWidth
            self.linePattern = linePattern
        }
    }

    public enum StepSeries: String, CaseIterable, Sendable {
        case plain = "", a = "A", b = "B", c = "C"

        package func label(_ value: Int) -> String { rawValue + String(value) }
    }

    public enum Geometry: Equatable, Sendable {
        case rectangle(from: Point, to: Point)
        case ellipse(from: Point, to: Point)
        case line(from: Point, to: Point)
        case arrow(from: Point, to: Point)
        case pencil([Point])
        case polyline([Point])
        case highlight([Point])
        case text(anchor: Point, plain: String)
        case step(center: Point, value: Int, series: StepSeries = .plain, caption: String = "")

        package enum Kind { case rectangle, ellipse, line, arrow, pencil, polyline, highlight, text, step }
        fileprivate var kind: Kind {
            switch self {
            case .rectangle: .rectangle
            case .ellipse: .ellipse
            case .line: .line
            case .arrow: .arrow
            case .pencil: .pencil
            case .polyline: .polyline
            case .highlight: .highlight
            case .text: .text
            case .step: .step
            }
        }
    }

    public struct Mark: Equatable, Identifiable, Sendable {
        public let id: UUID
        public let geometry: Geometry
        public let style: Style

        public init(id: UUID = UUID(), geometry: Geometry, style: Style) {
            self.id = id
            self.geometry = geometry
            self.style = style
        }
    }

    package struct MarkRow: Equatable {
        package let id: UUID
        package let title: String
    }

    /// Frontmost first. Only generated step numbers may supplement the localized kind.
    package func markRows(kindTitle: (Geometry.Kind) -> String) -> [MarkRow] {
        marks.enumerated().reversed().map { index, mark in
            var title = String(index + 1) + ". " + kindTitle(mark.geometry.kind)
            if case let .step(_, value, series, _) = mark.geometry {
                title += " " + series.label(value)
            }
            return MarkRow(id: mark.id, title: title)
        }
    }

    public enum EditError: Error, Equatable {
        case invalidCanvas, invalidStyle, invalidGeometry
        case duplicateMark, missingMark, differentTool, markLimitReached
    }

    public static let maximumMarks = 512
    public static let maximumPencilPoints = 4_096
    public static let maximumStepValue = 999
    private static let maximumHistory = 512

    public let width: Int
    public let height: Int
    /// Oldest first. Replacing a mark preserves this stacking order.
    public private(set) var marks: [Mark] = []
    public var canUndo: Bool { !undoStack.isEmpty }
    public var canRedo: Bool { !redoStack.isEmpty }

    public var nextStepValue: Int? { nextStepValue(in: .plain) }

    public func nextStepValue(in series: StepSeries) -> Int? {
        let current = marks.compactMap { mark -> Int? in
            if case .step(_, let value, let assignedSeries, _) = mark.geometry, assignedSeries == series { return value }
            return nil
        }.max() ?? 0
        return current < Self.maximumStepValue ? current + 1 : nil
    }

    private struct Edit: Sendable {
        let index: Int
        let before: Mark?
        let after: Mark?
        var swapWith: Int? = nil
    }

    private var undoStack: [Edit] = []
    private var redoStack: [Edit] = []

    public init(width: Int, height: Int) throws {
        guard width > 0, height > 0 else { throw EditError.invalidCanvas }
        self.width = width
        self.height = height
    }

    public mutating func append(_ mark: Mark) throws {
        guard marks.count < Self.maximumMarks else { throw EditError.markLimitReached }
        guard !marks.contains(where: { $0.id == mark.id }) else { throw EditError.duplicateMark }
        try validate(mark)
        record(Edit(index: marks.count, before: nil, after: mark))
    }

    public mutating func replace(_ mark: Mark) throws {
        guard let index = marks.firstIndex(where: { $0.id == mark.id }) else { throw EditError.missingMark }
        let original = marks[index]
        guard original.geometry.kind == mark.geometry.kind else { throw EditError.differentTool }
        guard original != mark else { return }
        try validate(mark)
        record(Edit(index: index, before: original, after: mark))
    }

    /// Edits one existing label only if the caller's selected snapshot is still current.
    public mutating func editText(expected: Mark, plain: String) throws -> Bool {
        guard case .text(let anchor, let original) = expected.geometry,
              marks.contains(expected), plain != original,
              AnnotationLabel.accepts(plain) else { return false }
        try replace(.init(id: expected.id, geometry: .text(anchor: anchor, plain: plain), style: expected.style))
        return true
    }

    package mutating func resizeText(id: UUID, strokeWidth: Int) throws -> Bool {
        try resizeLabel(id: id, kind: .text, strokeWidth: strokeWidth)
    }

    package mutating func resizeStep(id: UUID, strokeWidth: Int) throws -> Bool {
        try resizeLabel(id: id, kind: .step, strokeWidth: strokeWidth)
    }

    private mutating func resizeLabel(id: UUID, kind: Geometry.Kind, strokeWidth: Int) throws -> Bool {
        guard AnnotationStrokeChoice.widths.contains(strokeWidth),
              let mark = marks.first(where: { $0.id == id }),
              mark.geometry.kind == kind,
              mark.style.strokeWidth != Double(strokeWidth) else { return false }
        let ink = mark.style
        let style = Style(red: ink.red, green: ink.green, blue: ink.blue, alpha: ink.alpha,
                          strokeWidth: Double(strokeWidth), linePattern: ink.linePattern)
        try replace(.init(id: id, geometry: mark.geometry, style: style))
        return true
    }

    public mutating func editStepCaption(expected: Mark, plain: String) throws -> Bool {
        guard case let .step(center, value, series, old) = expected.geometry,
              marks.contains(expected), old != plain, AnnotationLabel.acceptsCaption(plain) else { return false }
        try replace(.init(id: expected.id, geometry: .step(center: center, value: value, series: series, caption: plain),
                          style: expected.style))
        return true
    }

    public mutating func remove(id: UUID) throws {
        guard let index = marks.firstIndex(where: { $0.id == id }) else { throw EditError.missingMark }
        record(Edit(index: index, before: marks[index], after: nil))
    }

    @discardableResult
    public mutating func duplicateShape(id: UUID) throws -> Bool {
        guard let original = marks.first(where: { $0.id == id }) else { throw EditError.missingMark }
        func offset(_ a: Double, _ b: Double, limit: Int) -> Double {
            let positive = Double(limit) - max(a, b)
            let negative = min(a, b)
            if positive >= 1 { return min(8, positive) }
            if negative >= 1 { return -min(8, negative) }
            return 0
        }
        let points: (Point, Point)
        let make: (Point, Point) -> Geometry
        switch original.geometry {
        case let .rectangle(a, b): points = (a, b); make = Geometry.rectangle
        case let .ellipse(a, b): points = (a, b); make = Geometry.ellipse
        case let .line(a, b): points = (a, b); make = Geometry.line
        case let .arrow(a, b): points = (a, b); make = Geometry.arrow
        case let .polyline(vertices):
            // An interior vertex can be the limiting point on either axis.
            let xs = vertices.map(\.x), ys = vertices.map(\.y)
            guard let left = xs.min(), let right = xs.max(),
                  let top = ys.min(), let bottom = ys.max() else { return false }
            let dx = offset(left, right, limit: width).rounded(.towardZero)
            let dy = offset(top, bottom, limit: height).rounded(.towardZero)
            guard dx != 0 || dy != 0 else { return false }
            let copy = vertices.map { Point(x: $0.x + dx, y: $0.y + dy) }
            try append(Mark(geometry: .polyline(copy), style: original.style))
            return true
        default: return false
        }
        let (a, b) = points
        let dx = offset(a.x, b.x, limit: width), dy = offset(a.y, b.y, limit: height)
        guard dx != 0 || dy != 0 else { return false }
        try append(Mark(geometry: make(Point(x: a.x + dx, y: a.y + dy),
                                       Point(x: b.x + dx, y: b.y + dy)), style: original.style))
        return true
    }

    public mutating func duplicateStep(id: UUID) throws -> Bool {
        guard marks.count < Self.maximumMarks,
              let original = marks.first(where: { $0.id == id }),
              case let .step(center, _, series, caption) = original.geometry,
              let next = nextStepValue(in: series) else { return false }

        func shifted(_ coordinate: Double, limit: Int) -> Double {
            if coordinate + 12 < Double(limit) { return coordinate + 12 }
            if coordinate >= 12 { return coordinate - 12 }
            return coordinate
        }
        let copy = Point(x: shifted(center.x, limit: width), y: shifted(center.y, limit: height))
        guard copy != center else { return false }
        try append(.init(geometry: .step(center: copy, value: next, series: series, caption: caption),
                         style: original.style))
        return true
    }

    /// Add an independent copy of a text label, leaving the original untouched.
    public mutating func duplicateTextMark(id: UUID) throws -> Bool {
        guard let original = marks.first(where: { $0.id == id }),
              case let .text(anchor, plain) = original.geometry else { return false }
        func offset(_ coordinate: Double, limit: Int) -> Double {
            if coordinate + 8 < Double(limit) { return 8 }
            if coordinate - 8 >= 0 { return -8 }
            return 0
        }
        let dx = offset(anchor.x, limit: width), dy = offset(anchor.y, limit: height)
        guard dx != 0 || dy != 0 else { return false }
        let position = Point(x: anchor.x + dx, y: anchor.y + dy)
        try append(.init(geometry: .text(anchor: position, plain: plain), style: original.style))
        return true
    }

    public enum ShapeDirection: Sendable {
        case left, right, up, down
    }

    @discardableResult
    public mutating func moveShape(id: UUID, direction: ShapeDirection) throws -> Bool {
        guard let mark = marks.first(where: { $0.id == id }) else { return false }
        let delta: (Double, Double) = switch direction {
        case .left: (-8, 0)
        case .right: (8, 0)
        case .up: (0, -8)
        case .down: (0, 8)
        }
        func shift(_ p: Point) -> Point { .init(x: p.x + delta.0, y: p.y + delta.1) }
        let geometry: Geometry
        switch mark.geometry {
        case let .rectangle(a, b): geometry = .rectangle(from: shift(a), to: shift(b))
        case let .ellipse(a, b): geometry = .ellipse(from: shift(a), to: shift(b))
        case let .line(a, b): geometry = .line(from: shift(a), to: shift(b))
        case let .arrow(a, b): geometry = .arrow(from: shift(a), to: shift(b))
        case let .polyline(points): geometry = .polyline(points.map(shift))
        case let .text(anchor, plain): geometry = .text(anchor: shift(anchor), plain: plain)
        case let .step(center, value, series, caption):
            geometry = .step(center: shift(center), value: value, series: series, caption: caption)
        default: return false
        }
        do { try replace(.init(id: id, geometry: geometry, style: mark.style)) }
        catch EditError.invalidGeometry { return false }
        return true
    }

    /// Rotates line or arrow geometry by a clockwise quarter-turn in image coordinates.
    public mutating func rotateDirectedMarkClockwise(id: UUID) throws -> Bool {
        guard let mark = marks.first(where: { $0.id == id }) else { return false }
        let start: Point, end: Point
        let make: (Point, Point) -> Geometry
        switch mark.geometry {
        case let .line(from, to): (start, end, make) = (from, to, Geometry.line)
        case let .arrow(from, to): (start, end, make) = (from, to, Geometry.arrow)
        default: return false
        }
        let cx = start.x + (end.x - start.x) / 2
        let cy = start.y + (end.y - start.y) / 2
        func rotate(_ point: Point) -> Point { .init(x: cx - (point.y - cy), y: cy + (point.x - cx)) }
        do { try replace(.init(id: id, geometry: make(rotate(start), rotate(end)), style: mark.style)) }
        catch EditError.invalidGeometry { return false }
        return true
    }

    /// Recolors one existing vector shape while retaining geometry and the other stroke properties.
    public mutating func recolorVectorMark(id: UUID, red: UInt8, green: UInt8, blue: UInt8) throws -> Bool {
        guard let mark = marks.first(where: { $0.id == id }) else { return false }
        switch mark.geometry {
        case .rectangle, .ellipse, .line, .arrow, .pencil, .polyline: break
        case .highlight, .text, .step: return false
        }
        return try recolor(mark, red: red, green: green, blue: blue)
    }

    package mutating func recolorText(id: UUID, color: Style) throws -> Bool {
        guard let mark = marks.first(where: { $0.id == id }), case .text = mark.geometry else { return false }
        return try recolor(mark, red: color.red, green: color.green, blue: color.blue)
    }

    package mutating func recolorStep(id: UUID, color: Style) throws -> Bool {
        guard let mark = marks.first(where: { $0.id == id }), case .step = mark.geometry else { return false }
        return try recolor(mark, red: color.red, green: color.green, blue: color.blue)
    }

    private mutating func recolor(_ mark: Mark, red: UInt8, green: UInt8, blue: UInt8) throws -> Bool {
        let original = mark.style
        let style = Style(red: red, green: green, blue: blue, alpha: original.alpha,
                          strokeWidth: original.strokeWidth, linePattern: original.linePattern)
        guard style != original else { return false }
        try replace(.init(id: mark.id, geometry: mark.geometry, style: style))
        return true
    }

    /// Updates one existing vector's width and pattern, preserving its ink and geometry.
    public mutating func restyleVectorStroke(id: UUID, width: Double, pattern: LinePattern) throws -> Bool {
        guard let mark = marks.first(where: { $0.id == id }) else { return false }
        switch mark.geometry {
        case .rectangle, .ellipse, .line, .arrow, .pencil, .polyline: break
        case .highlight, .text, .step: return false
        }
        let original = mark.style
        let style = Style(red: original.red, green: original.green, blue: original.blue,
                          alpha: original.alpha, strokeWidth: width, linePattern: pattern)
        guard style != original else { return false }
        do { try replace(.init(id: id, geometry: mark.geometry, style: style)) }
        catch EditError.invalidStyle { return false }
        return true
    }

    public enum LayerDirection: Sendable { case raise, lower }

    @discardableResult
    public mutating func moveLayer(id: UUID, direction: LayerDirection) -> Bool {
        guard let index = marks.firstIndex(where: { $0.id == id }) else { return false }
        let adjacent = index + (direction == .raise ? 1 : -1)
        guard marks.indices.contains(adjacent) else { return false }
        record(Edit(index: index, before: nil, after: nil, swapWith: adjacent))
        return true
    }

    public mutating func undo() {
        guard let edit = undoStack.popLast() else { return }
        apply(edit, forward: false)
        redoStack.append(edit)
    }

    public mutating func redo() {
        guard let edit = redoStack.popLast() else { return }
        apply(edit, forward: true)
        undoStack.append(edit)
    }

    private mutating func record(_ edit: Edit) {
        apply(edit, forward: true)
        redoStack.removeAll()
        undoStack.append(edit)
        if undoStack.count > Self.maximumHistory { undoStack.removeFirst() }
    }

    private mutating func apply(_ edit: Edit, forward: Bool) {
        if let adjacent = edit.swapWith {
            marks.swapAt(edit.index, adjacent)
            return
        }
        let old = forward ? edit.before : edit.after
        let new = forward ? edit.after : edit.before
        if old != nil { marks.remove(at: edit.index) }
        if let new { marks.insert(new, at: edit.index) }
    }

    private func validate(_ mark: Mark) throws {
        guard (1...16).contains(mark.style.strokeWidth) else { throw EditError.invalidStyle }
        let valid: Bool
        switch mark.geometry {
        case .rectangle(let start, let end), .ellipse(let start, let end):
            valid = contains(start) && contains(end) && start.x != end.x && start.y != end.y
        case .line(let start, let end), .arrow(let start, let end):
            valid = contains(start) && contains(end) && start != end
        case .step(let center, let value, let series, let caption):
            valid = contains(center) && center.x < Double(width) && center.y < Double(height)
                && (1...Self.maximumStepValue).contains(value) && AnnotationLabel.acceptsCaption(caption)
                && !marks.contains { existing in
                    guard existing.id != mark.id, case .step(_, let assigned, let assignedSeries, _) = existing.geometry else { return false }
                    return assigned == value && assignedSeries == series
                }
        case .text(let anchor, let plain):
            valid = contains(anchor) && anchor.x < Double(width) && anchor.y < Double(height)
                && AnnotationLabel.accepts(plain)
        case .polyline(let points):
            valid = (2...64).contains(points.count) && points.allSatisfy(contains)
                && zip(points, points.dropFirst()).allSatisfy { $0 != $1 }
        case .pencil(let points), .highlight(let points):
            valid = (1...Self.maximumPencilPoints).contains(points.count) && points.allSatisfy(contains)
        }
        guard valid else { throw EditError.invalidGeometry }
    }

    private func contains(_ point: Point) -> Bool {
        // Endpoints can land exactly on the far edge. The renderer clips the stroke to the canvas.
        (0...Double(width)).contains(point.x) && (0...Double(height)).contains(point.y)
    }
}
