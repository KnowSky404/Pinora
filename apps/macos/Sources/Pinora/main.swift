import AppKit
import CoreGraphics
import PinoraCaptureCore
import ScreenCaptureKit
import UniformTypeIdentifiers

let app = NSApplication.shared
private let controller = CaptureController()
app.delegate = controller
app.setActivationPolicy(.accessory)
app.run()

@MainActor
private final class SelectionWindow: NSWindow {
    override var canBecomeKey: Bool { true }
}

@MainActor
private final class SelectionView: NSView {
    private let image: NSImage
    private var start: CGPoint?
    private var end: CGPoint?
    private let complete: (CGRect?) -> Void
    private let imageWidth: Int
    private let imageHeight: Int

    init(frame: CGRect, image: CGImage, complete: @escaping (CGRect?) -> Void) {
        self.image = NSImage(cgImage: image, size: frame.size)
        self.imageWidth = image.width
        self.imageHeight = image.height
        self.complete = complete
        super.init(frame: frame)
        setAccessibilityLabel("Drag to select a screenshot region. Press Escape to cancel.")
    }

    required init?(coder: NSCoder) { nil }
    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func resetCursorRects() { addCursorRect(bounds, cursor: .crosshair) }

    override func draw(_ dirtyRect: NSRect) {
        image.draw(in: bounds, from: .zero, operation: .copy, fraction: 1, respectFlipped: true, hints: nil)
        let shade = NSBezierPath(rect: bounds)
        shade.windingRule = .evenOdd
        if let start, let end {
            let selection = CGRect(x: min(start.x, end.x), y: min(start.y, end.y),
                                   width: abs(end.x - start.x), height: abs(end.y - start.y)).intersection(bounds)
            if !selection.isEmpty { shade.appendRect(selection) }
            NSColor.black.withAlphaComponent(0.36).setFill()
            shade.fill()
            if !selection.isEmpty {
                NSColor.white.setStroke()
                NSBezierPath(rect: selection).stroke()
            }
        } else {
            NSColor.black.withAlphaComponent(0.20).setFill()
            shade.fill()
        }
    }

    override func mouseDown(with event: NSEvent) {
        start = convert(event.locationInWindow, from: nil)
        end = start
        needsDisplay = true
    }

    override func mouseDragged(with event: NSEvent) {
        end = convert(event.locationInWindow, from: nil)
        needsDisplay = true
    }

    override func mouseUp(with event: NSEvent) {
        guard let start else { return }
        let end = convert(event.locationInWindow, from: nil)
        complete(CaptureImage.pixelCrop(from: start, to: end, displaySize: bounds.size,
                                        imageWidth: imageWidth, imageHeight: imageHeight))
    }

    override func cancelOperation(_ sender: Any?) { complete(nil) }
}

@MainActor
private final class CaptureController: NSObject, NSApplicationDelegate, NSWindowDelegate {
    private var status: NSStatusItem?
    private var selection: SelectionWindow?
    private var busy = false
    private var displayRevision: UInt64 = 0

