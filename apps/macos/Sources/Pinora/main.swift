import AppKit
import Carbon
import CoreGraphics
import ImageIO
import PinoraCaptureCore
import UniformTypeIdentifiers

let app = NSApplication.shared
private let controller = CaptureController()
app.delegate = controller
app.setActivationPolicy(.accessory)
app.run()

@MainActor
private enum LocalSelectionSizes {
    static let key = "namedSelectionSizes.v1"
    static var current: [NamedSelectionSize] { NamedSelectionSize.decode(UserDefaults.standard.data(forKey: key)) }

    static func store(_ sizes: [NamedSelectionSize]) -> Bool {
        guard let data = NamedSelectionSize.encode(sizes) else { return false }
        if sizes.isEmpty { UserDefaults.standard.removeObject(forKey: key) }
        else { UserDefaults.standard.set(data, forKey: key) }
        return true
    }
}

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
    private let source: CGImage
    private var loupeEnabled: Bool
    private var loupePointer: CGPoint?
    private var loupeTracking: NSTrackingArea?
    private let imageWidth: Int
    private let imageHeight: Int

    init(frame: CGRect, image: CGImage, loupeEnabled: Bool, complete: @escaping (SelectionAction, CGRect?) -> Void) {
        self.source = image
        self.loupeEnabled = loupeEnabled
        self.image = NSImage(cgImage: image, size: frame.size)
        self.imageWidth = image.width
        self.imageHeight = image.height
        self.complete = complete
        super.init(frame: frame)
        setAccessibilityLabel("Drag to select a region. Drag inside to move it or drag a corner to resize. Right-click or press Command-A to select the entire current display. Right-click the selection to fit an aspect ratio or choose an exact size. Use arrows to move, Shift plus an arrow to move faster. Control plus an arrow expands an edge; add Shift to shrink it. Press L to toggle the magnifier. Press Escape to cancel.")
    }

    required init?(coder: NSCoder) { nil }
    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func resetCursorRects() { addCursorRect(bounds, cursor: .crosshair) }
    override func keyDown(with event: NSEvent) {
        if event.charactersIgnoringModifiers?.lowercased() == "l",
           event.modifierFlags.intersection([.command, .control, .option]).isEmpty {
            if !event.isARepeat {
                loupeEnabled.toggle()
                loupePointer = loupeEnabled
                    ? window.map { convert($0.mouseLocationOutsideOfEventStream, from: nil) }
                    : nil
                needsDisplay = true
            }
            return
        }
        let modifiers = event.modifierFlags.intersection([.shift, .control, .option, .command])
        if modifiers == .command, event.charactersIgnoringModifiers?.lowercased() == "a" {
            if !event.isARepeat { selectEntireDisplay() }
            return
        }
        if modifiers == .control || modifiers == [.control, .shift] {
            let shrinking = modifiers.contains(.shift)
            switch Int(event.keyCode) {
            case Int(kVK_LeftArrow): resizeSelection(edge: .left, shrinking: shrinking); return
            case Int(kVK_RightArrow): resizeSelection(edge: .right, shrinking: shrinking); return
            case Int(kVK_UpArrow): resizeSelection(edge: .top, shrinking: shrinking); return
            case Int(kVK_DownArrow): resizeSelection(edge: .bottom, shrinking: shrinking); return
            default: break
            }
        }
        if modifiers == .shift {
            switch Int(event.keyCode) {
            case Int(kVK_LeftArrow): nudge(x: -1, y: 0, fast: true); return
            case Int(kVK_RightArrow): nudge(x: 1, y: 0, fast: true); return
            case Int(kVK_UpArrow): nudge(x: 0, y: -1, fast: true); return
            case Int(kVK_DownArrow): nudge(x: 0, y: 1, fast: true); return
            default: break
            }
        }
        interpretKeyEvents([event])
    }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let loupeTracking { removeTrackingArea(loupeTracking) }
        let area = NSTrackingArea(rect: .zero, options: [.inVisibleRect, .activeInKeyWindow, .mouseMoved,
                                                         .mouseEnteredAndExited, .enabledDuringMouseDrag],
                                  owner: self, userInfo: nil)
        addTrackingArea(area)
        loupeTracking = area
    }

    override func mouseEntered(with event: NSEvent) { updateLoupePointer(event) }
    override func mouseMoved(with event: NSEvent) { updateLoupePointer(event) }
    override func mouseExited(with event: NSEvent) {
        if loupePointer != nil {
            loupePointer = nil
            needsDisplay = true
        }
    }

    private func updateLoupePointer(_ event: NSEvent) {
        guard loupeEnabled else { return }
        loupePointer = convert(event.locationInWindow, from: nil)
        needsDisplay = true
    }

    override func draw(_ dirtyRect: NSRect) {
        image.draw(in: bounds, from: .zero, operation: .copy, fraction: 1, respectFlipped: true, hints: nil)
        let shade = NSBezierPath(rect: bounds)
        shade.windingRule = .evenOdd
        let selected = drag == nil ? selectedBox : draftBox
        var badge: CGRect?
        if let box = selected {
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
            badge = drawSizeBadge(for: box)
        } else {
            NSColor.black.withAlphaComponent(0.20).setFill()
            shade.fill()
        }
        drawLoupe(selection: selected, badge: badge)
    }

    override func mouseDown(with event: NSEvent) {
        updateLoupePointer(event)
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
        updateLoupePointer(event)
        guard let drag else { return }
        draftBox = geometry.update(drag, to: convert(event.locationInWindow, from: nil))
        needsDisplay = true
    }

    override func mouseUp(with event: NSEvent) {
        updateLoupePointer(event)
        guard let drag else { return }
        let box = geometry.update(drag, to: convert(event.locationInWindow, from: nil))
        self.drag = nil
        draftBox = nil
        if geometry.isValid(box) { selectedBox = box }
        refreshToolbar()
    }

    private func cropPixels(for box: CGRect) -> CGRect? {
        CaptureImage.pixelCrop(from: box.origin, to: CGPoint(x: box.maxX, y: box.maxY),
                               displaySize: bounds.size, imageWidth: imageWidth, imageHeight: imageHeight)
    }

    private func drawSizeBadge(for box: CGRect) -> CGRect? {
        guard let pixels = cropPixels(for: box) else { return nil }
        let label = "\(Int(pixels.width)) × \(Int(pixels.height)) px" as NSString
        let attributes: [NSAttributedString.Key: Any] = [
            .font: NSFont.monospacedDigitSystemFont(ofSize: 11, weight: .semibold),
            .foregroundColor: NSColor.white
        ]
        let text = label.size(withAttributes: attributes)
        let size = CGSize(width: ceil(text.width) + 14, height: ceil(text.height) + 8)
        guard let frame = SelectionSizeBadgeLayout.frame(for: box, within: bounds, size: size,
                                                          avoiding: toolbar.isHidden ? nil : toolbar.frame)
        else { return nil }
        NSColor.black.withAlphaComponent(0.82).setFill()
        NSBezierPath(roundedRect: frame, xRadius: 5, yRadius: 5).fill()
        label.draw(at: CGPoint(x: frame.minX + 7, y: frame.minY + 4), withAttributes: attributes)
        return frame
    }

    private func drawLoupe(selection: CGRect?, badge: CGRect?) {
        guard loupeEnabled, let point = loupePointer,
              let sample = SelectionLoupe(point: point, bounds: bounds, width: imageWidth, height: imageHeight)
        else { return }
        let cell: CGFloat = 8
        let rim: CGFloat = 3
        let size = CGSize(width: sample.sample.width * cell + 2 * rim,
                          height: sample.sample.height * cell + 2 * rim)
        let blockers = [badge, toolbar.isHidden ? nil : toolbar.frame].compactMap { $0 }
        guard let frame = SelectionLoupe.frame(around: point, within: bounds, size: size,
                                              selection: selection, avoiding: blockers),
              let nearest = source.cropping(to: sample.sample),
              let context = NSGraphicsContext.current else { return }
        NSColor.black.setFill()
        NSBezierPath(roundedRect: frame, xRadius: 3, yRadius: 3).fill()
        let region = frame.insetBy(dx: rim, dy: rim)
        let image = NSImage(cgImage: nearest, size: sample.sample.size)
        let interpolation = context.imageInterpolation
        context.imageInterpolation = .none
        image.draw(in: region, from: .zero, operation: .copy, fraction: 1, respectFlipped: true, hints: nil)
        context.imageInterpolation = interpolation
        let target = CGRect(x: region.minX + sample.target.x * cell, y: region.minY + sample.target.y * cell,
                            width: cell, height: cell).insetBy(dx: 0.5, dy: 0.5)
        NSColor.black.setStroke()
        NSBezierPath(rect: target).stroke()
        NSColor.white.setStroke()
        NSBezierPath(rect: target.insetBy(dx: 1, dy: 1)).stroke()
    }

    private func refreshToolbar() {
        defer { needsDisplay = true }
        currentCrop = nil
        toolbar.isHidden = true
        guard let box = selectedBox, let crop = cropPixels(for: box) else { return }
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

    private func nudge(x: Int, y: Int, fast: Bool = false) {
        guard drag == nil, let selectedBox else { return }
        self.selectedBox = geometry.keyboardNudged(selectedBox, dx: x, dy: y, fast: fast)
        refreshToolbar()
    }

    override func menu(for event: NSEvent) -> NSMenu? {
        let point = convert(event.locationInWindow, from: nil)
        guard window?.isVisible == true, drag == nil, bounds.contains(point) else {
            return super.menu(for: event)
        }
        let menu = NSMenu(title: "Selection")
        let entireDisplay = NSMenuItem(title: "Select Entire Current Display",
                                       action: #selector(selectEntireDisplayFromMenu(_:)), keyEquivalent: "")
        entireDisplay.target = self
        entireDisplay.representedObject = NSValue(rect: bounds)
        menu.addItem(entireDisplay)
        guard let box = selectedBox, box.contains(point), let crop = cropPixels(for: box) else { return menu }
        let aspects = SelectionAspect.allCases.filter { $0.inscribedCrop(in: crop) != nil }
        if !aspects.isEmpty { menu.addItem(.separator()) }
        for aspect in aspects {
            let item = NSMenuItem(title: "Fit " + aspect.title, action: #selector(fitAspect(_:)), keyEquivalent: "")
            item.target = self
            item.tag = aspect.rawValue
            item.representedObject = NSValue(rect: crop)
            menu.addItem(item)
        }
        let raster = CGSize(width: imageWidth, height: imageHeight)
        let sizes = NSMenu(title: "Exact Selection Size")
        for size in SelectionSizePreset.allCases where size.crop(centeredOn: crop, within: raster) != nil {
            let item = NSMenuItem(title: size.title, action: #selector(applySelectionSize(_:)), keyEquivalent: "")
            item.target = self
            item.tag = size.rawValue
            item.representedObject = NSValue(rect: crop)
            sizes.addItem(item)
        }
        for size in LocalSelectionSizes.current where size.crop(centeredOn: crop, within: raster) != nil {
            let item = NSMenuItem(title: size.title, action: #selector(applyNamedSelectionSize(_:)), keyEquivalent: "")
            item.target = self
            item.representedObject = NamedSelectionChoice(size: size, crop: crop)
            sizes.addItem(item)
        }
        if !sizes.items.isEmpty {
            let parent = NSMenuItem(title: "Exact Selection Size", action: nil, keyEquivalent: "")
            parent.submenu = sizes
            menu.addItem(parent)
        }
        return menu
    }

    private struct NamedSelectionChoice {
        let size: NamedSelectionSize
        let crop: CGRect
    }

    @objc private func applyNamedSelectionSize(_ sender: NSMenuItem) {
        let raster = CGSize(width: imageWidth, height: imageHeight)
        guard window?.isVisible == true, drag == nil, let selectedBox, let crop = cropPixels(for: selectedBox),
              let choice = sender.representedObject as? NamedSelectionChoice, choice.crop == crop,
              LocalSelectionSizes.current.contains(choice.size),
              let target = choice.size.crop(centeredOn: crop, within: raster),
              let box = KeyboardSelectionResize.viewBox(for: target, in: bounds, image: raster),
              cropPixels(for: box) == target else { return }
        self.selectedBox = box
        refreshToolbar()
    }

    @objc private func applySelectionSize(_ sender: NSMenuItem) {
        let raster = CGSize(width: imageWidth, height: imageHeight)
        guard window?.isVisible == true, drag == nil, let selectedBox, let crop = cropPixels(for: selectedBox),
              (sender.representedObject as? NSValue)?.rectValue == crop,
              let size = SelectionSizePreset(rawValue: sender.tag),
              let target = size.crop(centeredOn: crop, within: raster),
              let box = KeyboardSelectionResize.viewBox(for: target, in: bounds, image: raster),
              cropPixels(for: box) == target else { return }
        self.selectedBox = box
        refreshToolbar()
    }

    @objc private func selectEntireDisplayFromMenu(_ sender: NSMenuItem) {
        guard (sender.representedObject as? NSValue)?.rectValue == bounds else { return }
        selectEntireDisplay()
    }

    private func selectEntireDisplay() {
        guard window?.isVisible == true, drag == nil,
              let fullBox = CaptureImage.fullDisplaySelection(in: bounds, imageWidth: imageWidth, imageHeight: imageHeight)
        else { return }
        selectedBox = fullBox
        refreshToolbar()
    }

    @objc private func fitAspect(_ sender: NSMenuItem) {
        guard window?.isVisible == true, drag == nil, let selectedBox, let crop = cropPixels(for: selectedBox),
              (sender.representedObject as? NSValue)?.rectValue == crop,
              let aspect = SelectionAspect(rawValue: sender.tag),
              let target = aspect.inscribedCrop(in: crop) else { return }
        let raster = CGSize(width: imageWidth, height: imageHeight)
        guard let box = KeyboardSelectionResize.viewBox(for: target, in: bounds, image: raster),
              cropPixels(for: box) == target else { return }
        self.selectedBox = box
        refreshToolbar()
    }

    private func resizeSelection(edge: KeyboardSelectionResize.Edge, shrinking: Bool) {
        guard drag == nil, let selectedBox, let crop = cropPixels(for: selectedBox) else { return }
        let image = CGRect(x: 0, y: 0, width: imageWidth, height: imageHeight)
        guard let target = KeyboardSelectionResize.target(crop, edge: edge, shrinking: shrinking, within: image),
              let box = KeyboardSelectionResize.viewBox(for: target, in: bounds, image: image.size),
              cropPixels(for: box) == target else { return }
        self.selectedBox = box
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
private final class CaptureController: NSObject, NSApplicationDelegate, NSWindowDelegate, NSMenuDelegate {
    private var status: NSStatusItem?
    private let defaultRegionDelayKey = "defaultRegionDelay"
    private let delayClock = ContinuousClock()
    private var delayedCapture: (id: UUID, task: Task<Void, Never>)?
    private var cancelDelayItem: NSMenuItem?
    private var captureMenuIsOpen = false
    private let shortcutPreference = "captureShortcut.v1"
    private var shortcutMenu: NSMenu?
    private var shortcutResult: ShortcutRegistration = .registered
    private lazy var shortcut = CaptureShortcutController { [weak self] in
        self?.startCapture(waitForMenu: false)
    }
    private var selection: SelectionWindow?
    private var annotationEditor: AnnotationEditorPanel?
    private var ocrProgress: CaptureOCRProgress?
    private var pins: [UUID: (panel: PinnedCapturePanel, pixels: Int)] = [:]
    private var quickSaveFolder: URL?
    private var quickSaveTask: Task<URL, Error>?
    private var annotationToken: UUID?
    private var whiteboardToken: UUID?
    private var whiteboardCreation: Task<CGImage?, Never>?
    private var crossOverlay: CrossDisplayOverlay?
    private var crossSelection: CrossDisplaySelection?
    private var crossCaptureGate = CrossDisplayCaptureGate()
    private var busy = false
    private var displayRevision: UInt64 = 0

    func applicationDidFinishLaunching(_ notification: Notification) {
        let status = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        self.status = status
        status.button?.image = NSImage(systemSymbolName: "viewfinder", accessibilityDescription: "Pinora")
        status.button?.toolTip = "Pinora"
        let menu = NSMenu()
        menu.delegate = self
        let capture = NSMenuItem(title: "Capture Region…", action: #selector(captureRegion), keyEquivalent: "")
        capture.target = self
        menu.addItem(capture)
        let loupe = NSMenuItem(title: "Capture Region with Magnifier…", action: #selector(captureRegionWithLoupe), keyEquivalent: "")
        loupe.target = self
        menu.addItem(loupe)
        let delayedItem = NSMenuItem(title: "Capture Region After…", action: nil, keyEquivalent: "")
        let delayedMenu = NSMenu(title: "Capture Region After")
        for seconds in DelayedCapture.presets {
            let item = NSMenuItem(title: "\(seconds) Seconds", action: #selector(scheduleDelayedCapture(_:)), keyEquivalent: "")
            item.tag = seconds
            item.target = self
            delayedMenu.addItem(item)
        }
        delayedItem.submenu = delayedMenu
        menu.addItem(delayedItem)
        let defaultDelay = NSMenuItem(title: "Default Delay for Capture Region Menu", action: nil, keyEquivalent: "")
        let defaultDelayMenu = NSMenu(title: "Default Delay")
        for seconds in DelayedCapture.defaultRange {
            let label = seconds == 0 ? "Immediately" : "\(seconds) s"
            let item = NSMenuItem(title: label, action: #selector(setDefaultRegionDelay(_:)), keyEquivalent: "")
            item.tag = seconds
            item.target = self
            item.state = seconds == defaultRegionDelay ? .on : .off
            defaultDelayMenu.addItem(item)
        }
        defaultDelay.submenu = defaultDelayMenu
        menu.addItem(defaultDelay)
        let editSizes = NSMenuItem(title: "Manage Exact Sizes…", action: #selector(manageExactSizes), keyEquivalent: "")
        editSizes.target = self
        menu.addItem(editSizes)
        let cancelDelay = NSMenuItem(title: "Cancel Delayed Capture", action: #selector(cancelDelayedCapture), keyEquivalent: "")
        cancelDelay.target = self
        cancelDelay.isHidden = true
        cancelDelayItem = cancelDelay
        menu.addItem(cancelDelay)
        let across = NSMenuItem(title: "Capture Across Displays…", action: #selector(captureAcrossDisplays), keyEquivalent: "")
        across.target = self
        menu.addItem(across)
        let whiteboard = NSMenuItem(title: "New Whiteboard…", action: #selector(openWhiteboard), keyEquivalent: "")
        whiteboard.target = self
        menu.addItem(whiteboard)
        let quickSaveSettings = NSMenuItem(title: "Choose Quick Save Folder…", action: #selector(configureQuickSaveFolder), keyEquivalent: "")
        quickSaveSettings.target = self
        menu.addItem(quickSaveSettings)
        let shortcutItem = NSMenuItem(title: "Capture Shortcut", action: nil, keyEquivalent: "")
        let shortcutMenu = NSMenu(title: "Capture Shortcut")
        self.shortcutMenu = shortcutMenu
        shortcutItem.submenu = shortcutMenu
        menu.addItem(shortcutItem)
        restoreShortcut()
        rebuildShortcutMenu()
        menu.addItem(.separator())
        let about = NSMenuItem(title: "About Pinora…", action: #selector(showAbout), keyEquivalent: "")
        about.target = self
        menu.addItem(about)
        menu.addItem(withTitle: "Quit Pinora", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q")
        status.menu = menu
        let workspace = NSWorkspace.shared.notificationCenter
        workspace.addObserver(self, selector: #selector(handleCaptureSessionInterruption(_:)),
                              name: NSWorkspace.willSleepNotification, object: nil)
        workspace.addObserver(self, selector: #selector(handleCaptureSessionInterruption(_:)),
                              name: NSWorkspace.sessionDidResignActiveNotification, object: nil)
    }

    func applicationWillTerminate(_ notification: Notification) {
        whiteboardToken = nil
        whiteboardCreation?.cancel()
        cancelDelayedCapture()
        NSWorkspace.shared.notificationCenter.removeObserver(self)
        shortcut.stop()
        quickSaveTask?.cancel()
        annotationEditor?.invalidate()
        ocrProgress?.stop()
        for pin in Array(pins.values) { pin.panel.close() }
        pins.removeAll()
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

    func menuWillOpen(_ menu: NSMenu) {
        captureMenuIsOpen = true
    }

    func menuDidClose(_ menu: NSMenu) {
        captureMenuIsOpen = false
    }

    @objc private func scheduleDelayedCapture(_ sender: NSMenuItem) {
        guard DelayedCapture.presets.contains(sender.tag) else { return }
        scheduleRegionCapture(after: sender.tag)
    }

    private var defaultRegionDelay: Int {
        DelayedCapture.decodeDefault(UserDefaults.standard.object(forKey: defaultRegionDelayKey) as? String)
    }

    @objc private func setDefaultRegionDelay(_ sender: NSMenuItem) {
        guard DelayedCapture.defaultRange.contains(sender.tag) else { return }
        if sender.tag == 0 { UserDefaults.standard.removeObject(forKey: defaultRegionDelayKey) }
        else { UserDefaults.standard.set(String(sender.tag), forKey: defaultRegionDelayKey) }
        sender.menu?.items.forEach { $0.state = $0.tag == sender.tag ? .on : .off }
    }

    private func scheduleRegionCapture(after seconds: Int) {
        let start = delayClock.now
        guard !busy, let intent = DelayedCapture(seconds: seconds, now: .zero, displayRevision: displayRevision)
        else { return }
        cancelDelayedCapture()
        let id = UUID()
        let task = Task { [weak self] in
            while !Task.isCancelled {
                guard let self, self.delayedCapture?.id == id else { return }
                let decision = intent.decision(now: start.duration(to: self.delayClock.now),
                                               displayRevision: self.displayRevision,
                                               menuIsOpen: self.captureMenuIsOpen)
                switch decision {
                case .wait(let remaining):
                    self.showDelayCountdown(remaining)
                case .discard:
                    self.clearDelayedCapture()
                    return
                case .capture:
                    self.clearDelayedCapture()
                    self.startCapture(waitForMenu: false)
                    return
                }
                do {
                    try await Task.sleep(for: .milliseconds(100))
                } catch { return }
            }
        }
        delayedCapture = (id, task)
        showDelayCountdown(seconds)
    }

    @objc private func handleCaptureSessionInterruption(_ notification: Notification) {
        cancelDelayedCapture()
    }

    @objc private func cancelDelayedCapture() {
        guard let delayedCapture else { return }
        delayedCapture.task.cancel()
        clearDelayedCapture()
    }

    private func clearDelayedCapture() {
        delayedCapture = nil
        cancelDelayItem?.isHidden = true
        status?.button?.title = ""
        status?.button?.imagePosition = .imageOnly
        status?.length = NSStatusItem.squareLength
        status?.button?.toolTip = "Pinora"
    }

    private func showDelayCountdown(_ remaining: Int) {
        let label = "\(remaining)s"
        guard status?.button?.title != label else { return }
        status?.length = NSStatusItem.variableLength
        status?.button?.imagePosition = .imageLeft
        status?.button?.title = label
        status?.button?.toolTip = "Pinora: capture in \(remaining) seconds"
        cancelDelayItem?.isHidden = false
    }

    @objc private func captureRegion() {
        let seconds = defaultRegionDelay
        if seconds == 0 { startCapture(waitForMenu: true) }
        else { scheduleRegionCapture(after: seconds) }
    }
    @objc private func captureRegionWithLoupe() { startCapture(waitForMenu: true, loupeEnabled: true) }

    @objc private func captureAcrossDisplays() {
        cancelDelayedCapture()
        guard !busy else { return }
        busy = true
        guard CGPreflightScreenCaptureAccess() else {
            defer { busy = false }
            explainPermission()
            return
        }
        let revision = displayRevision
        guard let screens = currentCaptureScreens(), screens.count > 1,
              CaptureDisplayLayout(screens: screens, revision: revision) != nil else {
            defer { busy = false }
            showAlert("Across-display capture is unavailable", "Connect two or more extended displays and try again.")
            return
        }
        let overlay = CrossDisplayOverlay(frames: screens.map(\.globalFrame), onGesture: { [weak self] gesture in
            self?.handleCrossDisplay(gesture, screens: screens, revision: revision)
        }, onCancel: { [weak self] in self?.cancelCrossDisplay() })
        crossOverlay = overlay
        overlay.show()
    }

    private func currentCaptureScreens() -> [CaptureDisplayLayout.Screen]? {
        let screens = NSScreen.screens
        let result = screens.compactMap { screen -> CaptureDisplayLayout.Screen? in
            guard let id = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber else {
                return nil
            }
            return .init(id: id.uint32Value, globalFrame: screen.frame, scale: screen.backingScaleFactor)
        }
        return result.count == screens.count ? result.sorted { $0.id < $1.id } : nil
    }

    private func handleCrossDisplay(_ gesture: CrossDisplayOverlay.Gesture,
                                    screens: [CaptureDisplayLayout.Screen], revision: UInt64) {
        guard crossOverlay != nil else { return }
        guard displayRevision == revision, currentCaptureScreens() == screens else {
            cancelCrossDisplay()
            return
        }
        switch gesture {
        case let .begin(point):
            crossSelection = .init(anchor: point, screens: screens, revision: revision)
        case let .drag(point):
            crossSelection?.drag(to: point, screens: screens, revision: revision)
        case let .end(point):
            crossSelection?.drag(to: point, screens: screens, revision: revision)
            if let request = crossSelection?.finish(screens: screens, revision: revision) {
                crossCaptureGate.begin()
                closeCrossDisplayOverlay()
                Task { await captureAndExportCrossDisplay(request, revision: revision) }
                return
            }
            crossSelection = nil
        }
        crossOverlay?.update(selection: crossSelection?.preview)
    }

    private func closeCrossDisplayOverlay() {
        let overlay = crossOverlay
        crossOverlay = nil
        crossSelection = nil
        overlay?.close()
    }

    private func cancelCrossDisplay() {
        guard crossOverlay != nil else { return }
        closeCrossDisplayOverlay()
        busy = false
    }

    private func captureAndExportCrossDisplay(_ request: CrossDisplaySelection.Request, revision: UInt64) async {
        defer {
            crossCaptureGate.clear()
            busy = false
        }
        let currentLayout: () -> Bool = {
            guard let screens = self.currentCaptureScreens() else { return false }
            return self.displayRevision == revision && request.isCurrent(screens: screens, revision: revision)
        }
        let current: () -> Bool = { self.crossCaptureGate.allowsAcquisition && currentLayout() }
        let canExport: () -> Bool = { self.crossCaptureGate.allowsOutput && currentLayout() }
        do {
            try await Task.sleep(for: .milliseconds(70))
            guard current(), CGPreflightScreenCaptureAccess() else { return }
            var images: [UInt32: CGImage] = [:]
            var remaining = DisplayMosaic.pixelLimit
            for id in request.displayIDs {
                guard let image = try await ScreenCaptureAdapter.capture(displayID: id, maximumPixels: remaining, isCurrent: current),
                      current() else {
                    if current() { showAlert("Could not capture the selection", "The display frames were unavailable or too large.") }
                    return
                }
                guard image.width > 0, image.height > 0, image.width <= remaining / image.height else {
                    showAlert("Could not capture the selection", "The captured display frames were too large.")
                    return
                }
                images[id] = image
                remaining -= image.width * image.height
            }
            guard current(), let screens = currentCaptureScreens() else { return }
            let dimensions = images.mapValues {
                CaptureDisplayLayout.FrameDimensions(width: $0.width, height: $0.height, revision: revision)
            }
            guard let mosaic = request.makeMosaic(frames: dimensions, screens: screens, revision: revision) else { return }
            let frozen = images
            let png = await Task.detached(priority: .userInitiated) {
                var frames: [UInt32: DisplayMosaic.RGBAFrame] = [:]
                for (id, image) in frozen {
                    guard let frame = MosaicImage.frame(from: image, revision: revision) else { return nil as Data? }
                    frames[id] = frame
                }
                guard let result = mosaic.render(frames: frames, currentRevision: revision) else { return nil }
                return MosaicImage.png(from: result)
            }.value
            guard current() else { return }
            guard let png else {
                showAlert("Could not prepare the screenshot", "No screenshot was exported.")
                return
            }
            guard crossCaptureGate.enterOutput() else { return }
            await offerOutput(png, revision: revision, isCurrent: canExport, allowsAnnotation: true)
        } catch {
            if current() { showAlert("Could not capture the selection", "No screenshot was exported.") }
        }
    }

    private func startCapture(waitForMenu: Bool, loupeEnabled: Bool = false) {
        cancelDelayedCapture()
        guard !busy else { return }
        busy = true
        let pointer = NSEvent.mouseLocation
        let revision = displayRevision
        Task {
            // Let the status-item menu finish closing before requesting the still frame.
            if waitForMenu { try? await Task.sleep(for: .milliseconds(180)) }
            await beginCapture(at: pointer, revision: revision, loupeEnabled: loupeEnabled)
        }
    }

    private func beginCapture(at point: CGPoint, revision: UInt64, loupeEnabled: Bool) async {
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
            guard let image = try await ScreenCaptureAdapter.capture(displayID: displayID, isCurrent: {
                self.displayRevision == revision
            }) else {
                busy = false
                return
            }
            guard displayRevision == revision, NSScreen.screens.contains(where: {
                ($0.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? NSNumber)?.uint32Value
                    == displayID && $0.frame == frame && $0.backingScaleFactor == scale
            }) else {
                busy = false
                return
            }
            showSelection(image: image, frame: frame, loupeEnabled: loupeEnabled)
        } catch ScreenCaptureAdapter.Failure.displayUnavailable {
            busy = false
            showAlert("Display unavailable", "Open Pinora on an available display and try again.")
        } catch {
            busy = false
            showAlert("Could not capture the display", "Check your screen recording settings and try again.")
        }
    }

    private func showSelection(image: CGImage, frame: CGRect, loupeEnabled: Bool) {
        let window = SelectionWindow(contentRect: frame, styleMask: .borderless, backing: .buffered, defer: false)
        window.setFrame(frame, display: false)
        window.isReleasedWhenClosed = false
        window.sharingType = .none
        window.level = .screenSaver
        window.collectionBehavior = [.moveToActiveSpace, .fullScreenAuxiliary]
        window.delegate = self
        window.autorecalculatesKeyViewLoop = false
        let view = SelectionView(frame: CGRect(origin: .zero, size: frame.size), image: image, loupeEnabled: loupeEnabled) { [weak self] action, crop in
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
        whiteboardToken = nil
        whiteboardCreation?.cancel()
        cancelDelayedCapture()
        displayRevision &+= 1
        quickSaveTask?.cancel()
        annotationEditor?.invalidate()
        ocrProgress?.stop()
        cancelCrossDisplay()
        guard selection != nil else { return }
        closeSelection()
        busy = false
    }

    func applicationDidResignActive(_ notification: Notification) {
        cancelCrossDisplay()
        crossCaptureGate.deactivate()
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
            if action == .annotate {
                await annotate(png, revision: revision, isCurrent: { self.displayRevision == revision })
            } else {
                await export(png, action: action, revision: revision)
            }
        }
    }

    private func annotate(_ png: Data, revision: UInt64, isCurrent: () -> Bool) async {
        guard isCurrent() else { return }
        let image = await Task.detached(priority: .userInitiated) {
            Self.decodeSelectedPNG(png, maximumPixels: DisplayMosaic.pixelLimit)
        }.value
        guard isCurrent() else { return }
        guard let image else {
            showAlert("Could not open annotations", "No screenshot was exported.")
            return
        }
        let edited = await showAnnotationEditor(image)
        let prepared = await PreparedAnnotationOutput.prepare(applied: edited, isCurrent: isCurrent) { image in
            await Task.detached(priority: .userInitiated) {
                CaptureImage.png(from: image, crop: CGRect(x: 0, y: 0, width: image.width, height: image.height))
            }.value
        }
        switch prepared {
        case .unavailable: return
        case .encodingFailed:
            showAlert("Could not prepare annotations", "No screenshot was exported.")
        case let .ready(output):
            await offerAnnotationOutput(output, revision: revision, isCurrent: isCurrent)
        }
    }

    private func offerAnnotationOutput(_ result: PreparedAnnotationOutput, revision: UInt64,
                                       isCurrent: () -> Bool) async {
        await offerOutput(result.png, revision: revision, isCurrent: isCurrent, allowsAnnotation: false)
    }

    @objc private func manageExactSizes() {
        guard !busy, delayedCapture == nil else { return }
        busy = true
        defer { busy = false }
        let existing = LocalSelectionSizes.current
        let chooser = NSAlert()
        chooser.messageText = "Manage Exact Sizes"
        chooser.informativeText = "Only the name and pixel dimensions are saved locally."
        chooser.addButton(withTitle: "Cancel")
        chooser.addButton(withTitle: "Add…").isEnabled = existing.count < NamedSelectionSize.maxCount
        chooser.addButton(withTitle: "Delete…").isEnabled = !existing.isEmpty
        NSApp.activate()
        switch chooser.runModal() {
        case .alertSecondButtonReturn:
            let form = NSAlert()
            form.messageText = "Add an Exact Size"
            form.informativeText = "Enter a unique name (up to 64 UTF-8 bytes) and dimensions from 1 to 8192 pixels."
            form.addButton(withTitle: "Save")
            form.addButton(withTitle: "Cancel")
            let container = NSView(frame: CGRect(x: 0, y: 0, width: 240, height: 82))
            func field(_ placeholder: String, y: CGFloat) -> NSTextField {
                let field = NSTextField(frame: CGRect(x: 0, y: y, width: 240, height: 24))
                field.placeholderString = placeholder
                field.setAccessibilityLabel(placeholder)
                container.addSubview(field)
                return field
            }
            let name = field("Name", y: 58)
            let width = field("Width (pixels)", y: 29)
            let height = field("Height (pixels)", y: 0)
            name.nextKeyView = width
            width.nextKeyView = height
            form.accessoryView = container
            form.window.initialFirstResponder = name
            guard form.runModal() == .alertFirstButtonReturn else { return }
            let current = LocalSelectionSizes.current
            guard let w = NamedSelectionSize.parsePixels(width.stringValue),
                  let h = NamedSelectionSize.parsePixels(height.stringValue),
                  let entry = NamedSelectionSize(name: name.stringValue, width: w, height: h),
                  LocalSelectionSizes.store(current + [entry]) else {
                showAlert("Could not add exact size", "Check the dimensions and use a unique name. Up to eight sizes can be saved.")
                return
            }
        case .alertThirdButtonReturn:
            let form = NSAlert()
            form.messageText = "Delete an Exact Size"
            form.addButton(withTitle: "Cancel")
            form.addButton(withTitle: "Delete")
            let choices = NSPopUpButton(frame: CGRect(x: 0, y: 0, width: 260, height: 26), pullsDown: false)
            choices.setAccessibilityLabel("Saved size to delete")
            choices.addItems(withTitles: existing.map(\.title))
            form.accessoryView = choices
            guard form.runModal() == .alertSecondButtonReturn,
                  existing.indices.contains(choices.indexOfSelectedItem) else { return }
            _ = LocalSelectionSizes.store(LocalSelectionSizes.current.filter { $0 != existing[choices.indexOfSelectedItem] })
        default: break
        }
    }

    @objc private func openWhiteboard() {
        cancelDelayedCapture()
        guard !busy else { return }
        busy = true
        let token = UUID()
        let revision = displayRevision
        whiteboardToken = token
        Task {
            defer {
                if whiteboardToken == token { whiteboardToken = nil }
                busy = false
            }
            let isCurrent = { self.whiteboardToken == token && self.displayRevision == revision }
            guard isCurrent(), let setup = WhiteboardSetup().choose(isCurrent: isCurrent), isCurrent() else { return }
            let creation = Task.detached(priority: .userInitiated) {
                guard !Task.isCancelled else { return nil as CGImage? }
                let image = setup.image()
                return Task.isCancelled ? nil : image
            }
            whiteboardCreation = creation
            let source = await creation.value
            whiteboardCreation = nil
            guard isCurrent() else { return }
            guard let source else {
                showAlert("Could not create the whiteboard", "No image was created or exported.")
                return
            }
            let title = "Whiteboard (\(setup.width) × \(setup.height) px)"
            guard let edited = await showAnnotationEditor(source, whiteboardTitle: title), isCurrent() else { return }
            let png = await Task.detached(priority: .userInitiated) {
                CaptureImage.png(from: edited, crop: CGRect(x: 0, y: 0, width: edited.width, height: edited.height))
            }.value
            guard isCurrent() else { return }
            guard let png else {
                showAlert("Could not prepare the whiteboard", "No image was exported.")
                return
            }
            await offerOutput(png, revision: revision, isCurrent: isCurrent, allowsAnnotation: false, whiteboard: true)
        }
    }

    private func showAnnotationEditor(_ image: CGImage, whiteboardTitle: String? = nil) async -> CGImage? {
        guard annotationEditor == nil else { return nil }
        return await withCheckedContinuation { continuation in
            let token = UUID()
            guard let editor = AnnotationEditorPanel(source: image, completion: { [weak self] outcome in
                guard let self, self.annotationToken == token else {
                    continuation.resume(returning: nil)
                    return
                }
                self.annotationEditor = nil
                self.annotationToken = nil
                switch outcome {
                case let .applied(image): continuation.resume(returning: image)
                case .cancelled: continuation.resume(returning: nil)
                }
            }) else {
                showAlert("Could not open annotations", whiteboardTitle != nil
                          ? "This whiteboard cannot be edited. No image was exported."
                          : "This screenshot cannot be edited. No screenshot was exported.")
                continuation.resume(returning: nil)
                return
            }
            if let whiteboardTitle { editor.window?.title = whiteboardTitle }
            annotationEditor = editor
            annotationToken = token
            NSApp.activate()
            editor.showWindow(nil)
            editor.window?.center()
            editor.window?.makeKeyAndOrderFront(nil)
        }
    }

    private func offerOutput(_ png: Data, revision: UInt64, isCurrent: () -> Bool,
                             allowsAnnotation: Bool, whiteboard: Bool = false) async {
        guard isCurrent() else { return }
        NSApp.activate()
        let alert = NSAlert()
        alert.messageText = whiteboard ? "The whiteboard is ready" : "The screenshot is ready"
        alert.addButton(withTitle: "Cancel").keyEquivalent = "\u{1b}"
        alert.addButton(withTitle: "Copy").keyEquivalent = ""
        alert.addButton(withTitle: "Save…").keyEquivalent = ""
        if !whiteboard {
            alert.addButton(withTitle: "Quick Save PNG").keyEquivalent = ""
            alert.addButton(withTitle: "Pin Screenshot").keyEquivalent = ""
            alert.addButton(withTitle: "Recognize Text…").keyEquivalent = ""
            alert.addButton(withTitle: "Scan QR Code…").keyEquivalent = ""
            if allowsAnnotation { alert.addButton(withTitle: "Annotate…").keyEquivalent = "" }
            alert.addButton(withTitle: "Scan Barcode (Code 128)…").keyEquivalent = ""
        }
        alert.window.defaultButtonCell = nil
        let response = alert.runModal()
        guard isCurrent() else { return }
        if response == .alertSecondButtonReturn { await export(png, action: .copy, revision: revision, isCurrent: isCurrent) }
        if response == .alertThirdButtonReturn { await export(png, action: .save, revision: revision, isCurrent: isCurrent) }
        guard !whiteboard else { return }
        let firstResponse = NSApplication.ModalResponse.alertFirstButtonReturn.rawValue
        if response.rawValue == firstResponse + 3 {
            await export(png, action: .quickSave, revision: revision, isCurrent: isCurrent)
        }
        if response.rawValue == firstResponse + 4 {
            await export(png, action: .pin, revision: revision, isCurrent: isCurrent)
        }
        if response.rawValue == firstResponse + 5 {
            await export(png, action: .recognizeText, revision: revision, isCurrent: isCurrent)
        }
        if response.rawValue == firstResponse + 6 {
            await export(png, action: .scanQR, revision: revision, isCurrent: isCurrent)
        }
        if allowsAnnotation, response.rawValue == firstResponse + 7 {
            await annotate(png, revision: revision, isCurrent: isCurrent)
        }
        if response.rawValue == firstResponse + (allowsAnnotation ? 8 : 7) {
            await recognizeText(png, revision: revision, isCurrent: isCurrent, mode: .code128)
        }
    }

    private func export(_ png: Data, action: SelectionAction, revision: UInt64, isCurrent: () -> Bool = { true }) async {
        guard displayRevision == revision, isCurrent() else { return }
        switch action {
        case .copy:
            NSPasteboard.general.clearContents()
            if !NSPasteboard.general.setData(png, forType: .png) {
                showAlert("Could not copy the screenshot", "The clipboard did not accept the PNG.")
            }
        case .save:
            let panel = CaptureSavePanel(allowsWebP: true)
            guard let (url, options) = panel.selectDestination(), displayRevision == revision, isCurrent() else { return }
            guard options.format.acceptsDestination(url) else {
                showAlert("File name does not match the selected format", "No screenshot was saved. Choose a matching file extension.")
                return
            }
            let data: Data
            switch options {
            case .png:
                data = png
            case .jpeg(let quality):
                let jpeg = await Task.detached(priority: .userInitiated) {
                    CaptureJPEG.encode(fromPNG: png, quality: quality)
                }.value
                guard displayRevision == revision, isCurrent() else { return }
                guard let jpeg else {
                    showAlert("Could not encode JPEG", "No screenshot was saved.")
                    return
                }
                data = jpeg
            case .webp:
                let worker = Task.detached(priority: .userInitiated) {
                    CaptureWebPExport.encodeSelectedPNG(png)
                }
                let webp = await withTaskCancellationHandler {
                    await worker.value
                } onCancel: {
                    worker.cancel()
                }
                guard !Task.isCancelled, displayRevision == revision, isCurrent() else { return }
                guard let webp else {
                    showAlert("Could not encode lossless WebP",
                              "No screenshot was saved. Use a smaller selection (up to 8.29 million pixels) or choose PNG.")
                    return
                }
                data = webp
            }
            // NSSavePanel owns the ordinary explicit replacement confirmation.
            // This is not a quick-save destination or an automatic filename.
            do { try data.write(to: url, options: .atomic) }
            catch { showAlert("Could not save the screenshot", "Choose a different destination and try again.") }
        case .quickSave:
            await quickSave(png, revision: revision, isCurrent: isCurrent)
        case .pin:
            await pin(png, revision: revision, isCurrent: isCurrent)
        case .recognizeText:
            await recognizeText(png, revision: revision, isCurrent: isCurrent)
        case .scanQR:
            await recognizeText(png, revision: revision, isCurrent: isCurrent, mode: .qr)
        case .annotate, .cancel:
            break
        }
    }

    private enum LocalRecognitionMode: Sendable {
        case text, qr, code128

        var labels: (title: String, progress: String, failure: String, emptyTitle: String, empty: String, results: String) {
            switch self {
            case .text: ("Recognize Text", "Recognizing text on this Mac…", "Could not recognize text",
                         "No text to show", "No text was recognized.", "Recognized Text")
            case .qr: ("Scan QR Code", "Scanning QR codes on this Mac…", "Could not scan QR codes",
                       "No QR results", "No text QR payload was detected.", "QR Code Results")
            case .code128: ("Scan Barcode (Code 128)", "Scanning Code 128 barcodes on this Mac…",
                            "Could not scan Code 128 barcodes", "No Code 128 results",
                            "No Code 128 barcode text was detected.", "Code 128 Barcode Results")
            }
        }
    }

    private func recognizeText(_ png: Data, revision: UInt64, isCurrent: () -> Bool,
                               mode: LocalRecognitionMode = .text) async {
        guard displayRevision == revision, isCurrent() else { return }
        let labels = mode.labels
        let languages = Locale.preferredLanguages
        let worker = Task.detached(priority: .userInitiated) {
            try Task.checkCancellation()
            guard let image = Self.decodeSelectedPNG(png, maximumPixels: CaptureOCRResult.maximumInputPixels) else {
                return nil as CaptureOCRResult?
            }
            switch mode {
            case .text: return try OfflineTextRecognition.recognize(image, preferredLanguages: languages)
            case .qr: return try OfflineTextRecognition.scanQR(image)
            case .code128: return try CaptureCode128.scan(image)
            }
        }
        let progress = CaptureOCRProgress(title: labels.title, message: labels.progress,
                                          onCancel: { worker.cancel() })
        ocrProgress = progress
        NSApp.activate()
        progress.window?.center()
        progress.showWindow(nil)
        let result = await worker.result
        progress.dismiss()
        ocrProgress = nil
        guard !worker.isCancelled, displayRevision == revision, isCurrent() else { return }
        switch result {
        case .failure(let error):
            if error is CaptureCode128.Unsupported {
                showAlert(labels.failure, "This system does not support Code 128 recognition.")
            } else {
                showAlert(labels.failure, "Try again with a clearer selection.")
            }
        case .success(nil):
            showAlert("Cannot recognize this selection", "Choose a smaller screenshot (up to 16 million pixels).")
        case let .success(.some(output)):
            guard !output.text.isEmpty else {
                showAlert(labels.emptyTitle, output.truncated ? "The result exceeded the output limit." : labels.empty)
                return
            }
            let alert = NSAlert()
            alert.messageText = labels.results
            alert.informativeText = output.truncated ? "Only the first part of the recognized text is shown." : "Recognized on this Mac."
            let area = NSScrollView(frame: CGRect(x: 0, y: 0, width: 460, height: 235))
            area.hasVerticalScroller = true
            area.borderType = .bezelBorder
            let text = NSTextView(frame: area.contentView.bounds)
            text.string = output.text
            text.font = .systemFont(ofSize: 13)
            text.isEditable = false
            text.isRichText = false
            text.isAutomaticLinkDetectionEnabled = false
            // Keep the clipboard behind the guarded Copy All response, not NSTextView actions.
            text.isSelectable = false
            text.isVerticallyResizable = true
            text.autoresizingMask = [.width]
            text.textContainer?.widthTracksTextView = true
            area.documentView = text
            alert.accessoryView = area
            alert.addButton(withTitle: "Close").keyEquivalent = "\u{1b}"
            alert.addButton(withTitle: "Copy All").keyEquivalent = ""
            alert.window.defaultButtonCell = nil
            guard alert.runModal() == .alertSecondButtonReturn, displayRevision == revision, isCurrent() else { return }
            NSPasteboard.general.clearContents()
            if !NSPasteboard.general.setString(output.text, forType: .string) {
                showAlert("Could not copy recognized text", "The clipboard did not accept the text.")
            }
        }
    }

    private nonisolated static func decodeSelectedPNG(_ png: Data, maximumPixels: Int) -> CGImage? {
        guard let input = CGImageSourceCreateWithData(png as CFData, nil),
              CGImageSourceGetType(input) as String? == UTType.png.identifier,
              CGImageSourceGetCount(input) == 1,
              let properties = CGImageSourceCopyPropertiesAtIndex(input, 0, nil) as? [String: Any],
              let width = properties[kCGImagePropertyPixelWidth as String] as? Int,
              let height = properties[kCGImagePropertyPixelHeight as String] as? Int,
              width > 0, height > 0, width <= maximumPixels / height else { return nil }
        return CGImageSourceCreateImageAtIndex(input, 0, nil)
    }

    private func pin(_ png: Data, revision: UInt64, isCurrent: () -> Bool) async {
        let used = pins.values.reduce(0) { $0 + $1.pixels }
        guard pins.count < PinnedCaptureLayout.maxPins, used < PinnedCaptureLayout.maxPixels else {
            showAlert("Pin limit reached", "Close one or more pinned screenshots and try again.")
            return
        }
        let available = PinnedCaptureLayout.maxPixels - used
        let image = await Task.detached(priority: .userInitiated) {
            Self.decodeSelectedPNG(png, maximumPixels: available)
        }.value
        guard displayRevision == revision, isCurrent() else { return }
        let currentPixels = pins.values.reduce(0) { $0 + $1.pixels }
        let point = NSEvent.mouseLocation
        let target = NSScreen.screens.first(where: { $0.frame.contains(point) }) ?? NSScreen.main
        guard let image, let target,
              let pixels = PinnedCaptureLayout.pixelCount(width: image.width, height: image.height,
                                                          count: pins.count, usedPixels: currentPixels),
              let frame = PinnedCaptureLayout.initialFrame(width: max(120, image.width), height: max(100, image.height),
                                                           usable: target.visibleFrame.insetBy(dx: 24, dy: 24)) else {
            showAlert("Could not pin the screenshot", "The screenshot exceeds the pin budget or no display is available.")
            return
        }
        let id = UUID()
        let panel = PinnedCapturePanel(image: image, frame: frame, onClose: { [weak self] in
            self?.pins.removeValue(forKey: id)
        })
        pins[id] = (panel, pixels)
        panel.present()
    }

    @objc private func configureQuickSaveFolder() {
        cancelDelayedCapture()
        guard !busy else { return }
        busy = true
        defer { busy = false }
        if let folder = chooseQuickSaveFolder() { quickSaveFolder = folder }
    }

    private func chooseQuickSaveFolder() -> URL? {
        let panel = NSOpenPanel()
        panel.title = "Choose Quick Save Folder"
        panel.message = "Choose a private local folder. Pinora will use it only until the app is closed."
        panel.prompt = "Choose"
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.allowsMultipleSelection = false
        panel.directoryURL = quickSaveFolder
        guard panel.runModal() == .OK else { return nil }
        return panel.url
    }

    private func quickSave(_ png: Data, revision: UInt64, isCurrent: () -> Bool) async {
        guard let folder = quickSaveFolder ?? chooseQuickSaveFolder(),
              displayRevision == revision, isCurrent() else { return }
        let timestamp = Date()
        let worker = Task.detached(priority: .userInitiated) {
            try QuickSavePublisher.publish(png, to: folder, at: timestamp, format: .png)
        }
        quickSaveTask = worker
        defer { quickSaveTask = nil }
        do {
            _ = try await worker.value
            guard displayRevision == revision, isCurrent() else { return }
            quickSaveFolder = folder
        } catch is CancellationError {
            return
        } catch {
            guard displayRevision == revision, isCurrent() else { return }
            quickSaveFolder = nil
            showAlert("Could not quick-save the screenshot", "No screenshot was saved. Choose a private local folder and try again.")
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

    @objc private func showAbout() {
        guard !busy, delayedCapture == nil else { return }
        busy = true
        defer { busy = false }
        let metadata = AboutMetadata(info: Bundle.main.infoDictionary ?? [:])
        showAlert("About Pinora", "Version: \(metadata.version ?? "Unavailable")\nBuild: \(metadata.build ?? "Unavailable")")
    }

    private func showAlert(_ title: String, _ detail: String) {
        NSApp.activate()
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = detail
        alert.runModal()
    }
}
