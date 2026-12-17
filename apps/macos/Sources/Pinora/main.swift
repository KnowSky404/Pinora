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
    var cancelSelection: (() -> Void)?

    override func sendEvent(_ event: NSEvent) {
        if event.type == .keyDown, event.keyCode == 53 {
            cancelSelection?()
            return
        }
        super.sendEvent(event)
    }
}

@MainActor
private final class SelectionView: NSView {
    private let image: NSImage
    private var selectedBox: CGRect?
    private var draftBox: CGRect?
    private var drag: SelectionGeometry.Drag?
    private var geometry: SelectionGeometry {
        SelectionGeometry(bounds: bounds, imageWidth: imageWidth, imageHeight: imageHeight)
    }
    private let complete: (SelectionAction, CGRect?) -> Void
    private var currentCrop: CGRect?
    private lazy var toolbar = SelectionToolbar { [weak self] action in
        guard let self else { return }
        complete(action, currentCrop)
    }
    private let imageWidth: Int
    private let imageHeight: Int

    init(frame: CGRect, image: CGImage, complete: @escaping (SelectionAction, CGRect?) -> Void) {
        self.image = NSImage(cgImage: image, size: frame.size)
        self.imageWidth = image.width
        self.imageHeight = image.height
        self.complete = complete
        super.init(frame: frame)
        setAccessibilityLabel("Drag to select a region. Drag inside to move it or drag a corner to resize. Press Escape to cancel.")
    }

    required init?(coder: NSCoder) { nil }
    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func resetCursorRects() { addCursorRect(bounds, cursor: .crosshair) }
    override func keyDown(with event: NSEvent) { interpretKeyEvents([event]) }

    override func draw(_ dirtyRect: NSRect) {
        image.draw(in: bounds, from: .zero, operation: .copy, fraction: 1, respectFlipped: true, hints: nil)
        let shade = NSBezierPath(rect: bounds)
        shade.windingRule = .evenOdd
        if let box = drag == nil ? selectedBox : draftBox {
            if !box.isEmpty { shade.appendRect(box) }
            NSColor.black.withAlphaComponent(0.36).setFill()
            shade.fill()
            if !box.isEmpty {
                NSColor.white.setStroke()
                NSBezierPath(rect: box).stroke()
            }
            if drag == nil, geometry.isValid(box) {
                NSColor.white.setFill()
                let marker = min(6, box.width / 2, box.height / 2)
                for corner in SelectionGeometry.Corner.allCases {
                    let point = corner.point(in: box)
                    let dot = CGRect(x: point.x - marker / 2, y: point.y - marker / 2,
                                     width: marker, height: marker)
                    NSBezierPath(ovalIn: dot).fill()
                }
            }
        } else {
            NSColor.black.withAlphaComponent(0.20).setFill()
            shade.fill()
        }
    }

    override func mouseDown(with event: NSEvent) {
        window?.makeFirstResponder(self)
        toolbar.isHidden = true
        currentCrop = nil
        let point = convert(event.locationInWindow, from: nil)
        let interaction = geometry.begin(at: point, selection: selectedBox)
        drag = interaction
        draftBox = geometry.update(interaction, to: point)
        needsDisplay = true
    }

    override func mouseDragged(with event: NSEvent) {
        guard let drag else { return }
        draftBox = geometry.update(drag, to: convert(event.locationInWindow, from: nil))
        needsDisplay = true
    }

    override func mouseUp(with event: NSEvent) {
        guard let drag else { return }
        let box = geometry.update(drag, to: convert(event.locationInWindow, from: nil))
        self.drag = nil
        draftBox = nil
        if geometry.isValid(box) { selectedBox = box }
        refreshToolbar()
    }

    private func refreshToolbar() {
        defer { needsDisplay = true }
        currentCrop = nil
        toolbar.isHidden = true
        guard let box = selectedBox,
              let crop = CaptureImage.pixelCrop(from: box.origin, to: CGPoint(x: box.maxX, y: box.maxY),
                                                displaySize: bounds.size, imageWidth: imageWidth,
                                                imageHeight: imageHeight) else { return }
        currentCrop = crop
        toolbar.setFrameOrigin(SelectionToolbarLayout.origin(for: box, within: bounds, size: SelectionToolbar.size))
        if toolbar.superview == nil {
            addSubview(toolbar)
            nextKeyView = toolbar.buttons.first
            for (button, next) in zip(toolbar.buttons, toolbar.buttons.dropFirst()) { button.nextKeyView = next }
            toolbar.buttons.last?.nextKeyView = self
        }
        toolbar.isHidden = false
    }

    private func nudge(x: Int, y: Int) {
        guard drag == nil, let selectedBox else { return }
        self.selectedBox = geometry.nudged(selectedBox, pixelsX: x, pixelsY: y)
        refreshToolbar()
    }

    override func moveLeft(_ sender: Any?) { nudge(x: -1, y: 0) }
    override func moveRight(_ sender: Any?) { nudge(x: 1, y: 0) }
    override func moveUp(_ sender: Any?) { nudge(x: 0, y: -1) }
    override func moveDown(_ sender: Any?) { nudge(x: 0, y: 1) }

    override func insertTab(_ sender: Any?) {
        if currentCrop != nil { window?.selectNextKeyView(self) }
    }

    override func insertBacktab(_ sender: Any?) {
        if currentCrop != nil { window?.selectPreviousKeyView(self) }
    }

    override func cancelOperation(_ sender: Any?) { complete(.cancel, nil) }
}

