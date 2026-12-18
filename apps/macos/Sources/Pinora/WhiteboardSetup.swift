import AppKit
import PinoraCaptureCore

@MainActor
final class WhiteboardSetup {
    private let width = NSTextField(string: String(WhiteboardRaster.defaultWidth))
    private let height = NSTextField(string: String(WhiteboardRaster.defaultHeight))
    private let transparent = NSButton(checkboxWithTitle: "Transparent background", target: nil, action: nil)

    func choose(isCurrent: () -> Bool) -> WhiteboardRaster? {
        var feedback = "Dimensions are 1–8192 pixels per side, up to 16 million pixels."
        while isCurrent() {
            let alert = NSAlert()
            alert.messageText = "New Whiteboard"
            alert.informativeText = feedback
            alert.addButton(withTitle: "Create")
            alert.addButton(withTitle: "Cancel").keyEquivalent = "\u{1b}"
            alert.accessoryView = form()
            alert.window.initialFirstResponder = width
            guard alert.runModal() == .alertFirstButtonReturn, isCurrent() else { return nil }
            do {
                return try WhiteboardRaster(width: width.stringValue, height: height.stringValue,
                                            transparent: transparent.state == .on)
            } catch WhiteboardRaster.InputError.invalidNumber {
                feedback = "Enter whole numbers using digits 0–9 for width and height."
            } catch WhiteboardRaster.InputError.dimensionsOutOfRange {
                feedback = "Width and height must each be between 1 and 8192 pixels."
            } catch {
                feedback = "This whiteboard exceeds 16 million pixels. Reduce width or height."
            }
        }
        return nil
    }

    private func form() -> NSView {
        let container = NSView(frame: CGRect(x: 0, y: 0, width: 276, height: 92))
        let widthLabel = NSTextField(labelWithString: "Width (px)")
        let heightLabel = NSTextField(labelWithString: "Height (px)")
        widthLabel.frame = CGRect(x: 0, y: 62, width: 96, height: 20)
        heightLabel.frame = CGRect(x: 0, y: 34, width: 96, height: 20)
        width.frame = CGRect(x: 100, y: 59, width: 160, height: 24)
        height.frame = CGRect(x: 100, y: 31, width: 160, height: 24)
        transparent.frame = CGRect(x: 0, y: 1, width: 260, height: 21)
        width.setAccessibilityLabel("Whiteboard width in pixels")
        height.setAccessibilityLabel("Whiteboard height in pixels")
        width.nextKeyView = height
        height.nextKeyView = transparent
        let controls: [NSView] = [widthLabel, heightLabel, width, height, transparent]
        for view in controls {
            view.removeFromSuperview()
            container.addSubview(view)
        }
        return container
    }
}
