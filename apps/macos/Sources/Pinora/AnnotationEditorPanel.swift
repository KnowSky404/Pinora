import AppKit
import CoreGraphics
import PinoraCaptureCore

private enum AnnotationEditorTool {
    case shape(AnnotationDraftSession.Tool)
    case text
    case step
    case polyline

    var isPolyline: Bool { if case .polyline = self { true } else { false } }
}

/// The caller retains this controller until completion. The panel never captures, saves or copies.
@MainActor
final class AnnotationEditorPanel: NSWindowController, NSWindowDelegate, NSTextFieldDelegate {
    enum Outcome {
        case applied(CGImage)
        case cancelled
    }

    // CGImage is immutable; the detached worker only reads it and returns a new image.
    private struct RenderInput: @unchecked Sendable {
        let image: CGImage
        let document: AnnotationDocument
    }

    private struct RenderOutcome: @unchecked Sendable {
        let image: CGImage?
    }

    private var completion: ((Outcome) -> Void)?
    private var renderTask: Task<RenderOutcome, Never>?
    private let source: CGImage
    private let canvas: AnnotationEditorCanvas
    private var pathRow: NSStackView?
    private var hiddenPathRowHeight: NSLayoutConstraint?
    private let stepSeriesControl = NSPopUpButton()
    private let stepSeriesLabel = NSTextField(labelWithString: annotationText("Step sequence", "编号系列"))
    private let finishPathButton = NSButton()
    private let cancelPathButton = NSButton()
    private let tools = NSSegmentedControl()
    private let colorControl = NSPopUpButton(frame: .zero, pullsDown: false)
    private let patternControl = NSPopUpButton(frame: .zero, pullsDown: false)
    private let widthLabel = NSTextField(labelWithString: annotationText("Width", "线宽"))
    private let widthControl = NSPopUpButton(frame: .zero, pullsDown: false)
    private let swatch = NSBox()
    private let labelInput = NSTextField(string: "")
    private let placeLabelButton = NSButton()
    private let labelRow = NSStackView()
    private var canvasBelowStyle: NSLayoutConstraint?
    private var canvasBelowLabel: NSLayoutConstraint?
    private var textToolSelected = false
    private let undoButton = NSButton()
    private let redoButton = NSButton()
    private let applyButton = NSButton()
    private let cancelButton = NSButton()
    private let objectsButton = NSButton()
    private let status = NSTextField(labelWithString: "")
    private static let choices: [(tool: AnnotationEditorTool, symbol: String, english: String, chinese: String)] = [
        (.shape(.rectangle), "rectangle", "Rectangle", "矩形"),
        (.shape(.ellipse), "oval", "Ellipse", "椭圆"),
        (.shape(.line), "line.diagonal", "Line", "直线"),
        (.shape(.arrow), "arrow.up.right", "Arrow", "箭头"),
        (.polyline, "point.topleft.down.to.point.bottomright.curvepath", "Polyline", "折线"),
        (.shape(.pencil), "pencil", "Pencil", "铅笔"),
        (.shape(.highlighter), "highlighter", "Highlighter", "荧光笔"),
        (.text, "textformat", "Text", "文字"),
        (.step, "number", "Numbered step", "步骤编号")
    ]

