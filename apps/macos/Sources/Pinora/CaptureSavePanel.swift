import AppKit
import UniformTypeIdentifiers

@MainActor
final class CaptureSavePanel: NSObject {
    enum Format: Int {
        case png, jpeg

        var contentType: UTType { self == .png ? .png : .jpeg }
    }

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

    func selectDestination() -> (URL, Format)? {
        guard panel.runModal() == .OK, let url = panel.url, let format else { return nil }
        return (url, format)
    }

    private var format: Format? {
        Format(rawValue: formats.indexOfSelectedItem)
    }

    @objc private func changeFormat() {
        guard let format else { return }
        let name = panel.nameFieldStringValue as NSString
        if ["png", "jpg", "jpeg"].contains(name.pathExtension.lowercased()) {
            panel.nameFieldStringValue = name.deletingPathExtension
        }
        panel.allowedContentTypes = [format.contentType]
    }
}
