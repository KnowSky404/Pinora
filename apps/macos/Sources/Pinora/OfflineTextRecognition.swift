import AppKit
import CoreGraphics
import PinoraCaptureCore
import Vision

enum OfflineTextRecognition {
    nonisolated static func recognize(_ image: CGImage, preferredLanguages: [String]) throws -> CaptureOCRResult {
        try Task.checkCancellation()
        let request = VNRecognizeTextRequest()
        request.recognitionLevel = .accurate
        let supported = (try? request.supportedRecognitionLanguages()) ?? []
        let languages = CaptureOCRResult.languages(preferred: preferredLanguages, supported: supported)
        if !languages.isEmpty { request.recognitionLanguages = languages }
        let handler = VNImageRequestHandler(cgImage: image, orientation: .up, options: [:])
        try handler.perform([request])
        // A synchronous Vision call might still finish after the user cancels.
        try Task.checkCancellation()
        let lines = (request.results ?? []).lazy.compactMap { $0.topCandidates(1).first?.string }
        return CaptureOCRResult.assemble(Array(lines.prefix(513)))
    }

    nonisolated static func scanQR(_ image: CGImage) throws -> CaptureOCRResult {
        try Task.checkCancellation()
        let request = VNDetectBarcodesRequest()
        request.symbologies = [.qr]
        let handler = VNImageRequestHandler(cgImage: image, orientation: .up, options: [:])
        try handler.perform([request])
        try Task.checkCancellation()
        let payloads = (request.results ?? []).lazy.compactMap { observation in
            observation.symbology == .qr ? observation.payloadStringValue : nil
        }
        return CaptureOCRResult.assembleQR(Array(payloads))
    }
}

@MainActor
final class CaptureOCRProgress: NSWindowController, NSWindowDelegate {
    private var onCancel: (() -> Void)?

    init(title: String = "Recognize Text", message: String = "Recognizing text on this Mac…",
         onCancel: @escaping () -> Void) {
        self.onCancel = onCancel
        let panel = NSPanel(contentRect: CGRect(x: 0, y: 0, width: 330, height: 100),
                            styleMask: [.titled, .closable], backing: .buffered, defer: true)
        super.init(window: panel)
        panel.isReleasedWhenClosed = false
        panel.delegate = self
        panel.title = title
        let content = NSView()
        let status = NSTextField(labelWithString: message)
        let cancel = NSButton(title: "Cancel", target: self, action: #selector(stop))
        cancel.keyEquivalent = "\u{1b}"
        let stack = NSStackView(views: [status, cancel])
        stack.orientation = .vertical
        stack.spacing = 12
        stack.translatesAutoresizingMaskIntoConstraints = false
        content.addSubview(stack)
        NSLayoutConstraint.activate([
            stack.centerXAnchor.constraint(equalTo: content.centerXAnchor),
            stack.centerYAnchor.constraint(equalTo: content.centerYAnchor)
        ])
        panel.contentView = content
    }

    required init?(coder: NSCoder) { nil }

    @objc func stop() {
        cancelOnce()
        close()
    }

    func dismiss() {
        onCancel = nil
        close()
    }

    func windowWillClose(_ notification: Notification) { cancelOnce() }

    private func cancelOnce() {
        let callback = onCancel
        onCancel = nil
        callback?()
    }
}