    init?(source: CGImage, completion: @escaping (Outcome) -> Void) {
        guard AnnotationRenderer.accepts(source),
              let document = try? AnnotationDocument(width: source.width, height: source.height) else { return nil }
        self.source = source
        self.completion = completion
        self.canvas = AnnotationEditorCanvas(image: source, document: document)

        let panel = NSPanel(contentRect: CGRect(x: 0, y: 0, width: 760, height: 540),
                            styleMask: [.titled, .closable, .resizable],
                            backing: .buffered, defer: true)
        super.init(window: panel)
        panel.title = annotationText("Annotate", "标注")
        panel.contentMinSize = CGSize(width: 480, height: 280)
        panel.contentMaxSize = CGSize(width: 1200, height: 900)
        panel.isReleasedWhenClosed = false
        panel.autorecalculatesKeyViewLoop = true
        panel.delegate = self

        tools.trackingMode = .selectOne
        tools.segmentCount = Self.choices.count
        for (index, choice) in Self.choices.enumerated() {
            let label = annotationText(choice.english, choice.chinese)
            if let icon = NSImage(systemSymbolName: choice.symbol, accessibilityDescription: label) {
                tools.setImage(icon, forSegment: index)
                tools.setWidth(30, forSegment: index)
            } else {
                tools.setLabel(label, forSegment: index)
            }
            tools.setToolTip(label, forSegment: index)
        }
        tools.selectedSegment = 0
        tools.target = self
        tools.action = #selector(changeTool)

        configureIcon(undoButton, symbol: "arrow.uturn.backward", title: annotationText("Undo", "撤销"),
                      action: #selector(undoEdit))
        undoButton.keyEquivalent = "z"
        undoButton.keyEquivalentModifierMask = .command
        configureIcon(redoButton, symbol: "arrow.uturn.forward", title: annotationText("Redo", "重做"),
                      action: #selector(redoEdit))
        redoButton.keyEquivalent = "z"
        redoButton.keyEquivalentModifierMask = [.command, .shift]
        configureButton(applyButton, title: annotationText("Apply", "应用"), action: #selector(applyEdits))
        configureButton(cancelButton, title: annotationText("Cancel", "取消"), action: #selector(cancelEdits))
        cancelButton.keyEquivalent = "\u{1b}"
        cancelButton.keyEquivalentModifierMask = []

        configureButton(objectsButton, title: annotationText("Marks…", "标注列表…"), action: #selector(showMarks))
        objectsButton.setAccessibilityLabel(annotationText("Review and edit annotation marks", "查看和编辑标注对象"))
        configureStrokeControls()
        configureLabelControls()
        let editing = NSStackView(views: [tools, undoButton, redoButton])
        let style = NSStackView(views: [
            NSTextField(labelWithString: annotationText("Color", "颜色")), swatch, colorControl,
            widthLabel, widthControl, patternControl, objectsButton
        ])
        style.orientation = .horizontal
        style.spacing = 6
        configureButton(finishPathButton, title: annotationText("Finish Path", "完成折线"), action: #selector(finishPath))
        configureButton(cancelPathButton, title: annotationText("Cancel Path", "取消折线"), action: #selector(cancelPath))
        let ending = NSStackView(views: [cancelButton, applyButton])
        stepSeriesControl.addItems(withTitles: AnnotationDocument.StepSeries.allCases.map { $0.label(1) + "…" })
        stepSeriesControl.setAccessibilityLabel(annotationText("Step sequence", "编号系列"))
        stepSeriesControl.target = self
        stepSeriesControl.action = #selector(changeStepSeries)
        let polylineRow = NSStackView(views: [cancelPathButton, finishPathButton, stepSeriesLabel, stepSeriesControl])
        polylineRow.orientation = .horizontal
        pathRow = polylineRow
        hiddenPathRowHeight = polylineRow.heightAnchor.constraint(equalToConstant: 0)
        editing.orientation = .horizontal
        ending.orientation = .horizontal
        let content = NSView()
        panel.contentView = content
        let children: [NSView] = [editing, ending, style, status, polylineRow, labelRow, canvas]
        for child in children {
            child.translatesAutoresizingMaskIntoConstraints = false
            content.addSubview(child)
        }
        status.lineBreakMode = .byTruncatingTail
        canvasBelowStyle = canvas.topAnchor.constraint(equalTo: polylineRow.bottomAnchor, constant: 10)
        canvasBelowLabel = canvas.topAnchor.constraint(equalTo: labelRow.bottomAnchor, constant: 10)
        canvasBelowStyle?.isActive = true
        NSLayoutConstraint.activate([
            editing.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: 12),
            editing.topAnchor.constraint(equalTo: content.topAnchor, constant: 10),
            ending.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -12),
            editing.trailingAnchor.constraint(lessThanOrEqualTo: content.trailingAnchor, constant: -12),
            ending.topAnchor.constraint(equalTo: editing.bottomAnchor, constant: 6),
            ending.leadingAnchor.constraint(greaterThanOrEqualTo: content.leadingAnchor, constant: 12),
            polylineRow.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: 12),
            polylineRow.trailingAnchor.constraint(lessThanOrEqualTo: content.trailingAnchor, constant: -12),
            polylineRow.topAnchor.constraint(equalTo: style.bottomAnchor),
            style.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: 12),
            style.topAnchor.constraint(equalTo: ending.bottomAnchor, constant: 6),
            status.leadingAnchor.constraint(equalTo: style.trailingAnchor, constant: 8),
            status.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -12),
            status.centerYAnchor.constraint(equalTo: style.centerYAnchor),
            canvas.leadingAnchor.constraint(equalTo: content.leadingAnchor),
            canvas.trailingAnchor.constraint(equalTo: content.trailingAnchor),
            labelRow.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: 12),
            labelRow.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -12),
            labelRow.topAnchor.constraint(equalTo: polylineRow.bottomAnchor, constant: 6),
            canvas.bottomAnchor.constraint(equalTo: content.bottomAnchor)
        ])
        panel.initialFirstResponder = canvas
        canvas.didChange = { [weak self] in self?.refreshControls() }
        canvas.didPlaceLabel = { [weak self] in
            self?.status.stringValue = annotationText("Text placed.", "文字已放置。")
        }
        canvas.reportInvalidEdit = { [weak self] in
            self?.status.stringValue = annotationText("Cannot add this mark.", "无法添加此标注。")
        }
        refreshControls()
    }

    required init?(coder: NSCoder) { nil }

    func windowWillClose(_ notification: Notification) {
        finish(.cancelled, closeWindow: false)
    }

    @objc private func changeTool() {
        guard Self.choices.indices.contains(tools.selectedSegment) else { return }
        let tool = Self.choices[tools.selectedSegment].tool
        if case .text = tool { textToolSelected = true } else { textToolSelected = false }
        canvas.select(tool)
        refreshWidthTitles()
        labelRow.isHidden = !textToolSelected
        if textToolSelected {
            canvasBelowStyle?.isActive = false
            canvasBelowLabel?.isActive = true
            window?.makeFirstResponder(labelInput)
        } else {
            canvasBelowLabel?.isActive = false
            canvasBelowStyle?.isActive = true
            window?.makeFirstResponder(canvas)
        }
        if case .step = tool {
            status.stringValue = annotationText("Click the image to add the next step.", "点击图像放置下一个编号。")
        } else if case .shape(.highlighter) = tool {
            status.stringValue = annotationText("Highlights remain translucent; this is not redaction.",
                                                "荧光笔为半透明，不用于隐私遮盖。")
        } else { status.stringValue = "" }
        refreshControls()
    }

    @objc private func undoEdit() {
        guard !textFieldIsEditing else { return }
        canvas.undo()
    }

    @objc private func redoEdit() {
        guard !textFieldIsEditing else { return }
        canvas.redo()
    }
    func invalidate() { finish(.cancelled) }

    @objc private func cancelEdits() { finish(.cancelled) }



    @objc private func finishPath() { canvas.finishPolyline() }
    @objc private func changeStepSeries() {
        let choices = AnnotationDocument.StepSeries.allCases
        guard choices.indices.contains(stepSeriesControl.indexOfSelectedItem) else { return }
        canvas.stepSeries = choices[stepSeriesControl.indexOfSelectedItem]
    }

