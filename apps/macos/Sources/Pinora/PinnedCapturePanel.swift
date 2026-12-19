import AppKit
import CoreGraphics
import PinoraCaptureCore

@MainActor
final class PinnedCapturePanel: NSWindowController, NSWindowDelegate {
    private let imageView = NSImageView(frame: .zero)
    private let opacityMenu = NSPopUpButton(frame: CGRect(x: 0, y: 0, width: 88, height: 24), pullsDown: false)
    private let opacityContextMenu = NSMenu(title: "Image opacity")
    private let opacityPresets = [20, 50, 75, 100]
    private var positionLock: PinnedCapturePositionLock
    private let positionMenuItem = NSMenuItem(title: "Lock Position and Size", action: nil, keyEquivalent: "")
    private var onClose: (() -> Void)?

    init(image: CGImage, frame: CGRect, onClose: @escaping () -> Void) {
        self.onClose = onClose
        let panel = NSPanel(contentRect: frame, styleMask: [.titled, .closable, .resizable, .nonactivatingPanel],
                            backing: .buffered, defer: true)
        positionLock = PinnedCapturePositionLock(movable: panel.isMovable,
                                                resizable: panel.styleMask.contains(.resizable))
        super.init(window: panel)
        panel.delegate = self
        panel.title = "Pinned Screenshot"
        panel.isReleasedWhenClosed = false
        panel.level = .floating
        panel.hidesOnDeactivate = false
        panel.sharingType = .none
        panel.isExcludedFromWindowsMenu = true
        panel.isOpaque = false
        panel.backgroundColor = .clear
        let content = NSView(frame: CGRect(origin: .zero, size: frame.size))
        let view = imageView
        view.frame = content.bounds
        view.image = NSImage(cgImage: image, size: frame.size)
        view.imageScaling = .scaleProportionallyUpOrDown
        view.autoresizingMask = [.width, .height]
        view.setAccessibilityLabel("Pinned screenshot")
        content.addSubview(view)
        installOpacityContextMenu(on: content)
        panel.contentView = content
        configureOpacity(in: panel)
        panel.setFrame(frame, display: false)
    }

    required init?(coder: NSCoder) { nil }

    private func configureOpacity(in panel: NSPanel) {
        for percent in opacityPresets {
            opacityMenu.addItem(withTitle: "\(percent)%")
            opacityMenu.itemArray.last?.tag = percent
        }
        opacityMenu.selectItem(withTag: 100)
        opacityMenu.setAccessibilityLabel("Pinned image opacity")
        opacityMenu.toolTip = "Change the pinned image opacity. Choose 100% to restore."
        opacityMenu.target = self
        opacityMenu.action = #selector(changeOpacity)
        let accessory = NSTitlebarAccessoryViewController()
        let container = NSView(frame: opacityMenu.frame)
        container.addSubview(opacityMenu)
        accessory.view = container
        accessory.layoutAttribute = .right
        panel.addTitlebarAccessoryViewController(accessory)
    }

    private func installOpacityContextMenu(on content: NSView) {
        for percent in opacityPresets {
            let title = percent == 100 ? "Restore Image Opacity (100%)" : "Image Opacity: \(percent)%"
            let item = NSMenuItem(title: title, action: #selector(selectContextOpacity(_:)), keyEquivalent: "")
            item.target = self
            item.tag = percent
            item.state = percent == 100 ? .on : .off
            opacityContextMenu.addItem(item)
        }
        opacityContextMenu.addItem(.separator())
        positionMenuItem.target = self
        positionMenuItem.action = #selector(togglePositionLock)
        opacityContextMenu.addItem(positionMenuItem)
        content.menu = opacityContextMenu
        imageView.menu = opacityContextMenu
    }

    @objc private func togglePositionLock() {
        guard let panel = window, positionLock.toggle() else { return }
        let frame = panel.frame
        panel.isMovable = positionLock.canMove
        if positionLock.canResize { panel.styleMask.insert(.resizable) }
        else { panel.styleMask.remove(.resizable) }
        if panel.frame != frame { panel.setFrame(frame, display: false) }
        positionMenuItem.title = positionLock.isLocked ? "Unlock Position and Size" : "Lock Position and Size"
    }

    @objc private func changeOpacity() {
        if let percent = opacityMenu.selectedItem?.tag { applyOpacity(percent) }
    }

    @objc private func selectContextOpacity(_ sender: NSMenuItem) {
        applyOpacity(sender.tag)
    }

    private func applyOpacity(_ percent: Int) {
        guard opacityPresets.contains(percent) else { return }
        imageView.alphaValue = CGFloat(percent) / 100
        opacityMenu.selectItem(withTag: percent)
        for item in opacityContextMenu.items where opacityPresets.contains(item.tag) {
            item.state = item.tag == percent ? .on : .off
        }
    }

    func present() { window?.orderFrontRegardless() }

    func windowWillClose(_ notification: Notification) {
        positionLock.close()
        positionMenuItem.isEnabled = false
        let completion = onClose
        onClose = nil
        completion?()
    }
}
