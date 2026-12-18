import AppKit

@MainActor
final class CrossDisplayOverlay {
    enum Gesture {
        case begin(CGPoint), drag(CGPoint), end(CGPoint)
    }

    private var windows: [OverlayWindow] = []
    private var views: [OverlayView] = []

    init(frames: [CGRect], onGesture: @escaping (Gesture) -> Void, onCancel: @escaping () -> Void) {
        for frame in frames {
            let window = OverlayWindow(contentRect: frame, styleMask: .borderless, backing: .buffered, defer: false)
            window.setFrame(frame, display: false)
            window.isReleasedWhenClosed = false
            window.isOpaque = false
            window.backgroundColor = .clear
            window.hasShadow = false
            window.sharingType = .none
            window.level = .screenSaver
            window.collectionBehavior = [.moveToActiveSpace, .fullScreenAuxiliary]
            window.onCancel = onCancel
            let view = OverlayView(screenFrame: frame, onGesture: onGesture, onCancel: onCancel)
            window.contentView = view
            windows.append(window)
            views.append(view)
        }
    }

    func show() {
        NSApp.activate()
        for window in windows { window.orderFront(nil) }
        let pointer = NSEvent.mouseLocation
        let target = windows.first(where: { $0.frame.contains(pointer) }) ?? windows.first
        target?.makeKeyAndOrderFront(nil)
    }

    func update(selection: CGRect?) {
        for view in views { view.update(selection: selection) }
    }

    func close() {
        for window in windows { window.close() }
        windows.removeAll()
        views.removeAll()
    }

    @MainActor
    private final class OverlayWindow: NSWindow {
        var onCancel: (() -> Void)?
        override var canBecomeKey: Bool { true }

        override func sendEvent(_ event: NSEvent) {
            if event.type == .keyDown, event.keyCode == 53 {
                onCancel?()
                return
            }
            super.sendEvent(event)
        }
    }

    @MainActor
    private final class OverlayView: NSView {
        private let screenFrame: CGRect
        private let onGesture: (Gesture) -> Void
        private let onCancel: () -> Void
        private var selection: CGRect?

        init(screenFrame: CGRect, onGesture: @escaping (Gesture) -> Void, onCancel: @escaping () -> Void) {
            self.screenFrame = screenFrame
            self.onGesture = onGesture
            self.onCancel = onCancel
            super.init(frame: CGRect(origin: .zero, size: screenFrame.size))
            setAccessibilityLabel("Drag across displays to select a region. Escape cancels.")
        }

        required init?(coder: NSCoder) { nil }
        override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
        override func resetCursorRects() { addCursorRect(bounds, cursor: .crosshair) }
        override func rightMouseDown(with event: NSEvent) { onCancel() }

        override func mouseDown(with event: NSEvent) {
            if let point = window?.convertPoint(toScreen: event.locationInWindow) { onGesture(.begin(point)) }
        }

        override func mouseDragged(with event: NSEvent) {
            if let point = window?.convertPoint(toScreen: event.locationInWindow) { onGesture(.drag(point)) }
        }

        override func mouseUp(with event: NSEvent) {
            if let point = window?.convertPoint(toScreen: event.locationInWindow) { onGesture(.end(point)) }
        }

        func update(selection: CGRect?) {
            let box = selection?.intersection(screenFrame)
            self.selection = box.flatMap {
                $0.isNull || $0.isEmpty ? nil : $0.offsetBy(dx: -screenFrame.minX, dy: -screenFrame.minY)
            }
            needsDisplay = true
        }

        override func draw(_ dirtyRect: NSRect) {
            // Clear the old shade before filling the current selection path.
            NSGraphicsContext.current?.cgContext.clear(dirtyRect)
            let shade = NSBezierPath(rect: bounds)
            shade.windingRule = .evenOdd
            if let selection { shade.appendRect(selection) }
            NSColor.black.withAlphaComponent(0.25).setFill()
            shade.fill()
            if let selection {
                NSColor.white.setStroke()
                NSBezierPath(rect: selection).stroke()
            }
        }
    }
}