    @objc private func cancelPath() { canvas.cancelPolyline() }

    @objc private func applyEdits() {
        guard completion != nil, renderTask == nil, !canvas.isDrawing else { return }
        let input = RenderInput(image: source, document: canvas.document)
        status.stringValue = annotationText("Applying…", "正在应用…")
        let worker = Task.detached(priority: .userInitiated) {
            guard !Task.isCancelled else { return RenderOutcome(image: nil) }
            let image = try? AnnotationRenderer.flatten(input.document, over: input.image)
            return RenderOutcome(image: Task.isCancelled ? nil : image)
        }
        renderTask = worker
        refreshControls()
        Task { [weak self] in
            let outcome = await worker.value
            guard let self, completion != nil, renderTask != nil else { return }
            renderTask = nil
            if let image = outcome.image { finish(.applied(image)) }
            else {
                status.stringValue = annotationText("Could not render annotations.", "无法合成标注。")
                refreshControls()
            }
        }
    }

    private func finish(_ outcome: Outcome, closeWindow: Bool = true) {
        guard let completion else { return }
        self.completion = nil
        renderTask?.cancel()
        renderTask = nil
        if closeWindow { window?.close() }
        completion(outcome)
    }

    private func configureLabelControls() {
        labelInput.placeholderString = annotationText("Type a single-line label", "输入一行标注文字")
        labelInput.setAccessibilityLabel(annotationText("Annotation text", "标注文字"))
        labelInput.setAccessibilityHelp(annotationText("Finish typing, choose Place Text, then click the image.",
                                                     "输入完成后选择放置文字，再点击图像。"))
        labelInput.usesSingleLineMode = true
        labelInput.lineBreakMode = .byClipping
        labelInput.delegate = self
        labelInput.target = self
        labelInput.action = #selector(finishTextEditing)
        configureButton(placeLabelButton, title: annotationText("Place Text", "放置文字"), action: #selector(armLabel))
        labelRow.orientation = .horizontal
        labelRow.spacing = 8
        labelRow.addArrangedSubview(labelInput)
        labelRow.addArrangedSubview(placeLabelButton)
        labelInput.setContentHuggingPriority(.defaultLow, for: .horizontal)
        placeLabelButton.setContentCompressionResistancePriority(.required, for: .horizontal)
        labelRow.isHidden = true
    }

    func controlTextDidBeginEditing(_ notification: Notification) {
        guard notification.object as? NSTextField === labelInput else { return }
        setCanvasUndoShortcuts(enabled: false)
    }

    func controlTextDidEndEditing(_ notification: Notification) {
        guard notification.object as? NSTextField === labelInput else { return }
        setCanvasUndoShortcuts(enabled: true)
    }

    private var textFieldIsEditing: Bool {
        guard let editor = labelInput.currentEditor() else { return false }
        return window?.firstResponder === editor
    }

    private func setCanvasUndoShortcuts(enabled: Bool) {
        undoButton.keyEquivalent = enabled ? "z" : ""
        redoButton.keyEquivalent = enabled ? "z" : ""
    }

    func controlTextDidChange(_ notification: Notification) {
        if notification.object as? NSTextField === labelInput {
            canvas.disarmLabel()
            status.stringValue = ""
        }
    }

    @objc private func finishTextEditing() {
        // Return ends field editing only. A separate button arms the next canvas click.
        guard !labelEditorHasMarkedText else { return }
        window?.makeFirstResponder(placeLabelButton)
    }

    private var labelEditorHasMarkedText: Bool {
        (labelInput.currentEditor() as? NSTextView)?.hasMarkedText() == true
    }

    @objc private func armLabel() {
        guard textToolSelected, renderTask == nil, !canvas.isDrawing, !labelEditorHasMarkedText,
              window?.makeFirstResponder(canvas) == true else { return }
        let label = labelInput.stringValue
        guard AnnotationLabel.accepts(label) else {
            canvas.disarmLabel()
            status.stringValue = annotationText("Enter a short, single-line label.", "请输入一行简短文字。")
            return
        }
        canvas.armLabel(label)
        status.stringValue = annotationText("Click the image to place the label.", "点击图像放置文字。")
    }

    private func refreshWidthTitles() {
        widthLabel.stringValue = textToolSelected ? annotationText("Text size", "字号") : annotationText("Width", "线宽")
        widthControl.setAccessibilityLabel(textToolSelected
            ? annotationText("Text size in image pixels", "字号（图像像素）")
            : annotationText("Annotation width in pixels", "标注线宽（像素）"))
        for (item, width) in zip(widthControl.itemArray, AnnotationStrokeChoice.widths) {
            let value = textToolSelected ? Int(AnnotationLabel.pointSize(strokeWidth: Double(width))) : width
            item.title = "\(value) px"
        }
    }

    private func configureStrokeControls() {
        let names = AnnotationStrokeChoice.Color.allCases.map { color -> String in
            switch color {
            case .originalRed: annotationText("Pinora Red", "Pinora 红")
            case .crimson: annotationText("Crimson", "深红")
            case .gold: annotationText("Gold", "金黄")
            case .dodgerBlue: annotationText("Dodger Blue", "亮蓝")
            case .limeGreen: annotationText("Lime Green", "青绿")
            case .white: annotationText("White", "白色")
            case .black: annotationText("Black", "黑色")
            }
        }
        colorControl.addItems(withTitles: names)
        colorControl.selectItem(at: AnnotationStrokeChoice.Color.originalRed.rawValue)
        colorControl.setAccessibilityLabel(annotationText("Annotation color", "标注颜色"))
        colorControl.target = self
        colorControl.action = #selector(changeStroke)
        widthControl.addItems(withTitles: AnnotationStrokeChoice.widths.map { "\($0) px" })
        widthControl.selectItem(at: AnnotationStrokeChoice.defaultWidth - 1)
        widthControl.setAccessibilityLabel(annotationText("Annotation width in pixels", "标注线宽（像素）"))
        widthControl.target = self
        widthControl.action = #selector(changeStroke)
        patternControl.addItems(withTitles: AnnotationDocument.LinePattern.allCases.map {
            switch $0 {
            case .solid: annotationText("Solid", "实线")
            case .dashed: annotationText("Dashed", "虚线")
            case .dotted: annotationText("Dotted", "点线")
            }
        })
        patternControl.selectItem(at: AnnotationDocument.LinePattern.solid.rawValue)
        patternControl.setAccessibilityLabel(annotationText("Annotation line pattern", "标注线型"))
        patternControl.target = self
        patternControl.action = #selector(changeStroke)
        swatch.boxType = .custom
        swatch.borderWidth = 1
        swatch.borderColor = .separatorColor
        swatch.cornerRadius = 3
        swatch.setAccessibilityElement(false)
        swatch.widthAnchor.constraint(equalToConstant: 16).isActive = true
        swatch.heightAnchor.constraint(equalToConstant: 16).isActive = true
        changeStroke()
    }

    @objc private func changeStroke() {
        guard renderTask == nil, !canvas.isDrawing,
              let choice = AnnotationStrokeChoice.Color(rawValue: colorControl.indexOfSelectedItem),
              let pattern = AnnotationDocument.LinePattern(rawValue: patternControl.indexOfSelectedItem),
              let style = choice.style(width: widthControl.indexOfSelectedItem + 1, linePattern: pattern)
        else { return }
        canvas.ink = style
        let (red, green, blue) = choice.rgb
        swatch.fillColor = NSColor(srgbRed: CGFloat(red) / 255, green: CGFloat(green) / 255,
                                   blue: CGFloat(blue) / 255, alpha: 1)
    }

    private enum MarkAction: Int, CaseIterable {
        case choose = 0, remove, duplicate, raise, lower, left, right, up, down, editText, rotate, recolor, restyleStroke, duplicateText, editStepCaption, duplicateStep, resizeText, recolorText, recolorStep, resizeStep

        func title(textSize: Int, stepSize: Int) -> String {
            switch self {
            case .choose: annotationText("Choose an action", "选择操作")
            case .remove: annotationText("Remove Mark", "删除标注")
            case .duplicate: annotationText("Duplicate Shape or Polyline", "复制形状或折线")
            case .raise: annotationText("Move Forward One Layer", "上移一层")
            case .lower: annotationText("Move Backward One Layer", "下移一层")
            case .left: annotationText("Move Left 8 px", "左移 8 像素")
            case .right: annotationText("Move Right 8 px", "右移 8 像素")
            case .up: annotationText("Move Up 8 px", "上移 8 像素")
            case .down: annotationText("Move Down 8 px", "下移 8 像素")
            case .editText: annotationText("Edit Existing Text…", "编辑已有文字…")
            case .rotate: annotationText("Rotate Line or Arrow 90° Clockwise", "直线或箭头顺时针旋转 90°")
            case .recolor: annotationText("Apply Current Color to Shape", "将当前颜色应用于形状")
            case .recolorText: annotationText("Apply Current Color to Text", "将当前颜色应用于文字标注")
            case .recolorStep: annotationText("Apply Current Color to Step", "将当前颜色应用于编号步骤")
            case .resizeStep: annotationText("Set Step Font Size to \(stepSize) px", "将步骤字号设为 \(stepSize) 像素")
            case .resizeText: annotationText("Set Text Size to \(textSize) px", "将字号设为 \(textSize) 像素")
            case .restyleStroke: annotationText("Apply Current Width and Pattern", "应用当前线宽和线型")
            case .duplicateText: annotationText("Duplicate Text Label", "复制文字标注")
            case .duplicateStep: annotationText("Duplicate Numbered Step", "复制编号步骤")
            case .editStepCaption: annotationText("Edit Step Caption…", "编辑步骤说明…")
            }
        }
    }

    @objc private func showMarks() {
        guard completion != nil, renderTask == nil, !canvas.isDrawing, !textFieldIsEditing,
              !canvas.document.marks.isEmpty else { return }
        let menu = NSPopUpButton(frame: CGRect(x: 0, y: 0, width: 260, height: 28), pullsDown: false)
        menu.setAccessibilityLabel(annotationText("Annotation mark, frontmost first", "标注对象，最上层优先"))
        menu.addItem(withTitle: annotationText("Choose a mark", "选择标注"))
        for row in canvas.document.markRows(kindTitle: markKind) {
            menu.addItem(withTitle: row.title)
            menu.itemArray.last?.representedObject = row.id.uuidString
        }
        menu.selectItem(at: 0)
        let alert = NSAlert()
        alert.messageText = annotationText("Annotation marks", "标注列表")
        alert.informativeText = annotationText("The frontmost mark is first. Select a mark and an action; edits can be undone.", "最上层标注排在前面。请选择标注和操作；编辑后可撤销。")
        alert.addButton(withTitle: annotationText("Cancel", "取消")).keyEquivalent = "\u{1b}"
        alert.addButton(withTitle: annotationText("Apply Action", "执行操作")).keyEquivalent = ""
        alert.window.defaultButtonCell = nil
        let actions = NSPopUpButton()
        actions.setAccessibilityLabel(annotationText("Action for the selected mark", "所选标注的操作"))
        let selectedWidth = widthControl.indexOfSelectedItem + 1
        let textSize = Int(AnnotationLabel.pointSize(strokeWidth: Double(selectedWidth)))
        let stepSize = Int(AnnotationStepAppearance.pointSize(strokeWidth: Double(selectedWidth)))
        for action in MarkAction.allCases {
            if (action == .resizeText || action == .resizeStep) && !AnnotationStrokeChoice.widths.contains(selectedWidth) { continue }
            actions.addItem(withTitle: action.title(textSize: textSize, stepSize: stepSize))
            actions.itemArray.last?.tag = action.rawValue
        }
        actions.selectItem(withTag: MarkAction.choose.rawValue)
        let rows = NSStackView(views: [menu, actions])
        rows.orientation = .vertical
        rows.alignment = .leading
        rows.frame = CGRect(x: 0, y: 0, width: 260, height: 66)
        menu.widthAnchor.constraint(equalToConstant: 260).isActive = true
        actions.widthAnchor.constraint(equalToConstant: 260).isActive = true
        menu.nextKeyView = actions
        alert.accessoryView = rows
        alert.window.initialFirstResponder = menu
        guard alert.runModal() == .alertSecondButtonReturn, completion != nil,
              renderTask == nil, !canvas.isDrawing, !textFieldIsEditing,
              let value = menu.selectedItem?.representedObject as? String,
              let id = UUID(uuidString: value),
              let item = actions.selectedItem, let action = MarkAction(rawValue: item.tag) else { return }
        switch action {
        case .remove: canvas.removeMark(id: id)
        case .editText: editExistingText(id: id)
        case .duplicateStep:
            if !canvas.duplicateStep(id: id) {
                status.stringValue = annotationText("Choose a numbered step with space and an available number.",
                                                    "请选择有复制空间和可用编号的步骤。")
            }
        case .editStepCaption: editExistingText(id: id, isStepCaption: true)
        case .rotate:
            if !canvas.rotateDirectedMark(id: id) {
                status.stringValue = annotationText("Choose a line or arrow with room to rotate.", "请选择有旋转空间的直线或箭头。")
            }
        case .recolor:
            if !canvas.recolorVectorMark(id: id) {
                status.stringValue = annotationText("Choose a shape with a different color.", "请选择颜色不同的形状。")
            }
        case .recolorText:
            if !canvas.recolorText(id: id) {
                status.stringValue = annotationText("Choose a text label with a different color.", "请选择颜色不同的文字标注。")
            }
        case .recolorStep:
            if !canvas.recolorStep(id: id) {
                status.stringValue = annotationText("Choose a numbered step with a different color.", "请选择颜色不同的编号步骤。")
            }
        case .resizeStep:
            if !canvas.resizeStep(id: id, strokeWidth: selectedWidth) {
                status.stringValue = annotationText("Choose a numbered step with a different size.", "请选择字号不同的编号步骤。")
            }
        case .resizeText:
            if !canvas.resizeText(id: id, strokeWidth: selectedWidth) {
                status.stringValue = annotationText("Choose a text label with a different size.", "请选择字号不同的文字标注。")
            }
        case .restyleStroke:
            if !canvas.restyleVectorStroke(id: id) {
                status.stringValue = annotationText("Choose a shape with a different stroke.", "请选择线宽或线型不同的形状。")
            }
        case .duplicateText:
            if !canvas.duplicateTextMark(id: id) {
                status.stringValue = annotationText("Choose text with room for an offset copy.", "请选择有空间放置副本的文字标注。")
            }
        case .raise: canvas.moveLayer(id: id, direction: .raise)
        case .lower: canvas.moveLayer(id: id, direction: .lower)
        case .left, .right, .up, .down:
            let direction: AnnotationDocument.ShapeDirection? = switch action {
            case .left: .left
            case .right: .right
            case .up: .up
            case .down: .down
            case .choose, .remove, .duplicate, .raise, .lower, .editText, .rotate, .recolor, .restyleStroke, .duplicateText, .editStepCaption, .duplicateStep, .resizeText, .recolorText, .recolorStep, .resizeStep:
                nil
            }
            if let direction, !canvas.moveShape(id: id, direction: direction) {
                status.stringValue = annotationText("Choose a shape, polyline, text label or numbered step with room to move.", "请选择有移动空间的形状、折线、文字或编号步骤。")
            }
        case .duplicate:
            guard !canvas.duplicateShape(id: id) else { return }
            let notice = NSAlert()
            notice.messageText = annotationText("Cannot duplicate shape or polyline", "无法复制形状或折线")
            notice.informativeText = annotationText("Choose a rectangle, ellipse, line, arrow, or polyline with room for an offset copy.",
                                                     "请选择有空间放置副本的矩形、椭圆、直线、箭头或折线。")
            notice.runModal()
        case .choose: break
        }
    }

    private func editExistingText(id: UUID, isStepCaption: Bool = false) {
        guard let expected = canvas.document.marks.first(where: { $0.id == id }) else { return }
        let original: String
        switch expected.geometry {
        case .text(_, let text) where !isStepCaption: original = text
        case .step(_, _, _, let caption) where isStepCaption: original = caption
        default:
            status.stringValue = isStepCaption ? annotationText("Choose a numbered step.", "请选择步骤编号。")
                : annotationText("Choose a text mark to edit.", "请选择文字标注。")
            return
        }
        let field = NSTextField(frame: CGRect(x: 0, y: 0, width: 280, height: 24))
        field.stringValue = original
        field.usesSingleLineMode = true
        field.lineBreakMode = .byClipping
        field.setAccessibilityLabel(isStepCaption ? annotationText("Existing step caption", "已有步骤说明")
            : annotationText("Existing annotation text", "已有标注文字"))
        let alert = NSAlert()
        alert.messageText = isStepCaption ? annotationText("Edit step caption", "编辑步骤说明")
            : annotationText("Edit annotation text", "编辑标注文字")
        alert.informativeText = isStepCaption
            ? annotationText("Use one short line, or leave it empty to remove the caption.", "请输入一行简短文字，或留空以删除说明。")
            : annotationText("Use one short line. Finish composing text before choosing Save Text.",
                             "请输入一行简短文字。结束输入法组字后，再选择保存文字。")
        alert.addButton(withTitle: annotationText("Cancel", "取消")).keyEquivalent = "\u{1b}"
        let save = alert.addButton(withTitle: annotationText("Save Text", "保存文字"))
        save.keyEquivalent = ""
        alert.window.defaultButtonCell = nil

        let feedback = NSTextField(labelWithString: "")
        feedback.textColor = .labelColor
        feedback.setAccessibilityLabel(annotationText("Text validation", "文字验证"))
        let accessory = NSStackView(views: [field, feedback])
        accessory.orientation = .vertical
        accessory.alignment = .leading
        accessory.spacing = 4
        accessory.frame = CGRect(x: 0, y: 0, width: 280, height: 46)
        field.widthAnchor.constraint(equalToConstant: 280).isActive = true
        alert.accessoryView = accessory
        alert.window.initialFirstResponder = field

        let input = AnnotationTextEditInput(field: field, feedback: feedback, isStepCaption: isStepCaption)
        field.delegate = input
        save.target = input
        save.action = #selector(AnnotationTextEditInput.saveText)
        let response = withExtendedLifetime(input) { alert.runModal() }
        alert.window.orderOut(nil)
        guard response == .alertSecondButtonReturn, let plain = input.acceptedText,
              completion != nil, renderTask == nil, !canvas.isDrawing, !textFieldIsEditing,
              plain != original else { return }
        let changed = isStepCaption ? canvas.editStepCaption(expected: expected, plain: plain)
            : canvas.editText(expected: expected, plain: plain)
        if changed {
            status.stringValue = isStepCaption ? annotationText("Step caption updated.", "已更新步骤说明。")
                : annotationText("Annotation text updated.", "已更新标注文字。")
        }
    }

    private func markKind(_ kind: AnnotationDocument.Geometry.Kind) -> String {
        switch kind {
        case .rectangle: annotationText("Rectangle", "矩形")
        case .ellipse: annotationText("Ellipse", "椭圆")
        case .line: annotationText("Line", "直线")
        case .arrow: annotationText("Arrow", "箭头")
        case .pencil: annotationText("Pencil", "铅笔")
        case .polyline: annotationText("Polyline", "折线")
        case .highlight: annotationText("Highlighter", "荧光笔")
        case .text: annotationText("Text", "文字")
        case .step: annotationText("Numbered step", "步骤编号")
        }
    }

    private func refreshControls() {
        let idle = renderTask == nil
        canvas.acceptsEdits = idle
        tools.isEnabled = idle
        objectsButton.isEnabled = idle && !canvas.isDrawing && !canvas.document.marks.isEmpty
        colorControl.isEnabled = idle && !canvas.isDrawing
        widthControl.isEnabled = idle && !canvas.isDrawing
        patternControl.isEnabled = idle && !canvas.isDrawing
        labelInput.isEnabled = idle && textToolSelected
        placeLabelButton.isEnabled = idle && textToolSelected
        undoButton.isEnabled = idle && (canvas.isDrawing || canvas.document.canUndo)
        redoButton.isEnabled = idle && canvas.document.canRedo
        applyButton.isEnabled = idle && !canvas.isDrawing
        let pathSelected = Self.choices.indices.contains(tools.selectedSegment) &&
            Self.choices[tools.selectedSegment].tool.isPolyline
        let stepSelected: Bool = {
            guard Self.choices.indices.contains(tools.selectedSegment) else { return false }
            if case .step = Self.choices[tools.selectedSegment].tool { return true }
            return false
        }()
        pathRow?.isHidden = !pathSelected && !stepSelected
        stepSeriesLabel.isHidden = !stepSelected
        stepSeriesControl.isHidden = !stepSelected
        stepSeriesControl.isEnabled = idle && stepSelected
        finishPathButton.isHidden = !pathSelected
        cancelPathButton.isHidden = !pathSelected
        hiddenPathRowHeight?.isActive = !pathSelected && !stepSelected
        finishPathButton.isEnabled = idle && canvas.canFinishPolyline
        cancelPathButton.isEnabled = idle && canvas.isDrawing
    }

    private func configureButton(_ button: NSButton, title: String, action: Selector) {
        button.title = title
        button.target = self
        button.action = action
        button.bezelStyle = .rounded
    }

    private func configureIcon(_ button: NSButton, symbol: String, title: String, action: Selector) {
        configureButton(button, title: title, action: action)
        if let icon = NSImage(systemSymbolName: symbol, accessibilityDescription: title) {
            button.image = icon
            button.imagePosition = .imageOnly
        }
        button.toolTip = title
        button.setAccessibilityLabel(title)
        button.widthAnchor.constraint(greaterThanOrEqualToConstant: 34).isActive = true
    }
}

/// Owns the modal's explicit Save path. Never sample an already-dismissed field editor.
@MainActor
private final class AnnotationTextEditInput: NSObject, NSTextFieldDelegate {
    private let field: NSTextField
    private let feedback: NSTextField
    private(set) var acceptedText: String?

