import AppKit
import PinoraCaptureCore
import UniformTypeIdentifiers

@MainActor
final class CaptureSavePanel: NSObject {
    private let panel = NSSavePanel()
    private let formats = NSPopUpButton(frame: CGRect(x: 0, y: 0, width: 200, height: 28), pullsDown: false)

    override init() {
        super.init()
        panel.nameFieldStringValue = "Pinora Screenshot"
        panel.allowedContentTypes = [.png]
        panel.allowsOtherFileTypes = false
        formats.addItems(withTitles: ["PNG", "JPEG"])
        formats.setAccessibilityLabel("Image format")
        formats.target = self
        formats.action = #selector(changeFormat)
        panel.accessoryView = formats
    }

    func selectDestination() -> (URL, CaptureSaveFormat)? {
        guard panel.runModal() == .OK, let url = panel.url, let format else { return nil }
        return (url, format)
    }

    private var format: CaptureSaveFormat? {
        CaptureSaveFormat(rawValue: formats.indexOfSelectedItem)
    }

    @objc private func changeFormat() {
        guard let format else { return }
        let name = panel.nameFieldStringValue as NSString
        if ["png", "jpg", "jpeg", "jpe"].contains(name.pathExtension.lowercased()) {
            panel.nameFieldStringValue = name.deletingPathExtension
        }
        panel.allowedContentTypes = [format == .png ? .png : .jpeg]
    }
}
