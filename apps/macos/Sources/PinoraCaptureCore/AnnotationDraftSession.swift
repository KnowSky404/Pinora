import Foundation

/// View adapters use top-left points for the displayed image itself, excluding letterboxing.
/// Each valid drag commits at most one mark in source-image pixels.
public struct AnnotationDraftSession: Sendable {
    public typealias Point = AnnotationDocument.Point

    public enum Tool: Sendable {
        case rectangle, ellipse, line, arrow, pencil, highlighter
        fileprivate var recordsSamples: Bool { self == .pencil || self == .highlighter }
    }
    public enum DraftError: Error, Equatable { case tooManyPencilPoints }

    public struct Viewport: Equatable, Sendable {
        private let left: Double
        private let top: Double
        private let right: Double
        private let bottom: Double

        public init?(x: Double, y: Double, width: Double, height: Double) {
            let right = x + width
            let bottom = y + height
            guard x.isFinite, y.isFinite, right.isFinite, bottom.isFinite,
                  right > x, bottom > y, (right - x).isFinite, (bottom - y).isFinite else { return nil }
            self.left = x
            self.top = y
            self.right = right
            self.bottom = bottom
        }

        fileprivate func imagePoint(_ point: Point, width: Int, height: Int, clamp: Bool) -> Point? {
            guard point.x.isFinite, point.y.isFinite else { return nil }
            if !clamp, !(left...right).contains(point.x) || !(top...bottom).contains(point.y) { return nil }
            let x = min(max(point.x, left), right)
            let y = min(max(point.y, top), bottom)
            return Point(x: (x - left) / (right - left) * Double(width),
                         y: (y - top) / (bottom - top) * Double(height))
        }
    }

    public private(set) var document: AnnotationDocument
    public var isDrawing: Bool { draft != nil || !vertices.isEmpty }
    public var canFinishPolyline: Bool { vertices.count >= 2 }
    public var preview: AnnotationDocument.Mark? {
        if canFinishPolyline, let style = pathStyle { return .init(geometry: .polyline(vertices), style: style) }
        return draft?.mark
    }

    private var vertices: [Point] = []
    private var pathStyle: AnnotationDocument.Style?
    private var pathViewport: Viewport?

    @discardableResult
    public mutating func addPolylineVertex(style: AnnotationDocument.Style, at point: Point, in viewport: Viewport) -> Bool {
        guard draft == nil, pathViewport == nil || pathViewport == viewport,
              vertices.count < 64, let vertex = map(point, in: viewport, clamp: false),
              vertices.last != vertex else { return false }
        if vertices.isEmpty { pathViewport = viewport; pathStyle = style }
        vertices.append(vertex)
        return true
    }

    @discardableResult
    public mutating func finishPolyline(in viewport: Viewport) throws -> Bool {
        guard pathViewport == viewport else { cancel(); return false }
        guard canFinishPolyline, let mark = preview else { return false }
        try document.append(mark)
        cancel()
        return true
    }

    private var draft: Draft?

    public init(document: AnnotationDocument) {
        self.document = document
    }

    @discardableResult
    public mutating func begin(_ tool: Tool, style: AnnotationDocument.Style, at point: Point, in viewport: Viewport) -> Bool {
        guard !isDrawing, let start = map(point, in: viewport, clamp: false) else { return false }
        draft = Draft(tool: tool, style: style, viewport: viewport, start: start)
        return true
    }

    public mutating func update(to point: Point, in viewport: Viewport) {
        guard let startedIn = draft?.viewport else { return }
        guard startedIn == viewport, let mapped = map(point, in: viewport, clamp: true) else {
            cancel()
            return
        }
        draft?.advance(to: mapped)
    }

    @discardableResult
    public mutating func finish(at point: Point, in viewport: Viewport) throws -> Bool {
        guard draft != nil else { return false }
        update(to: point, in: viewport)
        defer { cancel() }
        if draft?.tooManyPoints == true { throw DraftError.tooManyPencilPoints }
        guard let mark = preview else { return false }
        try document.append(mark)
        return true
    }

    /// A discrete explicit placement, never a drag or implicit field-submit action.
    @discardableResult
    public mutating func placeLabel(_ plain: String, style: AnnotationDocument.Style,
                                    at point: Point, in viewport: Viewport) throws -> Bool {
        guard !isDrawing, let anchor = map(point, in: viewport, clamp: false),
              anchor.x < Double(document.width), anchor.y < Double(document.height),
              AnnotationLabel.accepts(plain) else { return false }
        try document.append(.init(geometry: .text(anchor: anchor, plain: plain), style: style))
        return true
    }

    @discardableResult
    public mutating func placeStep(style: AnnotationDocument.Style, at point: Point, in viewport: Viewport,
                                   series: AnnotationDocument.StepSeries = .plain) throws -> Bool {
        guard !isDrawing, let center = map(point, in: viewport, clamp: false),
              center.x < Double(document.width), center.y < Double(document.height) else { return false }
        guard let next = document.nextStepValue(in: series) else { throw AnnotationDocument.EditError.markLimitReached }
        try document.append(.init(geometry: .step(center: center, value: next, series: series), style: style))
        return true
    }

    public mutating func cancel() {
        draft = nil
        vertices.removeAll()
        pathStyle = nil
        pathViewport = nil
    }