    private let isStepCaption: Bool

    init(field: NSTextField, feedback: NSTextField, isStepCaption: Bool) {
        self.field = field
        self.feedback = feedback
        self.isStepCaption = isStepCaption
    }

    private var hasMarkedText: Bool {
        (field.currentEditor() as? NSTextView)?.hasMarkedText() == true
    }

    func control(_ control: NSControl, textShouldEndEditing fieldEditor: NSText) -> Bool {
        (fieldEditor as? NSTextView)?.hasMarkedText() != true
    }

    @objc func saveText() {
        guard let window = field.window, NSApp.modalWindow === window else { return }
        guard !hasMarkedText, window.makeFirstResponder(nil) else {
            feedback.stringValue = annotationText("Finish composing before saving.", "请先结束输入法组字。")
            return
        }
        let committed = field.stringValue
        guard isStepCaption ? AnnotationLabel.acceptsCaption(committed) : AnnotationLabel.accepts(committed) else {
            feedback.stringValue = annotationText("Enter a short, single-line label.", "请输入一行简短文字。")
            window.makeFirstResponder(field)
            return
        }
        acceptedText = committed
        NSApp.stopModal(withCode: .alertSecondButtonReturn)
    }
}

@MainActor
private final class AnnotationEditorCanvas: NSView {
    private let source: NSImage
    private var session: AnnotationDraftSession
    private var tool: AnnotationEditorTool = .shape(.rectangle)
    var ink = AnnotationStrokeChoice.defaultStyle
    var stepSeries: AnnotationDocument.StepSeries = .plain
    private var armedLabel: String?
    private let previewLayer = AnnotationDraftLayer()
    private var displayRect = CGRect.zero
    private var viewport: AnnotationDraftSession.Viewport?

