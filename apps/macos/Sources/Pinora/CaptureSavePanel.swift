import AppKit
import PinoraCaptureCore
import UniformTypeIdentifiers

@MainActor
final class CaptureSavePanel: NSObject {
    private let panel = NSSavePanel()
    private let formats = NSPopUpButton(frame: CGRect(x: 120, y: 35, width: 159, height: 28), pullsDown: false)
    private let qualityLabel = NSTextField(labelWithString: "")
    private let quality = NSSlider(value: Double(CaptureSaveOptions.defaultJPEGQuality),
                                   minValue: Double(CaptureSaveOptions.jpegQualityRange.lowerBound),
                                   maxValue: Double(CaptureSaveOptions.jpegQualityRange.upperBound),
                                   target: nil, action: nil)

    init(allowsWebP: Bool) {
        super.init()
        panel.nameFieldStringValue = "Pinora Screenshot"
        panel.allowedContentTypes = [.png]
        panel.allowsOtherFileTypes = false
        formats.addItems(withTitles: allowsWebP ? ["PNG", "JPEG", "Lossless WebP"] : ["PNG", "JPEG"])
        formats.setAccessibilityLabel("Image format")
        formats.target = self
        formats.action = #selector(changeFormat)
        let accessory = NSView(frame: CGRect(x: 0, y: 0, width: 286, height: 66))
        let formatLabel = NSTextField(labelWithString: "Image format")
        formatLabel.frame = CGRect(x: 0, y: 39, width: 114, height: 20)
        qualityLabel.frame = CGRect(x: 0, y: 7, width: 114, height: 20)
        quality.frame = CGRect(x: 120, y: 3, width: 159, height: 28)
        quality.setAccessibilityLabel("JPEG quality, 1 to 100")
        quality.isContinuous = true
        quality.target = self
        quality.action = #selector(updateQuality)
        let controls: [NSView] = [formatLabel, formats, qualityLabel, quality]
        for control in controls { accessory.addSubview(control) }
        updateQuality()
        refreshQualityVisibility()
        panel.accessoryView = accessory
    }

    func selectDestination() -> (URL, CaptureSaveOptions)? {
        guard panel.runModal() == .OK, let url = panel.url, let format,
              let options = CaptureSaveOptions(format: format, jpegQuality: quality.integerValue) else { return nil }
        return (url, options)
    }

    @objc private func updateQuality() {
        qualityLabel.stringValue = "JPEG quality: \(quality.integerValue)"
    }

    private func refreshQualityVisibility() {
        let visible = format == .jpeg
        qualityLabel.isHidden = !visible
        quality.isHidden = !visible
        quality.isEnabled = visible
    }

    private var format: CaptureSaveFormat? {
        CaptureSaveFormat(rawValue: formats.indexOfSelectedItem)
    }

    @objc private func changeFormat() {
        guard let format else { return }
        let name = panel.nameFieldStringValue as NSString
        if ["png", "jpg", "jpeg", "jpe", "webp"].contains(name.pathExtension.lowercased()) {
            panel.nameFieldStringValue = name.deletingPathExtension
        }
        switch format {
        case .png: panel.allowedContentTypes = [.png]
        case .jpeg: panel.allowedContentTypes = [.jpeg]
        case .webp: panel.allowedContentTypes = [.webP]
        }
        refreshQualityVisibility()
    }
}