@MainActor
private final class CaptureController: NSObject, NSApplicationDelegate, NSWindowDelegate {
    private var status: NSStatusItem?
    private let shortcutPreference = "captureShortcut.v1"
    private var shortcutMenu: NSMenu?
    private var shortcutResult: ShortcutRegistration = .registered
    private lazy var shortcut = CaptureShortcutController { [weak self] in
        self?.startCapture(waitForMenu: false)
    }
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
        let shortcutItem = NSMenuItem(title: "Capture Shortcut", action: nil, keyEquivalent: "")
        let shortcutMenu = NSMenu(title: "Capture Shortcut")
        self.shortcutMenu = shortcutMenu
        shortcutItem.submenu = shortcutMenu
        menu.addItem(shortcutItem)
        restoreShortcut()
        rebuildShortcutMenu()
        menu.addItem(.separator())
        menu.addItem(withTitle: "Quit Pinora", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        status.menu = menu
    }

    func applicationWillTerminate(_ notification: Notification) {
        shortcut.stop()
    }

    private func restoreShortcut() {
        guard let rawValue = UserDefaults.standard.string(forKey: shortcutPreference),
              let choice = CaptureShortcut(rawValue: rawValue) else { return }
        shortcutResult = shortcut.configure(choice)
    }

    private func rebuildShortcutMenu() {
        guard let menu = shortcutMenu else { return }
        menu.removeAllItems()
        if let shortcutStatus = shortcutStatusMessage {
            let title = shortcut.hasPendingCleanup ? "Previous shortcut not released" : shortcutStatus
            let message = NSMenuItem(title: title, action: nil, keyEquivalent: "")
            message.isEnabled = false
            menu.addItem(message)
            if shortcut.hasPendingCleanup {
                let retry = NSMenuItem(title: "Retry Shortcut Cleanup", action: #selector(retryShortcutCleanup),
                                       keyEquivalent: "")
                retry.target = self
                menu.addItem(retry)
            }
            menu.addItem(.separator())
        }
        for choice in [nil] + CaptureShortcut.allCases.map(Optional.some) {
            let item = NSMenuItem(title: choice?.label ?? "Off", action: #selector(setCaptureShortcut(_:)),
                                  keyEquivalent: "")
            item.target = self
            item.representedObject = choice?.rawValue
            item.state = choice == shortcut.selected ? .on : .off
            menu.addItem(item)
        }
    }

    @objc private func setCaptureShortcut(_ sender: NSMenuItem) {
        let choice = (sender.representedObject as? String).flatMap(CaptureShortcut.init(rawValue:))
        let result = shortcut.configure(choice)
        if result == .registered {
            if let choice { UserDefaults.standard.set(choice.rawValue, forKey: shortcutPreference) }
            else { UserDefaults.standard.removeObject(forKey: shortcutPreference) }
        }
        shortcutResult = result
        rebuildShortcutMenu()
        if let shortcutStatusMessage {
            showAlert("Capture shortcut", shortcutStatusMessage)
        }
    }

    @objc private func retryShortcutCleanup() {
        shortcut.retryCleanup()
        rebuildShortcutMenu()
        if shortcut.hasPendingCleanup, let shortcutStatusMessage {
            showAlert("Capture shortcut recovery", shortcutStatusMessage)
        }
    }

    private var shortcutStatusMessage: String? {
        let registrationMessage: String?
        switch shortcutResult {
        case .registered: registrationMessage = nil
        case .conflict: registrationMessage = "Shortcut already in use. Choose a different shortcut."
        case .unavailable: registrationMessage = "macOS did not accept the shortcut. Menu capture is still available."
        }
        let cleanupMessage = shortcut.hasPendingCleanup
            ? "A previous shortcut cannot start a capture, but macOS has not released it. Retry cleanup or quit Pinora to release it."
            : nil
        let messages = [registrationMessage, cleanupMessage].compactMap { $0 }
        return messages.isEmpty ? nil : messages.joined(separator: "\n")
    }

    @objc private func captureRegion() { startCapture(waitForMenu: true) }

    private func startCapture(waitForMenu: Bool) {
        guard !busy else { return }
        busy = true
        let pointer = NSEvent.mouseLocation
        let revision = displayRevision
        Task {
            // Let the status-item menu finish closing before requesting the still frame.
            if waitForMenu { try? await Task.sleep(for: .milliseconds(180)) }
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
        window.autorecalculatesKeyViewLoop = false
        let view = SelectionView(frame: CGRect(origin: .zero, size: frame.size), image: image) { [weak self] action, crop in
            self?.finishSelection(image: image, crop: crop, action: action)
        }
        window.cancelSelection = { [weak view] in view?.cancelOperation(nil) }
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

    private func finishSelection(image: CGImage, crop: CGRect?, action: SelectionAction) {
        guard selection != nil else { return }
        closeSelection()
        guard action != .cancel, let crop else {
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
            export(png, action: action, revision: revision)
        }
    }

    private func export(_ png: Data, action: SelectionAction, revision: UInt64) {
        guard displayRevision == revision else { return }
        switch action {
        case .copy:
            NSPasteboard.general.clearContents()
            if !NSPasteboard.general.setData(png, forType: .png) {
                showAlert("Could not copy the screenshot", "The clipboard did not accept the PNG.")
            }
        case .save:
            let panel = NSSavePanel()
            panel.allowedContentTypes = [.png]
            panel.nameFieldStringValue = "Pinora Screenshot.png"
            guard panel.runModal() == .OK, displayRevision == revision, let url = panel.url else { return }
            do { try png.write(to: url, options: .atomic) }
            catch { showAlert("Could not save the screenshot", "Choose a different destination and try again.") }
        case .cancel:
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