    var acceptsEdits = true
    var didChange: (() -> Void)?
    var didPlaceLabel: (() -> Void)?
    var reportInvalidEdit: (() -> Void)?
    var isDrawing: Bool { session.isDrawing }
    var canFinishPolyline: Bool { session.canFinishPolyline }

    func finishPolyline() {
        guard acceptsEdits, tool.isPolyline, let viewport else { return }
        do { refresh(committed: try session.finishPolyline(in: viewport)) }
        catch { reportInvalidEdit?() }
    }

    func cancelPolyline() {
        guard acceptsEdits, tool.isPolyline else { return }
        session.cancel()
        refresh(committed: false)
    }
    var document: AnnotationDocument { session.document }

    init(image: CGImage, document: AnnotationDocument) {
        self.source = NSImage(cgImage: image, size: CGSize(width: image.width, height: image.height))
        self.session = AnnotationDraftSession(document: document)
        super.init(frame: .zero)
        wantsLayer = true
        previewLayer.wantsLayer = true
        previewLayer.paint = { [weak self] context in
            guard let self, let mark = session.preview else { return }
            paint([mark], in: context)
        }
        addSubview(previewLayer)
        setAccessibilityLabel(annotationText("Annotation canvas", "标注画布"))
        setAccessibilityHelp(annotationText("Choose Numbered step and click the image to add a step.",
                                            "选择步骤编号工具后点击图像放置编号。"))
    }

