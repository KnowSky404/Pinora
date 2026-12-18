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

    public enum Geometry: Equatable, Sendable {
        case rectangle(from: Point, to: Point)
        case ellipse(from: Point, to: Point)
        case line(from: Point, to: Point)
        case arrow(from: Point, to: Point)
        case pencil([Point])
        case highlight([Point])
        case text(anchor: Point, plain: String)
        case step(center: Point, value: Int)

        fileprivate enum Kind { case rectangle, ellipse, line, arrow, pencil, highlight, text, step }
        fileprivate var kind: Kind {
            switch self {
            case .rectangle: .rectangle
            case .ellipse: .ellipse
            case .line: .line
            case .arrow: .arrow
            case .pencil: .pencil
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

    public var nextStepValue: Int? {
        let current = marks.compactMap { mark -> Int? in
            if case .step(_, let value) = mark.geometry { return value }
            return nil
        }.max() ?? 0
        return current < Self.maximumStepValue ? current + 1 : nil
    }

    private struct Edit: Sendable {
        let index: Int
        let before: Mark?
        let after: Mark?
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

    public mutating func remove(id: UUID) throws {
        guard let index = marks.firstIndex(where: { $0.id == id }) else { throw EditError.missingMark }
        record(Edit(index: index, before: marks[index], after: nil))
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
        case .step(let center, let value):
            valid = contains(center) && center.x < Double(width) && center.y < Double(height)
                && (1...Self.maximumStepValue).contains(value)
                && !marks.contains { existing in
                    guard existing.id != mark.id, case .step(_, let assigned) = existing.geometry else { return false }
                    return assigned == value
                }
        case .text(let anchor, let plain):
            valid = contains(anchor) && anchor.x < Double(width) && anchor.y < Double(height)
                && AnnotationLabel.accepts(plain)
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
