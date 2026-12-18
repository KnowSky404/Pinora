import AppKit
import CoreGraphics

@MainActor
final class PinnedCapturePanel: NSWindowController, NSWindowDelegate {
    private let imageView = NSImageView(frame: .zero)
    private let opacityMenu = NSPopUpButton(frame: CGRect(x: 0, y: 0, width: 88, height: 24), pullsDown: false)
    private var onClose: (() -> Void)?

    init(image: CGImage, frame: CGRect, onClose: @escaping () -> Void) {
        self.onClose = onClose
        let panel = NSPanel(contentRect: frame, styleMask: [.titled, .closable, .resizable, .nonactivatingPanel],
                            backing: .buffered, defer: true)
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
        panel.contentView = content
        configureOpacity(in: panel)
        panel.setFrame(frame, display: false)
    }

    required init?(coder: NSCoder) { nil }

    private func configureOpacity(in panel: NSPanel) {
        for percent in [20, 50, 75, 100] {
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

    @objc private func changeOpacity() {
        guard let percent = opacityMenu.selectedItem?.tag, [20, 50, 75, 100].contains(percent) else { return }
        imageView.alphaValue = CGFloat(percent) / 100
    }

    func present() { window?.orderFrontRegardless() }

    func windowWillClose(_ notification: Notification) {
        let completion = onClose
        onClose = nil
        completion?()
    }
}