    required init?(coder: NSCoder) { nil }
    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }
    override func resetCursorRects() { addCursorRect(displayRect, cursor: .crosshair) }

    override func layout() {
        super.layout()
        previewLayer.frame = bounds
        let fit = AnnotationCanvasFit.rect(imageWidth: document.width, imageHeight: document.height, in: bounds) ?? .zero
        guard fit != displayRect else { return }
        displayRect = fit
        viewport = AnnotationDraftSession.Viewport(x: Double(fit.minX), y: Double(fit.minY),
                                                   width: Double(fit.width), height: Double(fit.height))
        session.cancel()
        disarmLabel()
        window?.invalidateCursorRects(for: self)
        refresh(committed: true)
    }

    override func draw(_ dirtyRect: NSRect) {
        NSColor.windowBackgroundColor.setFill()
        NSBezierPath(rect: dirtyRect).fill()
        guard !displayRect.isEmpty, let context = NSGraphicsContext.current?.cgContext else { return }
        source.draw(in: displayRect, from: .zero, operation: .sourceOver, fraction: 1,
                    respectFlipped: true, hints: nil)
        paint(document.marks, in: context)
    }

    override func keyDown(with event: NSEvent) {
        let modifiers: NSEvent.ModifierFlags = [.command, .control, .option, .shift, .function]
        // Plain Return belongs to the focused canvas only while a path is pending.
        // It never invokes Apply, and repeat events cannot commit another mark.
        if window?.firstResponder === self, acceptsEdits, tool.isPolyline, isDrawing,
           event.keyCode == 36, event.modifierFlags.intersection(modifiers).isEmpty {
            if !event.isARepeat, canFinishPolyline { finishPolyline() }
            return
        }
        super.keyDown(with: event)
    }

