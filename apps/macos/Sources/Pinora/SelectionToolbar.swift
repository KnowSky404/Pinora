import AppKit

enum SelectionAction {
    case copy, save, quickSave, annotate, pin, recognizeText, scanQR, cancel
}

@MainActor
final class SelectionToolbar: NSVisualEffectView {
    static let size = CGSize(width: 305, height: 42)
    private let perform: (SelectionAction) -> Void
    private(set) var buttons: [NSButton] = []

    init(perform: @escaping (SelectionAction) -> Void) {
        self.perform = perform
        super.init(frame: CGRect(origin: .zero, size: Self.size))
        material = .hudWindow
        blendingMode = .withinWindow
        state = .active
        wantsLayer = true
        layer?.cornerRadius = 12
        layer?.masksToBounds = true
        setAccessibilityElement(true)
        setAccessibilityRole(.toolbar)
        setAccessibilityLabel("Screenshot actions")
        let items: [(String, String, Selector)] = [
            ("document.on.document", "Copy PNG", #selector(copyPNG)),
            ("square.and.arrow.down", "Save…", #selector(saveImage)),
            ("bolt", "Quick Save PNG", #selector(quickSavePNG)),
            ("pencil.tip", "Annotate…", #selector(annotateCapture)),
            ("pin", "Pin Screenshot", #selector(pinCapture)),
            ("text.viewfinder", "Recognize Text…", #selector(recognizeCaptureText)),
            ("qrcode.viewfinder", "Scan QR Code…", #selector(scanQR)),
            ("xmark", "Cancel screenshot", #selector(cancelCapture))
        ]
        for (index, (symbol, label, action)) in items.enumerated() {
            let button = NSButton()
            button.frame = CGRect(x: 5 + 37 * index, y: 4, width: 36, height: 34)
            button.image = NSImage(systemSymbolName: symbol, accessibilityDescription: label)
            button.imagePosition = .imageOnly
            button.bezelStyle = .toolbar
            button.target = self
            button.action = action
            button.toolTip = label
            button.setAccessibilityLabel(label)
            addSubview(button)
            buttons.append(button)
        }
        setAccessibilityChildren(buttons)
    }

    required init?(coder: NSCoder) { nil }
    override func resetCursorRects() { addCursorRect(bounds, cursor: .arrow) }

    @objc private func copyPNG() { perform(.copy) }
    @objc private func saveImage() { perform(.save) }
    @objc private func quickSavePNG() { perform(.quickSave) }
    @objc private func annotateCapture() { perform(.annotate) }
    @objc private func pinCapture() { perform(.pin) }
    @objc private func recognizeCaptureText() { perform(.recognizeText) }
    @objc private func scanQR() { perform(.scanQR) }
    @objc private func cancelCapture() { perform(.cancel) }
}