    @discardableResult
    public mutating func editCommittedText(expected: AnnotationDocument.Mark, plain: String) -> Bool {
        guard !isDrawing else { return false }
        return (try? document.editText(expected: expected, plain: plain)) ?? false
    }

    public mutating func editCommittedStepCaption(expected: AnnotationDocument.Mark, plain: String) -> Bool {
        guard !isDrawing else { return false }
        return (try? document.editStepCaption(expected: expected, plain: plain)) ?? false
    }

    public mutating func removeCommittedMark(id: UUID) -> Bool {
        guard !isDrawing else { return false }
        do {
            try document.remove(id: id)
            return true
        } catch { return false }
    }

    public mutating func duplicateCommittedShape(id: UUID) -> Bool {
        guard !isDrawing else { return false }
        return (try? document.duplicateShape(id: id)) ?? false
    }

    public mutating func rotateCommittedDirectedMark(id: UUID) -> Bool {
        guard !isDrawing else { return false }
        return (try? document.rotateDirectedMarkClockwise(id: id)) ?? false
    }

    public mutating func duplicateCommittedStep(id: UUID) -> Bool {
        guard !isDrawing else { return false }
        return (try? document.duplicateStep(id: id)) ?? false
    }

    public mutating func duplicateCommittedTextMark(id: UUID) -> Bool {
        guard !isDrawing else { return false }
        return (try? document.duplicateTextMark(id: id)) ?? false
    }

    public mutating func recolorCommittedVectorMark(id: UUID, color: AnnotationDocument.Style) -> Bool {
        guard !isDrawing else { return false }
        return (try? document.recolorVectorMark(id: id, red: color.red, green: color.green, blue: color.blue)) ?? false
    }

    package mutating func recolorCommittedText(id: UUID, color: AnnotationDocument.Style) -> Bool {
        guard !isDrawing else { return false }
        return (try? document.recolorText(id: id, color: color)) ?? false
    }

    package mutating func recolorCommittedStep(id: UUID, color: AnnotationDocument.Style) -> Bool {
        guard !isDrawing else { return false }
        return (try? document.recolorStep(id: id, color: color)) ?? false
    }

    package mutating func resizeCommittedText(id: UUID, strokeWidth: Int) -> Bool {
        guard !isDrawing else { return false }
        return (try? document.resizeText(id: id, strokeWidth: strokeWidth)) ?? false
    }

    package mutating func resizeCommittedStep(id: UUID, strokeWidth: Int) -> Bool {
        guard !isDrawing else { return false }
        return (try? document.resizeStep(id: id, strokeWidth: strokeWidth)) ?? false
    }

    public mutating func restyleCommittedVectorStroke(id: UUID, stroke: AnnotationDocument.Style) -> Bool {
        guard !isDrawing else { return false }
        return (try? document.restyleVectorStroke(id: id, width: stroke.strokeWidth, pattern: stroke.linePattern)) ?? false
    }

    public mutating func moveCommittedLayer(id: UUID, direction: AnnotationDocument.LayerDirection) -> Bool {
        guard !isDrawing else { return false }
        return document.moveLayer(id: id, direction: direction)
    }

    public mutating func moveCommittedShape(id: UUID, direction: AnnotationDocument.ShapeDirection) -> Bool {
        guard !isDrawing else { return false }
        return (try? document.moveShape(id: id, direction: direction)) ?? false
    }

    public mutating func undo() {
        if isDrawing { cancel() } else { document.undo() }
    }

    public mutating func redo() {
        if isDrawing { cancel() } else { document.redo() }
    }

    private func map(_ point: Point, in viewport: Viewport, clamp: Bool) -> Point? {
        viewport.imagePoint(point, width: document.width, height: document.height, clamp: clamp)
    }

    private struct Draft: Sendable {
        let viewport: Viewport
        private let id = UUID()
        private let tool: Tool
        private let style: AnnotationDocument.Style
        private let start: Point
        private var end: Point
        private var samples: [Point]
        private(set) var tooManyPoints = false

        init(tool: Tool, style: AnnotationDocument.Style, viewport: Viewport, start: Point) {
            self.tool = tool
            self.style = style
            self.viewport = viewport
            self.start = start
            self.end = start
            self.samples = tool.recordsSamples ? [start] : []
        }

        mutating func advance(to point: Point) {
            end = point
            if tool.recordsSamples, !tooManyPoints, samples.last != point {
                if samples.count == AnnotationDocument.maximumPencilPoints {
                    tooManyPoints = true
                } else {
                    samples.append(point)
                }
            }
        }

        var mark: AnnotationDocument.Mark? {
            let geometry: AnnotationDocument.Geometry
            switch tool {
            case .rectangle:
                guard start.x != end.x, start.y != end.y else { return nil }
                geometry = .rectangle(from: start, to: end)
            case .ellipse:
                guard start.x != end.x, start.y != end.y else { return nil }
                geometry = .ellipse(from: start, to: end)
            case .line:
                guard start != end else { return nil }
                geometry = .line(from: start, to: end)
            case .arrow:
                guard start != end else { return nil }
                geometry = .arrow(from: start, to: end)
            case .pencil:
                guard !tooManyPoints else { return nil }
                geometry = .pencil(samples)
            case .highlighter:
                guard !tooManyPoints else { return nil }
                geometry = .highlight(samples)
            }
            return AnnotationDocument.Mark(id: id, geometry: geometry, style: style)
        }
    }
}