    override func mouseDown(with event: NSEvent) {
        guard acceptsEdits, let viewport else { return }
        if tool.isPolyline {
            if session.addPolylineVertex(style: ink, at: point(event), in: viewport) {
                window?.makeFirstResponder(self)
                refresh(committed: false)
            }
            return
        }
        if case .step = tool {
            do {
                if try session.placeStep(style: ink, at: point(event), in: viewport, series: stepSeries) {
                    window?.makeFirstResponder(self)
                    refresh(committed: true)
                }
            } catch { reportInvalidEdit?() }
            return
        }
        if case .text = tool {
            guard let label = armedLabel else { return }
            do {
                if try session.placeLabel(label, style: ink, at: point(event), in: viewport) {
                    disarmLabel()
                    refresh(committed: true)
                    didPlaceLabel?()
                }
            } catch {
                disarmLabel()
                reportInvalidEdit?()
            }
            return
        }
        guard case .shape(let shape) = tool,
              session.begin(shape, style: ink, at: point(event), in: viewport) else { return }
        window?.makeFirstResponder(self)
        refresh(committed: false)
    }

    override func mouseDragged(with event: NSEvent) {
        guard acceptsEdits, !tool.isPolyline, isDrawing, let viewport else { return }
        session.update(to: point(event), in: viewport)
        if isDrawing { previewLayer.needsDisplay = true }
        else { refresh(committed: false) }
    }