    func applicationDidFinishLaunching(_ notification: Notification) {
        let status = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        self.status = status
        status.button?.image = NSImage(systemSymbolName: "viewfinder", accessibilityDescription: "Pinora")
        status.button?.toolTip = "Pinora"
        let menu = NSMenu()
        let capture = NSMenuItem(title: "Capture Region…", action: #selector(captureRegion), keyEquivalent: "")
        capture.target = self
        menu.addItem(capture)
        menu.addItem(.separator())
        menu.addItem(withTitle: "Quit Pinora", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        status.menu = menu
    }

    @objc private func captureRegion() {
        guard !busy else { return }
        busy = true
        let pointer = NSEvent.mouseLocation
        let revision = displayRevision
        Task {
            // Let the status-item menu finish closing before requesting the still frame.
            try? await Task.sleep(for: .milliseconds(180))
            await beginCapture(at: pointer, revision: revision)
        }
    }

    private func beginCapture(at point: CGPoint, revision: UInt64) async {
        guard displayRevision == revision else {
            busy = false
            return
        }
        guard CGPreflightScreenCaptureAccess() else {
            defer { busy = false }
            explainPermission()
            return
        }
        guard let screen = NSScreen.screens.first(where: { $0.frame.contains(point) }),
              let id = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber else {
            busy = false
            return
        }
        let displayID = id.uint32Value
        let frame = screen.frame
        let scale = screen.backingScaleFactor
        do {
            let sources = try await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true)
            guard let display = sources.displays.first(where: { $0.displayID == displayID }) else {
                busy = false
                showAlert("Display unavailable", "Open Pinora on an available display and try again.")
                return
            }
            guard displayRevision == revision else {
                busy = false
                return
            }
            let ownProcess = sources.applications.filter { $0.processID == ProcessInfo.processInfo.processIdentifier }
            let filter = SCContentFilter(display: display, excludingApplications: ownProcess, exceptingWindows: [])
            let config = SCStreamConfiguration()
            config.width = Int((filter.contentRect.width * CGFloat(filter.pointPixelScale)).rounded())
            config.height = Int((filter.contentRect.height * CGFloat(filter.pointPixelScale)).rounded())
            guard config.width > 0, config.height > 0 else {
                busy = false
                return
            }
            config.showsCursor = false
            let image = try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
            guard displayRevision == revision, NSScreen.screens.contains(where: {
                ($0.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.uint32Value
                    == displayID && $0.frame == frame && $0.backingScaleFactor == scale
            }) else {
                busy = false
                return
            }
            showSelection(image: image, frame: frame)
        } catch {
            busy = false
            showAlert("Could not capture the display", "Check your screen recording settings and try again.")
        }
    }

    private func showSelection(image: CGImage, frame: CGRect) {
        let window = SelectionWindow(contentRect: frame, styleMask: .borderless, backing: .buffered, defer: false)
        window.setFrame(frame, display: false)
        window.isReleasedWhenClosed = false
        window.sharingType = .none
        window.level = .screenSaver
        window.collectionBehavior = [.moveToActiveSpace, .fullScreenAuxiliary]
        window.delegate = self
        let view = SelectionView(frame: CGRect(origin: .zero, size: frame.size), image: image) { [weak self] crop in
            self?.finishSelection(image: image, crop: crop)
        }
        window.contentView = view
        selection = window
        NSApp.activate()
        window.makeKeyAndOrderFront(nil)
        window.makeFirstResponder(view)
    }

    func applicationDidChangeScreenParameters(_ notification: Notification) {
        displayRevision &+= 1
        guard selection != nil else { return }
        closeSelection()
        busy = false
    }

    func windowDidResignKey(_ notification: Notification) {
        guard let window = notification.object as? NSWindow, window === selection else { return }
        closeSelection()
        busy = false
    }

    private func closeSelection() {
        let window = selection
        selection = nil
        window?.delegate = nil
        window?.close()
    }

    private func finishSelection(image: CGImage, crop: CGRect?) {
        guard selection != nil else { return }
        closeSelection()
        guard let crop else {
            busy = false
            return
        }
        let revision = displayRevision
        Task {
            let png = await Task.detached(priority: .userInitiated) {
                CaptureImage.png(from: image, crop: crop)
            }.value
            defer { busy = false }
            guard displayRevision == revision else { return }
            guard let png else {
                showAlert("Could not prepare the screenshot", "No screenshot was exported.")
                return
            }
            export(png, dimensions: "\(Int(crop.width)) × \(Int(crop.height)) pixels", revision: revision)
        }
    }

    private func export(_ png: Data, dimensions: String, revision: UInt64) {
        let alert = NSAlert()
        alert.messageText = "Export screenshot?"
        alert.informativeText = dimensions
        alert.addButton(withTitle: "Discard").keyEquivalent = "\u{1b}"
        alert.addButton(withTitle: "Copy PNG").keyEquivalent = ""
        alert.addButton(withTitle: "Save PNG…").keyEquivalent = ""
        let action = alert.runModal()
        guard displayRevision == revision else { return }
        switch action {
        case .alertSecondButtonReturn:
            NSPasteboard.general.clearContents()
            if !NSPasteboard.general.setData(png, forType: .png) {
                showAlert("Could not copy the screenshot", "The clipboard did not accept the PNG.")
            }
        case .alertThirdButtonReturn:
            let panel = NSSavePanel()
            panel.allowedContentTypes = [.png]
            panel.nameFieldStringValue = "Pinora Screenshot.png"
            guard panel.runModal() == .OK, displayRevision == revision, let url = panel.url else { return }
            do { try png.write(to: url, options: .atomic) }
            catch { showAlert("Could not save the screenshot", "Choose a different destination and try again.") }
        default:
            break
        }
    }

    private func explainPermission() {
        NSApp.activate()
        let alert = NSAlert()
        alert.messageText = "Allow screen recording?"
        alert.informativeText = """
            Nothing was captured. Allow Pinora in System Settings › Privacy & Security › Screen & System Audio Recording.
            If it is not listed after requesting access, add the staged Pinora.app manually. Quit and reopen Pinora after granting access.
            """
        alert.addButton(withTitle: "Not Now")
        alert.addButton(withTitle: "Request Permission…").keyEquivalent = ""
        guard alert.runModal() == .alertSecondButtonReturn else { return }
        // The OS dialog may not return a final authorization decision. Never resume capture from here.
        _ = CGRequestScreenCaptureAccess()
    }

    private func showAlert(_ title: String, _ detail: String) {
        NSApp.activate()
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = detail
        alert.runModal()
    }
}
