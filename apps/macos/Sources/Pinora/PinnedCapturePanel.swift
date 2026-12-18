import AppKit
import CoreGraphics

@MainActor
final class PinnedCapturePanel: NSWindowController, NSWindowDelegate {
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
        let view = NSImageView(frame: CGRect(origin: .zero, size: frame.size))
        view.image = NSImage(cgImage: image, size: frame.size)
        view.imageScaling = .scaleProportionallyUpOrDown
        view.autoresizingMask = [.width, .height]
        view.setAccessibilityLabel("Pinned screenshot")
        panel.contentView = view
        panel.setFrame(frame, display: false)
    }

    required init?(coder: NSCoder) { nil }

    func present() { window?.orderFrontRegardless() }

    func windowWillClose(_ notification: Notification) {
        let completion = onClose
        onClose = nil
        completion?()
    }
}