    override func mouseUp(with event: NSEvent) {
        guard acceptsEdits, !tool.isPolyline, let viewport else { return }
        var committed = false
        do { committed = try session.finish(at: point(event), in: viewport) }
        catch { reportInvalidEdit?() }
        refresh(committed: committed)
    }

    func armLabel(_ text: String) { armedLabel = text }
    func disarmLabel() { armedLabel = nil }

    func select(_ tool: AnnotationEditorTool) {
        session.cancel()
        disarmLabel()
        self.tool = tool
        refresh(committed: false)
    }

    func editText(expected: AnnotationDocument.Mark, plain: String) -> Bool {
        guard acceptsEdits, session.editCommittedText(expected: expected, plain: plain) else { return false }
        refresh(committed: true)
        return true
    }

    func removeMark(id: UUID) {
        guard acceptsEdits, session.removeCommittedMark(id: id) else { return }
        refresh(committed: true)
    }

    func duplicateShape(id: UUID) -> Bool {
        guard acceptsEdits, session.duplicateCommittedShape(id: id) else { return false }
        refresh(committed: true)
        return true
    }

    func rotateDirectedMark(id: UUID) -> Bool {
        guard acceptsEdits, session.rotateCommittedDirectedMark(id: id) else { return false }
        refresh(committed: true)
        return true
    }

    func editStepCaption(expected: AnnotationDocument.Mark, plain: String) -> Bool {
        guard acceptsEdits, session.editCommittedStepCaption(expected: expected, plain: plain) else { return false }
        refresh(committed: true)
        return true
    }

    func duplicateStep(id: UUID) -> Bool {
        guard acceptsEdits, session.duplicateCommittedStep(id: id) else { return false }
        refresh(committed: true)
        return true
    }

    func duplicateTextMark(id: UUID) -> Bool {
        guard acceptsEdits, session.duplicateCommittedTextMark(id: id) else { return false }
        refresh(committed: true)
        return true
    }

    func recolorVectorMark(id: UUID) -> Bool {
        guard acceptsEdits, session.recolorCommittedVectorMark(id: id, color: ink) else { return false }
        refresh(committed: true)
        return true
    }

    func recolorText(id: UUID) -> Bool {
        guard acceptsEdits, session.recolorCommittedText(id: id, color: ink) else { return false }
        refresh(committed: true)
        return true
    }

    func recolorStep(id: UUID) -> Bool {
        guard acceptsEdits, session.recolorCommittedStep(id: id, color: ink) else { return false }
        refresh(committed: true)
        return true
    }

    func resizeText(id: UUID, strokeWidth: Int) -> Bool {
        guard acceptsEdits, session.resizeCommittedText(id: id, strokeWidth: strokeWidth) else { return false }
        refresh(committed: true)
        return true
    }

    func resizeStep(id: UUID, strokeWidth: Int) -> Bool {
        guard acceptsEdits, session.resizeCommittedStep(id: id, strokeWidth: strokeWidth) else { return false }
        refresh(committed: true)
        return true
    }

    func restyleVectorStroke(id: UUID) -> Bool {
        guard acceptsEdits, session.restyleCommittedVectorStroke(id: id, stroke: ink) else { return false }
        refresh(committed: true)
        return true
    }

    func moveLayer(id: UUID, direction: AnnotationDocument.LayerDirection) {
        guard acceptsEdits, session.moveCommittedLayer(id: id, direction: direction) else { return }
        refresh(committed: true)
    }

    func moveShape(id: UUID, direction: AnnotationDocument.ShapeDirection) -> Bool {
        guard acceptsEdits, session.moveCommittedShape(id: id, direction: direction) else { return false }
        refresh(committed: true)
        return true
    }

    func undo() {
        let changed = !isDrawing && document.canUndo
        session.undo()
        refresh(committed: changed)
    }

    func redo() {
        let changed = !isDrawing && document.canRedo
        session.redo()
        refresh(committed: changed)
    }

    private func point(_ event: NSEvent) -> AnnotationDraftSession.Point {
        let local = convert(event.locationInWindow, from: nil)
        return .init(x: Double(local.x), y: Double(local.y))
    }

    private func paint(_ marks: [AnnotationDocument.Mark], in context: CGContext) {
        guard !displayRect.isEmpty, !marks.isEmpty else { return }
        context.saveGState()
        defer { context.restoreGState() }
        context.clip(to: displayRect)
        context.translateBy(x: displayRect.minX, y: displayRect.minY)
        context.scaleBy(x: displayRect.width / CGFloat(document.width), y: displayRect.height / CGFloat(document.height))
        let imageSize = CGSize(width: document.width, height: document.height)
        AnnotationRenderer.drawMarks(marks, imageSize: imageSize, in: context)
    }

    private func refresh(committed: Bool) {
        if committed { needsDisplay = true }
        previewLayer.needsDisplay = true
        didChange?()
    }
}

@MainActor
private final class AnnotationDraftLayer: NSView {
    var paint: ((CGContext) -> Void)?
    override var isFlipped: Bool { true }
    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    override func draw(_ dirtyRect: NSRect) {
        guard let context = NSGraphicsContext.current?.cgContext else { return }
        context.clear(dirtyRect)
        paint?(context)
    }
}

private func annotationText(_ english: String, _ simplifiedChinese: String) -> String {
    let language = Locale.preferredLanguages.first ?? ""
    return language.hasPrefix("zh-Hans") || language.hasPrefix("zh-CN") ? simplifiedChinese : english
}
