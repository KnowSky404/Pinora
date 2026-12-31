using System;
using System.Globalization;
using Pinora.Platform.Windows;

namespace Pinora.App;

public static class Ui
{
    public static string About => Chinese ? "关于" : "About";
    public static string StartAtSignIn => Chinese ? "登录时启动（立即生效）" : "Start at sign-in (applies immediately)";
    public static string OpenStartupApps => Chinese ? "打开 Windows 启动应用" : "Open Windows Startup Apps";
    public static string CheckForUpdates => Chinese ? "检查更新" : "Check for updates";
    public static string GitHubReleases => Chinese ? "在 GitHub 查看所有发布版本" : "View all releases on GitHub";
    public static string OpenMatchedRelease => Chinese ? "在 GitHub 查看此更新" : "View this update on GitHub";
    public static string DismissNotice => Chinese ? "关闭通知" : "Dismiss notification";
    public static string PickColor => Chinese ? "打开颜色选择器" : "Open color picker";
    public static string InvalidHexColor => Chinese ? "请输入 #RRGGBB 格式的颜色。" : "Enter a color in #RRGGBB format.";
    public static string CustomColor => Chinese ? "自定义颜色" : "Custom color";
    public static string CannotOpenLink => Chinese ? "无法打开链接。" : "Could not open the link.";
    public static string CheckingUpdates => Chinese ? "正在检查更新…" : "Checking for updates…";
    public static string NoUpdate => Chinese ? "当前已是最新版本。" : "You’re up to date.";
    public static string UpdateCheckFailed => Chinese ? "无法检查更新，请重试或查看 GitHub 发布页面。" : "Could not check for updates. Retry or visit GitHub Releases.";
    public static string VersionLabel => Chinese ? "版本" : "Version";
    public static string UpdateAvailable => Chinese ? "有新版本" : "Update available";
    internal static bool Chinese => IsChinese(Environment.GetEnvironmentVariable("PINORA_LANGUAGE"), CultureInfo.CurrentUICulture);

    internal static bool IsChinese(string? language, CultureInfo culture) => language switch
    {
        "zh-CN" => true,
        "en-US" => false,
        _ => culture.TwoLetterISOLanguageName == "zh"
    };

    internal static string? ShortcutWarning(string? capture, string? pin)
    {
        if (capture == null && pin == null) return null;
        bool zh = Chinese;
        string keys = (capture, pin) switch
        {
            (null, _) => zh ? $"剪贴板贴图 {pin}" : $"Clipboard pin ({pin})",
            (_, null) => zh ? $"截图 {capture}" : $"Capture ({capture})",
            _ => zh ? $"截图 {capture} 和剪贴板贴图 {pin}" : $"Capture ({capture}) and clipboard pin ({pin})"
        };
        return zh ? $"{keys} 暂不可用。右键单击托盘图标可使用菜单，双击可更改快捷键。"
            : $"{keys} unavailable. Right-click the tray icon for the menu or double-click to change shortcuts.";
    }

    public static string CaptureSettingsUnavailableUsingDefaultsFor => Chinese ? "无法读取截图设置，本次使用默认值。" : "Capture settings unavailable. Using defaults for this session.";
    public static string PinoraCouldNotStart => Chinese ? "Pinora 启动失败。" : "Pinora could not start.";
    public static string CouldNotUpdateThePinsTry => Chinese ? "无法更新贴图，请重试。" : "Could not update the pins. Try again.";
    public static string ApplyTheEffectBeforeAddingA => Chinese ? "请先应用效果，再添加标注。" : "Apply the effect before adding a mark.";
    public static string AnnotationLimitReachedRemoveAMark => Chinese ? "标注已达上限，请先移除一项。" : "Annotation limit reached. Remove a mark before adding another.";
    public static string RemoveTheOverlappingPixelEffectFirst => Chinese ? "请先移除重叠的像素效果。" : "Remove the overlapping pixel effect first.";
    public static string EffectTooLargeUseASmaller => Chinese ? "效果区域过大，请缩小到 1600 万像素以内。" : "Effect too large. Use a smaller region (up to 16 MP).";
    public static string EffectLimitReachedRemoveAMark => Chinese ? "效果已达上限，请移除标注或缩小区域。" : "Effect limit reached. Remove a mark or use a smaller region.";
    public static string PinoraEditCapture => Chinese ? "Pinora · 截图编辑" : "Pinora · Edit capture";
    public static string DrawingTool => Chinese ? "绘图工具" : "Drawing tool";
    public static string Color => Chinese ? "颜色" : "Color";
    public static string Width => Chinese ? "宽度" : "Width";
    public static string StrokeWidth => Chinese ? "线宽" : "Stroke width";
    public static string LinePattern => Chinese ? "线型" : "Line pattern";
    public static string EffectSize => Chinese ? "效果大小" : "Effect size";
    public static string BlockSizeOrBlurRadiusIn => Chinese ? "色块大小或模糊半径（像素）" : "Block size or blur radius in pixels";
    public static string Ellipse => Chinese ? "椭圆" : "Ellipse";
    public static string MarkRotation => Chinese ? "旋转角度" : "Mark rotation";
    public static string NumberSeries => Chinese ? "编号样式" : "Number series";
    public static string Undo => Chinese ? "撤销" : "Undo";
    public static string Redo => Chinese ? "重做" : "Redo";
    public static string Zoom => Chinese ? "缩放" : "Zoom";
    public static string OutputStyleAppliedOnExport => Chinese ? "导出样式 · 导出时生效" : "Output style · applied on export";
    public static string Radius => Chinese ? "圆角" : "Radius";
    public static string Border => Chinese ? "边框" : "Border";
    public static string BorderColor => Chinese ? "边框颜色" : "Border color";
    public static string Shadow => Chinese ? "阴影" : "Shadow";
    public static string ShadowColor => Chinese ? "阴影颜色" : "Shadow color";
    public static string Opacity => Chinese ? "不透明度 %" : "Opacity %";
    public static string Background => Chinese ? "背景" : "Background";
    public static string BlankForTransparentOrRRGGBB => Chinese ? "留空为透明，或输入 #RRGGBB" : "Blank for transparent or #RRGGBB";
    public static string TextToPlace => Chinese ? "标注文字" : "Text to place";
    public static string Cancel => Chinese ? "取消" : "Cancel";
    public static string UploadDialog => Chinese ? "上传…" : "Upload…";
    public static string Scan => Chinese ? "扫码" : "Scan";
    public static string Pin => Chinese ? "贴图" : "Pin";
    public static string QuickSave => Chinese ? "快速保存" : "Quick save";
    public static string QuickSaveToConfiguredFolder => Chinese ? "快速保存到指定文件夹" : "Quick save to configured folder";
    public static string SaveDialog => Chinese ? "另存为…" : "Save…";
    public static string Copy => Chinese ? "复制" : "Copy";
    public static string Red => Chinese ? "红色" : "Red";
    public static string Yellow => Chinese ? "黄色" : "Yellow";
    public static string Blue => Chinese ? "蓝色" : "Blue";
    public static string Green => Chinese ? "绿色" : "Green";
    public static string White => Chinese ? "白色" : "White";
    public static string Black => Chinese ? "黑色" : "Black";
    public static string Fit => Chinese ? "适应" : "Fit";
    public static string Magnification => Chinese ? "放大倍数 2–8×" : "Magnification 2–8×";
    public static string SizeInPixels => Chinese ? "尺寸（像素）" : "Size in pixels";
    public static string PlaceText => Chinese ? "单击输入文字，或在画布按空格从可见区中心输入。Enter 确认，Esc 取消。"
        : "Click to type or press Space on the canvas to type at the center of the view. Enter to apply, Esc to cancel.";
    public static string PlaceStep => Chinese ? "单击放置编号，或在画布按空格放在可见区中心。可输入说明，再点下一处继续编号，Esc 取消。"
        : "Click to place a step, or press Space on the canvas to place it at the center of the view. Add a caption or click again for the next step. Esc cancels.";
    public static string StepDescription => Chinese ? "步骤说明（可选）" : "Step description (optional)";
    public static string ClickAMarkToRemoveIt => Chinese ? "单击标注即可擦除。" : "Click a mark to remove it.";
    public static string DragToMagnifyTheCenterOf => Chinese ? "拖动选区，放大区域中心。" : "Drag to magnify the center of the selected area.";
    public static string DrawAClosedAreaToFill => Chinese ? "绘制闭合区域，用当前颜色填充。" : "Draw a closed area to fill it with the current color.";
    public static string ClickToPlaceTheNextNumber => Chinese ? "单击放置下一个编号。" : "Click to place the next number.";
    public static string DragToApplyForSensitiveData => Chinese ? "拖动应用效果。敏感信息请用纯色遮盖。" : "Drag to apply. For sensitive data, use solid Redact instead.";
    public static string DragToCoverPixelsWithSolid => Chinese ? "拖动以纯黑色遮盖画面。" : "Drag to cover pixels with solid black.";
    public static string DragOnTheImageToDraw => Chinese ? "拖动绘制，右键取消当前笔画。" : "Drag on the image to draw. Right-click to discard the current stroke.";
    public static string ApplyingEffectEscToCancel => Chinese ? "正在应用效果… 按 Esc 取消。" : "Applying effect… Esc to cancel.";
    public static string EffectAppliedForSensitiveContentUse => Chinese ? "效果已应用。敏感信息请用纯色遮盖。" : "Effect applied. For sensitive content use solid Redact.";
    public static string EffectCancelled => Chinese ? "已取消效果。" : "Effect cancelled.";
    public static string CouldNotApplyEffectTryA => Chinese ? "无法应用效果，请缩小区域。" : "Could not apply effect. Try a smaller region.";
    public static string CheckOutputStyleUseRRGGBBRadius => Chinese ? "请检查导出样式。颜色使用 #RRGGBB，圆角 0–16384，边框和阴影 0–1024，不透明度 0–100。" : "Check output style. Use #RRGGBB, radius 0–16384, border and shadow 0–1024, opacity 0–100.";
    public static string OutputFailedCheckTheFileExtension => Chinese ? "输出失败，请检查扩展名、文件夹权限或剪贴板后重试。" : "Output failed. Check the file extension, folder permissions or clipboard and try again.";
    internal static string ProductName => Chinese && ShellIdentity.Preview ? "Pinora 预览版" : ShellIdentity.Product;
    public static string PinoraNotifications => Chinese
        ? (ShellIdentity.Preview ? "Pinora 预览版通知" : "Pinora 通知")
        : ShellIdentity.Product + " notifications";
    public static string CopyText => Chinese ? "复制文字" : "Copy text";
    public static string RecognizingLocallyDialog => Chinese ? "正在本地识别…" : "Recognizing locally…";
    public static string PinoraOfflineBarcodeScan => Chinese ? "Pinora · 离线扫码" : "Pinora · Offline barcode scan";
    public static string PinoraWindowsOCR => Chinese ? "Pinora · 文字识别" : "Pinora · Windows OCR";
    public static string Close => Chinese ? "关闭" : "Close";
    public static string ScanAgain => Chinese ? "重新扫描" : "Scan again";
    public static string Recognize => Chinese ? "识别" : "Recognize";
    public static string UserLanguages => Chinese ? "系统语言" : "User languages";
    public static string WindowsOCRLanguage => Chinese ? "Windows OCR 语言" : "Windows OCR language";
    public static string RemoteOCRDialog => Chinese ? "远程识别…" : "Remote OCR…";
    public static string TranslateDialog => Chinese ? "翻译…" : "Translate…";
    public static string Copied => Chinese ? "已复制。" : "Copied.";
    public static string ClipboardUnavailableTryAgain => Chinese ? "剪贴板不可用，请重试。" : "Clipboard unavailable. Try again.";
    public static string SelectASmallerImageUpTo => Chinese ? "请缩小图片，单边不超过 8192 像素，总计不超过 1600 万像素。" : "Select a smaller image (up to 8192 pixels per side and 16 MP total).";
    public static string ScanningLocallyDialog => Chinese ? "正在本地扫描…" : "Scanning locally…";
    public static string ScannedLocallyCheckTheTextBefore => Chinese ? "已在本地扫描，请核对结果后再使用。" : "Scanned locally. Check the text before using it.";
    public static string NoCodeFound => Chinese ? "未发现二维码或条码。" : "No code found.";
    public static string NoTextFound => Chinese ? "未识别到文字。" : "No text found.";
    public static string RecognitionTimedOutTryASmaller => Chinese ? "识别超时，请缩小选区。" : "Recognition timed out. Try a smaller selection.";
    public static string TooManyResultsSelectASmaller => Chinese ? "结果过多，请缩小选区。" : "Too many results. Select a smaller area.";
    public static string ScannerBusyOrUnavailableRetryWith => Chinese ? "扫描器忙或不可用，请缩小区域后重试。" : "Scanner busy or unavailable. Retry with a smaller area.";
    public static string WindowsOCRUnavailableCheckInstalledOCR => Chinese ? "Windows OCR 不可用，请检查已安装的识别语言和图片尺寸。" : "Windows OCR unavailable. Check installed OCR languages and image dimensions.";
    public static string InvalidImageDimensions => Chinese ? "图片尺寸无效。" : "Invalid image dimensions.";
    public static string APreviousScanIsStillFinishing => Chinese ? "上一次扫描仍在结束中。" : "A previous scan is still finishing.";
    public static string PinoraCapture => Chinese ? "Pinora 截图" : "Pinora capture";
    public static string CopySelectedImageEnter => Chinese ? "复制选区 (C / Enter)" : "Copy selected image (C / Enter)";
    public static string CopySelectedImageC => Chinese ? "复制选区 (C / Ctrl+C)" : "Copy selected image (C / Ctrl+C)";
    public static string AnnotateEnter => Chinese ? "标注选区 (E / Enter)" : "Annotate selection (E / Enter)";
    public static string CaptureMoreActions => Chinese ? "更多截图操作" : "More capture actions";
    internal static string ReplayRecentImages => Chinese ? "回放历史截图" : "Replay recent images";
    public static string CaptureReplayHistory => $"{ReplayRecentImages} (Page Up)";
    public static string Edit => Chinese ? "编辑" : "Edit";
    public static string AnnotateE => Chinese ? "编辑标注 (E)" : "Annotate (E)";
    public static string Save => Chinese ? "保存" : "Save";
    public static string SaveImageS => Chinese ? "保存图片 (S / Ctrl+S)" : "Save image (S / Ctrl+S)";
    public static string QuickSaveQ => Chinese ? "快速保存 (Q / Ctrl+Shift+S)" : "Quick save (Q / Ctrl+Shift+S)";
    public static string ReadTextLocallyO => Chinese ? "本地文字识别 (O)" : "Read text locally (O)";
    public static string ReadQRAndBarcodesOfflineB => Chinese ? "离线识别二维码和条码 (B)" : "Read QR and barcodes offline (B)";
    public static string Scroll => Chinese ? "滚动截图" : "Scroll";
    public static string CaptureAScrollingWindowL => Chinese ? "滚动截图 (L)" : "Capture a scrolling window (L)";
    public static string PinSelectedImageP => Chinese ? "贴图 (P / Ctrl+T)" : "Pin selected image (P / Ctrl+T)";
    public static string ReviewBeforeUploadingToMicroBin => Chinese ? "上传至 MicroBin 前预览" : "Review before uploading to MicroBin";
    public static string Size => Chinese ? "尺寸" : "Size";
    public static string ExactPositionAndDimensionsG => Chinese ? "精确位置与尺寸 (D / G)" : "Exact position and dimensions (D / G)";
    public static string AdvancedLoupe => Chinese ? "放大镜高级设置" : "Advanced magnifier options";
    public static string ResetLoupeOptions => Chinese ? "恢复放大镜默认值" : "Reset magnifier options";
    public static string MagnifyMCopyColorFChange => Chinese ? "放大 (M)、复制颜色 (F2)、切换格式 (F3)" : "Magnify (M), copy color (F2), change format (F3)";
    public static string PreviousRegionNextRegion => Chinese ? "上一选区 (,) · 下一选区 (.)" : "Previous region (,) · Next region (.)";
    public static string PinoraSelectPixelsOrScale => Chinese ? "Pinora · 选择区域或缩放" : "Pinora · Select pixels or scale";
    public static string Height => Chinese ? "高度" : "Height";
    public static string DragToSelectCropsOpenA => Chinese ? "拖动选择区域。裁剪将从当前画面创建新贴图。" : "Drag to select. Crops open a new pin from the displayed frame.";
    public static string Pixels => Chinese ? "像素" : "Pixels";
    public static string EnterADimensionWithin => Chinese ? "请输入缩放范围在 1%–1600% 之间的尺寸。" : "Enter a dimension within 1%–1600%.";
    public static string CheckPixelBounds => Chinese ? "请检查像素范围。" : "Check pixel bounds.";
    public static string SetWidth => Chinese ? "设置宽度" : "Set width";
    public static string SetHeight => Chinese ? "设置高度" : "Set height";
    public static string CropToNewPin => Chinese ? "裁剪为新贴图" : "Crop to new pin";
    public static string Thumbnail => Chinese ? "缩略图" : "Thumbnail";
    public static string PinoraRestoreClicksFromTray => Chinese ? "已穿透 · 右键托盘图标 → 恢复鼠标操作" : "Click-through on · Right-click the tray icon → Restore mouse interaction";
    public static string PinoraClickThroughUnavailable => Chinese ? "Pinora · 鼠标穿透不可用" : "Pinora · Click through unavailable";
    public static string PinoraCropAFrameToA => Chinese ? "Pinora · 请先裁剪为新贴图" : "Pinora · Crop a frame to a new pin first";
    public static string PinoraDropOneImageFile => Chinese ? "Pinora · 请拖入一张图片" : "Pinora · Drop one image file";
    public static string PinoraFileUnavailable => Chinese ? "Pinora · 文件不可用" : "Pinora · File unavailable";
    public static string ClosePin => Chinese ? "关闭贴图" : "Close pin";
    public static string PinoraClipboardUnavailable => Chinese ? "Pinora · 剪贴板不可用" : "Pinora · Clipboard unavailable";
    public static string CopySourceText => Chinese ? "复制原文" : "Copy source text";
    public static string EditColorDialog => Chinese ? "编辑颜色…" : "Edit color…";
    public static string CopyLabel => Chinese ? "复制 " : "Copy ";
    public static string CropThumbnailOrExactSizeDialog => Chinese ? "裁剪、缩略图或精确尺寸…" : "Crop, thumbnail or exact size…";
    public static string RestoreFullPin => Chinese ? "恢复完整贴图" : "Restore full pin";
    public static string MagnifierM => Chinese ? "放大镜     M" : "Magnifier     M";
    public static string SnapToEdgesOnOff => Chinese ? "切换边缘吸附" : "Snap to edges on / off";
    public static string ClickThroughRecoverFromTray => Chinese ? "鼠标穿透 · 从托盘恢复" : "Click through · recover from tray";
    public static string AlwaysOnTopOnOff => Chinese ? "切换置顶" : "Always on top on / off";
    public static string CopyDisplayedPixelsCtrlC => Chinese ? "复制当前画面     Ctrl+C" : "Copy displayed pixels     Ctrl+C";
    public static string CopyOriginalGIFIncludesMetadata => Chinese ? "复制原始 GIF（含元数据）" : "Copy original GIF (includes metadata)";
    public static string PlayPauseSpace => Chinese ? "播放 / 暂停     空格" : "Play / pause     Space";
    public static string HalfSpeed => Chinese ? "半速" : "Half speed";
    public static string NormalSpeed => Chinese ? "正常速度" : "Normal speed";
    public static string DoubleSpeed => Chinese ? "两倍速" : "Double speed";
    public static string CopyOriginal => Chinese ? "复制原图" : "Copy original";
    public static string FitWindow => Chinese ? "适应窗口" : "Fit window";
    public static string ActualPixels => Chinese ? "实际像素     1" : "Actual pixels     1";
    public static string RotateRightR => Chinese ? "向右旋转     R" : "Rotate right     R";
    public static string RotateLeftShiftR => Chinese ? "向左旋转     Shift+R" : "Rotate left     Shift+R";
    public static string FlipHorizontallyH => Chinese ? "水平翻转     H" : "Flip horizontally     H";
    public static string FlipVerticallyV => Chinese ? "垂直翻转     V" : "Flip vertically     V";
    public static string ResetOrientation => Chinese ? "重置方向" : "Reset orientation";
    public static string Grayscale => Chinese ? "灰度     5" : "Grayscale     5";
    public static string Invert => Chinese ? "反色     6" : "Invert     6";
    public static string LockPosition => Chinese ? "锁定位置和窗口大小 (L)" : "Lock position and window size (L)";
    public static string UnlockPosition => Chinese ? "解锁位置和窗口大小 (L)" : "Unlock position and window size (L)";
    public static string Locked => Chinese ? "已锁定" : "Locked";
    public static string Unlocked => Chinese ? "已解锁" : "Unlocked";
    public static string OpacityCtrlWheel => Chinese ? "不透明度     Ctrl+滚轮" : "Opacity     Ctrl+wheel";
    public static string LightDarkBackground => Chinese ? "浅色 / 深色背景" : "Light / dark background";
    public static string ShowOnlyThisGroup => Chinese ? "仅显示此组" : "Show only this group";
    public static string ShowAllGroups => Chinese ? "显示所有分组" : "Show all groups";
    public static string HidePin => Chinese ? "隐藏贴图" : "Hide pin";
    public static string ClosePinEsc => Chinese ? "关闭贴图     Esc" : "Close pin     Esc";
    public static string Snap => Chinese ? " · 吸附" : " · Snap";
    public static string PinoraWorkingDialog => Chinese ? "Pinora · 处理中…" : "Pinora · Working…";
    public static string PinoraOperationFailedRetry => Chinese ? "Pinora · 操作失败，请重试" : "Pinora · Operation failed, retry";
    public static string NoClosedPinRetained => Chinese ? "没有保留的贴图。" : "No closed pin retained.";
    public static string PinLimitReachedCloseAnExisting => Chinese ? "贴图已达上限，请关闭已有贴图或缩小选区。" : "Pin limit reached. Close an existing pin or select a smaller region.";
    public static string FCopyFFormatFStyle => Chinese ? "F2 复制 · F3 格式 · 滚轮缩放" : "F2 Copy · F3 Format · Wheel zoom";
    public static string CopiedLabel => Chinese ? "已复制" : "Copied";
    public static string ClipboardBusyFToRetry => Chinese ? "剪贴板忙 · 按 F2 重试" : "Clipboard busy · F2 to retry";
    public static string PinoraCaptureSettings => ProductName + (Chinese ? " · 截图设置" : " · Capture settings");
    public static string Shortcuts => Chinese ? "快捷键" : "Shortcuts";
    public static string SwapShortcuts => Chinese ? "互换快捷键" : "Swap shortcuts";
    public static string DefaultShortcuts => Chinese ? "恢复默认快捷键" : "Reset shortcuts";
    public static string ShortcutHint => Chinese
        ? "保存后生效。按下贴图快捷键时会读取剪贴板。两个快捷键都可禁用，仍可右键单击托盘图标选择区域截图或剪贴板贴图。"
        : "Save to apply. The pin shortcut reads the clipboard when pressed. With both shortcuts disabled, right-click the tray icon to capture or pin.";
    public static string SmartWindowSelection => Chinese ? "悬停预览窗口，单击选中" : "Preview windows on hover and select with a click";
    public static string SelectionWidth => Chinese ? "选区边框宽度（1–12 px）" : "Selection width (1–12 px)";
    public static string SelectionColor => Chinese ? "选区边框颜色" : "Selection color";
    public static string LoupeMode => Chinese ? "截图放大镜" : "Capture magnifier";
    public static string LoupeGrid => Chinese ? "取样范围" : "Sample area";
    public static string LoupeMarker => Chinese ? "中心标记" : "Center marker";
    public static string LoupeSize => Chinese ? "倍率（4–18×）" : "Zoom (4–18×)";
    public static string LoupeOn => Chinese ? "放大镜：开" : "Loupe on";
    public static string LoupeOff => Chinese ? "放大镜：关" : "Loupe off";
    public static string LoupeOptions => Chinese ? "放大镜选项" : "Loupe options";
    public static string LoupeOutline => Chinese ? "方框" : "Outline";
    public static string LoupeCrosshair => Chinese ? "十字线" : "Crosshair";
    public static string LoupeHidden => Chinese ? "隐藏" : "Hidden";
    public static string LoupeGuides => Chinese ? "显示网格线" : "Show grid lines";
    public static string LoupeCoords => Chinese ? "显示像素坐标" : "Show pixel coordinates";
    public static string LoupeTips => Chinese ? "快捷键提示" : "Shortcut tips";
    public static string LoupeHint => Chinese ? "截图时按 M 开关，F9 切换范围，F10 切换标记，F11 切换倍率。滚轮微调仅本次生效。外观设置也用于新贴图的取色放大镜。" : "Press M during capture to toggle, F9 for area, F10 for marker and F11 for zoom. Wheel changes last for this capture. New pin magnifiers share these visual settings.";
    public static string CompactZoom => Chinese ? "紧凑 7×" : "Compact 7×";
    public static string StandardZoom => Chinese ? "标准 9×" : "Standard 9×";
    public static string LargeZoom => Chinese ? "大号 13×" : "Large 13×";
    public static string DoubleClickCopy => Chinese ? "双击选区复制截图" : "Double-click the selection to copy";
    public static string CaptureHint => Chinese ? "按 M 切换放大镜。放大镜开启时单击选择单个像素。随时可按 W 选窗口或按 U 选控件。" : "M toggles the magnifier. Click to select a pixel while magnifying. Use W to select a window or U to select a control.";
    public static string PinDefaults => Chinese ? "贴图" : "Pins";
    public static string StyleDefaults => Chinese ? "标注" : "Annotations";
    public static string AppearancePageTitle => Chinese ? "外观" : "Appearance";
    public static string PinAbove => Chinese ? "置顶显示" : "Keep on top";
    public static string PinEdges => Chinese ? "靠近边缘时吸附" : "Snap to edges";
    public static string PinFreeze => Chinese ? "锁定位置和大小" : "Lock position and size";
    public static string ToolbarPlacement => Chinese ? "操作栏对齐" : "Toolbar alignment";
    public static string PinHistoryLimit => Chinese ? "可恢复贴图数量（1–10）" : "Closed pin limit (1–10)";
    public static string HistoryHelp => Chinese ? "在托盘的贴图菜单开启保留。缩小数量并保存会立即移除较早的记录。" : "Enable retention in the tray’s Pins menu. Saving a smaller limit drops older pins immediately.";
    public static string PinThumb => Chinese ? "缩略图长边（32–1024 DIP）" : "Thumbnail long edge (32–1024 DIP)";
    public static string FrameWidth => Chinese ? "边框宽度（0–12 px）" : "Border width (0–12 px)";
    public static string PinHint => Chinese ? "仅对新贴图生效，现有贴图保持原样。" : "Only new pins use these settings.";
    public static string RememberTools => Chinese ? "跨会话记住每个工具的样式" : "Remember each tool’s style across sessions";
    public static string ForgetTools => Chinese ? "清除已记忆的样式" : "Clear saved styles";
    public static string ResetPage => Chinese ? "恢复默认值" : "Restore defaults";
    public static string StyleHint => Chinese
        ? "可记住字号，字体仅在本次编辑中保留。样式不包含文字或图像。更改默认值或关闭记忆后，保存时会清除各工具的样式。"
        : "Saved styles include font size. Font choices last for one editing session. Text and images are excluded. Changing defaults or disabling memory clears saved styles when you save.";
    public static string AppTheme => Chinese ? "主题" : "Theme";
    public static string ThemeHint => Chinese ? "保存后生效。跟随系统时，界面随 Windows 应用模式自动切换。" : "Save to apply. System mode follows the Windows app color setting.";
    public static string ResetCapture => Chinese ? "恢复截图默认值" : "Reset capture options";
    public static string NoDelay => Chinese ? "立即" : "Now";
    public static string GlobalShortcut => Chinese ? "全局截图快捷键" : "Global shortcut";
    public static string RecordDialog => Chinese ? "录制…" : "Record…";
    public static string PinClipboardShortcut => Chinese ? "剪贴板贴图快捷键" : "Pin clipboard shortcut";
    public static string DelayBeforeCaptureSeconds => Chinese ? "截图延迟（0–30 秒）" : "Delay before capture (0–30 seconds)";
    public static string DefaultFileFormat => Chinese ? "默认文件格式" : "Default file format";
    public static string JPEGQuality => Chinese ? "JPEG 质量（1–100）" : "JPEG quality (1–100)";
    public static string QuickSaveName => Chinese ? "快速保存文件名" : "Quick save name";
    public static string UseYyyyMMDdHHmmssSeq => Chinese ? "可用 $yyyy-MM-dd$、$HHmmss$、$seq$。用 $$ 表示 $，留空使用默认值。" : "Use $yyyy-MM-dd$, $HHmmss$, $seq$ or $$ for a literal $. Leave blank for default.";
    public static string ExistingFolderBlankForDownloadsPinora => Chinese
        ? $"保存目录（留空使用 Downloads\\{ShellIdentity.Product}）"
        : $"Existing folder (blank for Downloads\\{ShellIdentity.Product})";
    public static string BrowseDialog => Chinese ? "浏览…" : "Browse…";
    public static string LocalAbsolutePathOrEnvironmentTemplate => Chinese ? "支持本地绝对路径或环境变量。保存前请确认云同步设置。" : "Local absolute path or environment template. Check cloud sync before saving.";
    public static string Disabled => Chinese ? "已禁用" : "Disabled";
    public static string UseCtrlOrAltWithLetters => Chinese ? "使用 Ctrl、Alt 或 Win 搭配字母、数字、标点或导航键，也可用 F1–F24（F12 除外）。可加 Shift，按 Esc 取消。" : "Use Ctrl, Alt or Win with letters, digits, punctuation or navigation keys, or F1–F24 except F12. Shift is optional. Esc cancels.";
    public static string ShortcutRecordedSaveToApply => Chinese ? "已录制快捷键，保存后生效。" : "Shortcut recorded. Save to apply.";
    public static string UnsupportedShortcutTryCtrlAltS => Chinese ? "不支持该组合，请尝试 Ctrl+Alt+S 或按 Esc 取消。" : "Unsupported shortcut. Try Ctrl+Alt+S or press Esc to cancel.";
    public static string InvalidFileNameTemplate => Chinese ? "文件名模板无效。" : "Invalid file name template.";
    public static string CannotManageStartupCheckWindowsPermissions => Chinese ? "无法管理开机自启，请检查 Windows 权限。" : "Cannot manage startup. Check Windows permissions.";
    public static string CheckQuickSaveNameUseA => Chinese ? "请检查快速保存文件名，模板不能包含路径或扩展名。" : "Check quick save name. Use a valid template without a path or extension.";
    public static string UseDifferentShortcutsForCaptureAnd => Chinese ? "截图与剪贴板贴图的快捷键不能相同。" : "Use different shortcuts for capture and clipboard pins.";
    public static string UseALocalAbsoluteDirectory => Chinese ? "请使用本地绝对路径。" : "Use a local absolute directory.";
    public static string UnableToSaveCheckPermissionsAnd => Chinese ? "无法保存，请检查权限和现有设置文件。" : "Unable to save. Check permissions and the existing settings file.";
    internal static string CouldNotApplySettings => Chinese ? "无法应用设置，请检查更改后重试。" : "Could not apply settings. Review your changes and try again.";
    internal static string ShortcutUnavailable(ShortcutTarget target, string shortcut)
    {
        string action = target == ShortcutTarget.PinClipboard ? PinClipboardShortcut : Chinese ? "截图快捷键" : "Capture shortcut";
        return Chinese ? $"{action} {shortcut} 不可用。请更换快捷键或选择“{Disabled}”。"
            : $"{action} {shortcut} is unavailable. Choose another shortcut or select “{Disabled}”.";
    }
    public static string CacheUnsaved => Chinese ? "暂存未同步，重启后已删除的图片可能再次出现。检查目录后关闭最近图片即可重试。" :
        "Cache not synced. Deleted images may return on restart. Check the folder and close Recent images to retry.";
    public static string AutoHistoryFailure => Chinese ? "加密暂存未加载，旧图可能仍在磁盘上。请先另存需要的图片，检查原暂存目录后重启 Pinora 重试。" :
        "Cache not loaded. Earlier images may still be on disk. Save any images you need, check the original folder and restart Pinora to retry.";
    public static string HistoryStorage => Chinese ? "自动暂存、加密快照与旧版导入" : "Automatic history, snapshots and import";
    public static string WholeHistorySnapshot => Chinese ? "保存快照包含完整列表，筛选不影响保存范围。" : "Snapshots include the entire list, regardless of filters.";
    public static string StarredOnly => Chinese ? "仅星标" : "Starred only";
    public static string SessionName => Chinese ? "图片名称" : "Image name";
    public static string SessionHint => Chinese ? "回车保存，留空清除。名称和星标随图片加密保存，不阻止淘汰。" : "Enter to save, blank to clear. Names and stars follow encrypted images and do not prevent eviction.";
    public static string GallerySearch => Chinese ? "日期、尺寸或操作" : "Date, size or action";
    public static string GalleryShape => Chinese ? "图片方向" : "Orientation";
    public static string GallerySort => Chinese ? "排序方式" : "Sort by";
    public static string SelectVisible => Chinese ? "全选结果" : "Select results";
    public static string GalleryOcr => Chinese ? "识别文字" : "OCR";
    public static string GalleryActual => Chinese ? "实际像素" : "Actual pixels";
    public static string PinoraRecentImages => ProductName + (Chinese ? " · 最近图片" : " · Recent images");
    public static string RememberOutputsUntilExit => Chinese ? "退出前记住输出图片" : "Remember outputs until exit";
    public static string MaximumImages => Chinese ? "最多保留" : "Maximum images";
    public static string KeepsTheImageSentToCopy => Chinese
        ? "勾选后，成功复制、保存或贴图的图片会保留在内存中。取消勾选会清空列表。关闭此窗口不会清空列表。调低上限会移除较早的图片。文件、贴图和剪贴板不受影响。"
        : "When checked, copied, saved and pinned images stay in memory. Unchecking clears the list. Closing this window keeps it. Lowering the limit removes older images. Files, pins and the clipboard are unaffected.";
    public static string SaveEncryptedSnapshotDialog => Chinese ? "保存加密快照…" : "Save encrypted snapshot…";
    public static string RestoreSnapshotDialog => Chinese ? "恢复快照…" : "Restore snapshot…";
    public static string ImportLegacyDialog => Chinese ? "导入旧版…" : "Import legacy…";
    public static string DeleteSnapshotDialog => Chinese ? "删除快照…" : "Delete snapshot…";
    public static string TheSnapshotIsSeparateChangesHere => Chinese ? "快照独立保存，此处的更改不会自动更新或删除快照。" : "The snapshot is separate. Changes here never update or delete it automatically.";
    public static string Remove => Chinese ? "移除" : "Remove";
    public static string ClearList => Chinese ? "清空列表" : "Clear list";
    public static string RecentImages => Chinese ? "最近图片" : "Recent images";
    public static string WorkingDialog => Chinese ? "处理中…" : "Working…";
    public static string Done => Chinese ? "已完成。" : "Done.";
    public static string CouldNotCompleteCheckLocalStorage => Chinese ? "操作失败，请检查本地存储、快照或旧版文件。" : "Could not complete. Check local storage, snapshot or legacy files.";
    public static string StoreTheseImagesOnDiskFor => Chinese ? "为当前 Windows 账户将这些图片、名称及星标保存到磁盘并覆盖旧快照吗？" : "Store these images, names and stars on disk for this Windows account, replacing any previous snapshot?";
    public static string RestoreSnapshotList => Chinese ? "用已保存的快照替换整个列表吗？" : "Replace the entire list with the saved snapshot?";
    public static string DeleteTheEncryptedSnapshotOnDisk => Chinese ? "删除磁盘上的加密快照吗？当前列表将保留。" : "Delete the encrypted snapshot on disk? The session list will stay open.";
    public static string ImportLegacyList => Chinese ? "用旧版索引中的 PNG 图片替换整个列表吗？原文件不会更改。" : "Replace the entire list with PNGs from the legacy index? Original files will stay unchanged.";
    public static string EnterALargerPixelBoxFor => Chinese ? "请增大选区以适应此比例。" : "Enter a larger pixel box for this ratio.";
    public static string Apply => Chinese ? "应用" : "Apply";
    public static string PresetName => Chinese ? "预设名称" : "Preset name";
    public static string Store => Chinese ? "保存预设" : "Store";
    public static string CheckBoundsOrNameCharactersPresets => Chinese ? "请检查范围或名称（1–40 字符，最多 8 个预设）。" : "Check bounds or name (1–40 characters, 8 presets).";
    public static string SavedForThisDisplayLayoutUntil => Chinese ? "已为当前显示器布局保存，退出后失效。" : "Saved for this display layout until exit.";
    public static string Load => Chinese ? "载入" : "Load";
    public static string ChooseAPreset => Chinese ? "请选择预设。" : "Choose a preset.";
    public static string DIPRelativeToThisDisplayEsc => Chinese ? "相对此显示器的 DIP · 按 Esc 关闭" : "DIP relative to this display · Esc to dismiss";
    public static string DesktopPixelsEscToDismiss => Chinese ? "桌面像素 · 按 Esc 关闭" : "Desktop pixels · Esc to dismiss";
    public static string CheckDesktopBoundsDisplayOverlapAnd => Chinese ? "请检查桌面边界、显示器重叠与 4800 万像素上限。" : "Check desktop bounds, display overlap and 48 MP limit.";
    public static string HTTPSBaseURL => Chinese ? "HTTPS 服务地址" : "HTTPS base URL";
    public static string Model => Chinese ? "模型" : "Model";
    public static string APIKey => Chinese ? "API 密钥" : "API key";
    public static string UseSavedKey => Chinese ? "使用已保存的密钥" : "Use saved key";
    public static string StoreDialog => Chinese ? "存储…" : "Store…";
    public static string ForgetDialog => Chinese ? "忘记…" : "Forget…";
    public static string CopyAllResults => Chinese ? "复制全部结果" : "Copy all results";
    public static string CopySelection => Chinese ? "复制选中内容" : "Copy selection";
    public static string CancelRequest => Chinese ? "取消请求" : "Cancel request";
    public static string ReviewAndSendDialog => Chinese ? "确认并发送…" : "Review and send…";
    public static string OnlyStoreWritesToWindowsCredential => Chinese ? "服务配置和密钥分开保存。密钥仅用于此服务和操作。" : "Profiles and keys are saved separately. Keys are scoped to this service and operation.";
    public static string Result => Chinese ? "结果" : "Result";
    public static string RemoteTranslation => Chinese ? "远程翻译" : "Remote translation";
    public static string RemoteOCR => Chinese ? "远程文字识别" : "Remote OCR";
    public static string ReviewTheTextBeforeSendingThe => Chinese ? "发送前请核对文字，服务可能保留文字。不会发送图片。" : "Review the text before sending. The service may retain it. No image will be sent.";
    public static string CheckTheServiceAndContentBefore => Chinese ? "发送前请核对服务和内容。" : "Check the service and content before sending.";
    public static string StoreOrReplaceTheKeyFor => Chinese ? "在 Windows 凭据管理器中保存或替换此地址的密钥吗？" : "Store or replace the key for this destination in Windows Credential Manager?";
    public static string DeleteTheSavedKeyForThis => Chinese ? "删除此地址已保存的密钥吗？" : "Delete the saved key for this destination?";
    public static string SavedKeyRemoved => Chinese ? "已移除保存的密钥。" : "Saved key removed.";
    public static string Complete => Chinese ? "已完成。" : "Complete.";
    public static string Cancelled => Chinese ? "已取消。" : "Cancelled.";
    public static string RequestTimedOut => Chinese ? "请求超时。" : "Request timed out.";
    public static string CheckHTTPSBaseURLKeyModel => Chinese ? "请检查 HTTPS 地址、密钥、模型和输入限制（文字 32 KiB 或 PNG 16 MiB）。" : "Check HTTPS base URL, key, model and input limits (32 KiB text or 16 MiB PNG).";
    public static string OperationFailedCheckTheServiceCredential => Chinese ? "操作失败，请检查服务、凭据和响应格式。" : "Operation failed. Check the service, credential and response format.";
    public static string ClipboardUnavailable => Chinese ? "剪贴板不可用。" : "Clipboard unavailable.";
    public static string PinoraScrollCapture => Chinese ? "Pinora · 滚动截图" : "Pinora · Scroll capture";
    public static string CaptureHidesThisWindowForUp => Chinese ? "每段最多 8 秒。手动时请缓慢滚动，自动模式会向选区中部发送滚轮消息。" : "Up to 8 seconds per segment. Scroll slowly or choose automatic wheel input at the center of the region. ";
    public static string UseTheCaptureShortcutToPause => Chinese ? "按截图快捷键暂停，或从托盘取消。预览空闲 60 秒后关闭。" : "Use the capture shortcut to pause or cancel from the tray. Review closes after 60 seconds of inactivity.";
    public static string TrimTopPx => Chinese ? "裁去顶部 (px)" : "Trim top (px)";
    public static string BottomPx => Chinese ? "底部 (px)" : "Bottom (px)";
    public static string AllowSmallChanges => Chinese ? "允许轻微变化（≤2%）" : "Allow small changes (≤2%)";
    public static string FixedTop => Chinese ? "固定顶部" : "Fixed top";
    public static string FixedBottom => Chinese ? "固定底部" : "Fixed bottom";
    public static string CaptureS => Chinese ? "截取 8 秒" : "Capture 8 s";
    public static string ReviewInEditor => Chinese ? "在编辑器中查看" : "Review in editor";
    public static string LeaveAtLeastScrollingRowsBetween => Chinese ? "固定栏之间至少保留 32 行滚动内容。" : "Leave at least 32 scrolling rows between the fixed bars.";
    public static string TrimMustLeaveAtLeastOne => Chinese ? "裁剪后至少保留一行，请输入非负整数像素。" : "Trim must leave at least one row. Use non-negative whole pixels.";
    public static string NoStoredDesktopForThisLayout => Chinese ? "此布局没有已保存的桌面。" : "No stored desktop for this layout.";
    public static string StoredDesktopFForLiveCapture => Chinese ? "正在回放桌面快照 · F5 实时截图" : "Replaying snapshot · F5 for live capture";
    public static string ReplayUnavailable => Chinese ? "无法加载桌面快照。" : "Could not load the desktop snapshot.";
    public static string FullDesktopRetainedInMemoryF => Chinese ? "完整桌面已保存在内存 · F7 回放 · F8 清除" : "Full desktop retained in memory · F7 replay · F8 forget";
    public static string DesktopExceedsMPNoNewSnapshot => Chinese ? "桌面超过 2400 万像素，未保存新快照。" : "Desktop exceeds 24 MP. No new snapshot stored.";
    public static string StoredDesktopRemovedFForLive => Chinese ? "已清除快照，当前仍在回放 · F5 实时截图" : "Snapshot cleared. Replay still active · F5 for live capture";
    public static string StoredDesktopRemoved => Chinese ? "已清除桌面快照" : "Desktop snapshot cleared";
    public static string ScrollNeedsLiveCapture => Chinese ? "滚动截图需要实时画面。" : "Scroll needs a live capture.";
    public static string ReplayWarning(string reason) => reason + "\n" +
        (Chinese ? "当前仍在回放 · F5 实时截图" : "Replay still active · F5 for live capture");
    public static string PinoraEditColor => Chinese ? "Pinora · 编辑颜色" : "Pinora · Edit color";
    public static string EnterRGBRRGGBBOrRgbR => Chinese ? "请输入 #RGB、#RRGGBB 或 rgb(r,g,b)" : "Enter #RGB, #RRGGBB or rgb(r,g,b)";
    public static string PinoraTranslateTextLocally => Chinese ? "Pinora · 本地翻译" : "Pinora · Translate text locally";
    public static string ReviewTheSourceTextBeforeSending => Chinese ? "请先核对原文，再发送到可信的本地模型。本机服务可能保存或转发文字。不会发送图片。" : "Review the source text before sending it to a trusted local model. The service on this computer may store or forward it. No image is sent.";
    public static string Port => Chinese ? "127.0.0.1 端口" : "127.0.0.1 port";
    public static string CopyTranslation => Chinese ? "复制译文" : "Copy translation";
    public static string RemoteTranslationDialog => Chinese ? "远程翻译…" : "Remote translation…";
    public static string SendTextLocally => Chinese ? "发送至本机" : "Send text locally";
    public static string RequiresALocalServiceSupportingV => Chinese ? "需要支持 /v1/chat/completions 的本地服务。原文最多 32 KiB。" : "Requires a local service supporting /v1/chat/completions. Maximum source size 32 KiB.";
    public static string SourceText => Chinese ? "原文" : "Source text";
    public static string Translation => Chinese ? "译文" : "Translation";
    public static string ReviewTheTextAndLocalDestination => Chinese ? "发送前请核对文字和本机地址。" : "Review the text and local destination before sending.";
    public static string EnterAModelAndPortFrom => Chinese ? "请输入模型和 1–65535 的端口。" : "Enter a model and port from 1 to 65535.";
    public static string TranslationComplete => Chinese ? "翻译完成。" : "Translation complete.";
    public static string RequestCancelled => Chinese ? "已取消请求。" : "Request cancelled.";
    public static string TranslationTimedOut => Chinese ? "翻译超时。" : "Translation timed out.";
    public static string CheckTheModelBytesAndSource => Chinese ? "请检查模型（192 字节）与原文（1–32768 字节）。" : "Check the model (192 bytes) and source text (1–32768 bytes).";
    public static string TranslationFailedCheckTheLocalModel => Chinese ? "翻译失败，请检查本地模型服务和响应。" : "Translation failed. Check the local model service and response.";
    public static string CaptureRegion => Chinese ? "区域截图" : "Capture region";
    public static string CaptureViaWindowsGraphicsCapture => Chinese ? "使用 Windows Graphics Capture 截图" : "Capture via Windows Graphics Capture";
    public static string CancelCapture => Chinese ? "取消截图" : "Cancel capture";
    public static string TranslateTextLocallyDialog => Chinese ? "本地翻译…" : "Translate text locally…";
    public static string RecentImagesDialog => Chinese ? "最近图片…" : "Recent images…";
    public static string NewWhiteboardDialog => Chinese ? "新建白板…" : "New whiteboard…";
    public static string PinImageFileDialog => Chinese ? "从文件贴图…" : "Pin image file…";
    public static string PinClipboardImageFileOrText => Chinese ? "从剪贴板贴图（图片、文件或文字）" : "Pin clipboard image, file or text";
    public static string Pins => Chinese ? "贴图管理" : "Pins";
    public static string HideAll => Chinese ? "隐藏全部" : "Hide all";
    public static string ShowAll => Chinese ? "显示全部" : "Show all";
    public static string BringAllToThisDisplay => Chinese ? "全部移至当前显示器" : "Bring all to this display";
    public static string RestoreMouseInteraction => Chinese ? "恢复鼠标操作" : "Restore mouse interaction";
    public static string KeepLastClosedPinUntilExit => Chinese ? "本次运行保留已关闭的贴图（取消即清空）" : "Keep closed pins until exit (uncheck to clear)";
    public static string ReopenLastClosedSource => Chinese ? "恢复最近关闭的贴图（可连续操作）" : "Reopen last closed pin (repeat for older pins)";
    public static string SettingsDialog => Chinese ? "设置…" : "Settings…";
    public static string ExitPinora => (Chinese ? "退出 " : "Exit ") + ProductName;
    public static string ReviewTheEntireImageBeforeSharing => Chinese ? "分享前请检查整张图片。获得链接的人可能看到图片。访问、保留与删除由服务端控制。" : "Review the entire image before sharing. Anyone with the link may see it. The service controls access, retention and deletion.";
    public static string MicroBinHTTPSBaseURL => Chinese ? "MicroBin HTTPS 地址" : "MicroBin HTTPS base URL";
    public static string AdminUsernameOptional => Chinese ? "管理员用户名（可选）" : "Admin username (optional)";
    public static string Password => Chinese ? "密码" : "Password";
    public static string WithoutAnAdminUsernameThePassword => Chinese ? "未填写管理员用户名时，可选填上传密码。" : "Without an admin username, the password is an optional uploader password.";
    public static string UseSavedPassword => Chinese ? "使用已保存的密码" : "Use saved password";
    public static string CopyVerifiedURLOnSuccess => Chinese ? "成功后复制已验证的链接" : "Copy verified URL on success";
    public static string VerifiedAttachmentLink => Chinese ? "已验证的附件链接" : "Verified attachment link";
    public static string CopyURL => Chinese ? "复制链接" : "Copy URL";
    public static string CopyMarkdown => Chinese ? "复制 Markdown" : "Copy Markdown";
    public static string ReviewAndUploadDialog => Chinese ? "确认并上传…" : "Review and upload…";
    public static string AdminLogin => Chinese ? "管理员登录" : "Admin login";
    public static string UploaderPassword => Chinese ? "上传密码" : "Uploader password";
    public static string Anonymous => Chinese ? "匿名" : "Anonymous";
    public static string StoreOrReplaceThePasswordFor => Chinese ? "在 Windows 凭据管理器中保存或替换该服务和用户的密码吗？" : "Store or replace the password for this service and user in Windows Credential Manager?";
    public static string RemoveTheSavedPasswordForThis => Chinese ? "移除该服务和用户已保存的密码吗？" : "Remove the saved password for this service and user?";
    public static string CheckTheAttachmentAgainWithoutRe => Chinese ? "重新检查附件且不重复上传图片吗？" : "Check the attachment again without re-uploading the image?";
    public static string UploadTheDisplayedPNGAsAn => Chinese ? "将此 PNG 作为不公开列出的附件上传并保留一周吗？取消无法撤回已发送的数据。" : "Upload the displayed PNG as an unlisted attachment for one week? Cancelling cannot recall it.";
    public static string NTheVerifiedURLWillBeCopied => Chinese ? "\n已验证的链接将复制到系统剪贴板。" : "\nThe verified URL will be copied to your system clipboard.";
    public static string PasswordStored => Chinese ? "密码已保存。" : "Password stored.";
    public static string SavedPasswordRemoved => Chinese ? "已移除保存的密码。" : "Saved password removed.";
    public static string PNGSignatureVerifiedKeepThisLink => Chinese ? "已验证 PNG 文件签名。请勿泄露链接。" : "PNG signature verified. Keep this link private.";
    public static string TimedOut => Chinese ? "操作超时。" : "Timed out.";
    public static string OperationFailed => Chinese ? "操作失败。" : "Operation failed.";
    public static string CheckTheAttachmentAgainWithoutUploading => Chinese ? " 请重新检查附件，无需上传。" : " Check the attachment again without uploading.";
    public static string UploadStatusUnknownCheckTheServer => Chinese ? " 上传状态未知，请先检查服务器再重新上传。" : " Upload status unknown. Check the server before starting a new upload.";
    public static string CheckHTTPSURLCredentialsAndPNG => Chinese ? " 请检查 HTTPS 地址、凭据和 PNG 限制（16 MiB、单边 8192、1600 万像素）。" : " Check HTTPS URL, credentials and PNG limits (16 MiB, 8192 per side, 16 Mi pixels).";
    public static string CheckAttachmentDialog => Chinese ? "检查附件…" : "Check attachment…";
    public static string CopiedKeepThisLinkPrivate => Chinese ? "已复制，请勿泄露链接。" : "Copied. Keep this link private.";
    public static string ClipboardUnavailableCopyAgainWhenReady => Chinese ? "剪贴板不可用，请稍后重试。" : "Clipboard unavailable. Copy again when ready.";
    public static string PinoraNewWhiteboard => Chinese ? "Pinora · 新建白板" : "Pinora · New whiteboard";
    public static string TransparentBackground => Chinese ? "透明背景" : "Transparent background";
    public static string CreateAndEdit => Chinese ? "创建并编辑" : "Create and edit";
    public static string EnterPixelsPerSideAndAt => Chinese ? "单边为 1–8192 像素，总计不超过 4800 万像素。" : "Enter 1–8192 pixels per side and at most 48 million pixels.";
    public static string WidthPx => Chinese ? "宽度 (_W，px)" : "_Width (px)";
    public static string HeightPx => Chinese ? "高度 (_H，px)" : "_Height (px)";
    public static string PinoraCouldNotCompleteThisCapture => Chinese ? "本次截图失败，请从托盘重试。" : "Pinora could not complete this capture. Try again from the tray.";
    public static string SelectionTooLarge => Chinese
        ? "请将选区缩小到 4800 万像素以内。"
        : "Reduce the selection to 48 million pixels or fewer.";
    public static string ScrollSelectionSize => Chinese
        ? "请至少选择 32 行，并为拼接多留一行。长图最多 1600 万像素，单边最多 16384 像素。"
        : "Select at least 32 rows and leave room for one more. The result is limited to 16 MP and 16384 pixels per side.";
    public static string ScrollNeedsSameWindow => Chinese
        ? "无法确认原窗口。请移开浮窗，在同一屏幕的无遮挡窗口内重新截图。透明、分层或特殊合成窗口请用普通截图。"
        : "Could not verify the original window. Remove overlays and recapture inside one unobstructed window on a single display. Use a regular capture for layered, transparent or specially composed windows.";
    public static string QuickSaveComplete => Chinese ? "快存完成。可从托盘定位上次快存文件。" : "Quick save complete. Find the file from the tray menu.";
    public static string SavePinoraCapture => Chinese ? "保存截图" : "Save Pinora capture";
    public static string OutputCompleteImageExceedsTheRecent => Chinese ? "已输出。图片超出最近图片的容量限制。" : "Output complete. Image exceeds the recent images budget.";
    public static string UseAPngJpgJpegOr => Chinese ? "请使用 .png、.jpg、.jpeg 或 .webp 扩展名。" : "Use a .png, .jpg, .jpeg or .webp extension.";
    public static string NoAvailableQuickSaveName => Chinese ? "没有可用的快速保存文件名。" : "No available quick save name.";
    public static string PinAnImage => Chinese ? "选择贴图" : "Pin an image";
    public static string PinLimitReached => Chinese ? "贴图已达上限。" : "Pin limit reached.";
    public static string OpenThisClipboardFileAsA => Chinese ? "将剪贴板中的文件作为本地图片打开吗？选择“否”将把路径贴为文字。\n\n" : "Open this clipboard file as a local image? Choose No to pin the path as text.\n\n";
    public static string PinoraClipboardFile => Chinese ? "Pinora · 剪贴板文件" : "Pinora · Clipboard file";
    public static string GIFExceedsTheAnimationBudgetShowing => Chinese ? "GIF 超出动画容量限制，仅显示第一帧。" : "GIF exceeds the animation budget. Showing the first frame.";
    public static string CannotPinClipboardContentCheckClipboard => Chinese ? "无法贴图，请检查剪贴板权限与贴图上限。" : "Cannot pin clipboard content. Check clipboard access and pin limits.";
    public static string CouldNotImportImageCheckFormat => Chinese ? "图片导入失败，请检查格式、权限、文件大小与贴图上限。" : "Could not import image. Check format, access, file size and pin limits.";
    public static string SimplifiedChinese => Chinese ? "简体中文" : "Simplified Chinese";
    public static string TraditionalChinese => Chinese ? "繁体中文" : "Traditional Chinese";
    public static string English => Chinese ? "英语" : "English";
    public static string Japanese => Chinese ? "日语" : "Japanese";
    public static string Korean => Chinese ? "韩语" : "Korean";
    public static string French => Chinese ? "法语" : "French";
    public static string German => Chinese ? "德语" : "German";
    public static string Spanish => Chinese ? "西班牙语" : "Spanish";
    public static string Russian => Chinese ? "俄语" : "Russian";
    public static string SetFixedBarsInPixelsExclude => Chinese ? "请按像素设置固定栏，避开滚动条和浮动内容。" : "Set fixed bars in pixels. Exclude scroll bars and moving overlays.";
    public static string PausedInspectTheJoinBeforeContinuing => Chinese ? "已暂停，请检查拼接处后继续。" : "Paused. Inspect the join before continuing.";
    public static string TargetUnavailableOrCoveredSamplingStopped => Chinese ? "目标不可用或被遮挡。请恢复原窗口及位置后重试，或检查已有画面。" : "Target unavailable or covered. Restore the original window and retry, or review accepted frames.";
    public static string NoUniqueOverlapReturnToThe => Chinese ? "未找到唯一重叠区域，请回到上次匹配的位置并减小滚动幅度。" : "No unique overlap. Return to the last matching area and scroll less.";
    public static string NoMatchingScrollDirection => Chinese
        ? "所选方向上未找到唯一重叠区域。请回到上次匹配的位置，再按所选方向小幅滚动。"
        : "No unique overlap in the selected direction. Return to the last match and scroll a little in that direction.";
    public static string ScrollStepTooLarge => Chinese
        ? "这次移动超出长图剩余空间。请回到预览位置并减小滚动幅度。"
        : "This step exceeds the remaining space. Return to the preview position and scroll less.";
    public static string CaptureLimitReachedCheckTheAccepted => Chinese ? "截图已达上限，请检查已采集的画面。" : "Capture limit reached. Check the accepted frames.";
    public static string ScrollUndo(bool canContinue) => canContinue
        ? (Chinese ? "已撤销。请将页面滚回预览中的位置后继续。" : "Join undone. Scroll back to the previewed position before continuing.")
        : (Chinese ? "已撤销。采集段数已用完。" : "Join undone. No capture segments remain.");
    public static string To => Chinese ? "译为" : "To";
    public static string KeyStored => Chinese ? "密钥已保存。" : "Key stored.";
    public static string ThumbnailLabel => Chinese ? " · 缩略图" : " · Thumbnail";
    public static string Gray => Chinese ? " · 灰度" : " · Gray";
    public static string InvertLabel => Chinese ? " · 反色" : " · Invert";
    public static string HistoryIsOff => Chinese ? "历史记录已关闭。" : "History is off.";
    public static string NoRecentOutputsYet => Chinese ? "暂无最近图片。" : "No recent outputs yet.";
    internal static string EnableHistoryHint => Chinese
        ? $"如需记录之后的截图，请勾选上方“{RememberOutputsUntilExit}”。"
        : $"To keep future captures, check “{RememberOutputsUntilExit}” above.";
    internal static string RecentOutputHint => Chinese ? "复制、保存或贴图成功后，图片会显示在这里。"
        : "Images appear here after you copy, save or pin them.";
    public static string Capture => Chinese ? "截图" : "Capture";
    public static string Output => Chinese ? "输出" : "Output";
    public static string System => Chinese ? "系统" : "System";
    public static string Settings => Chinese ? "设置" : "Settings";
    public static string Arrow => Chinese ? "箭头" : "Arrow";
    public static string Rectangle => Chinese ? "矩形" : "Rectangle";
    public static string Line => Chinese ? "直线" : "Line";
    public static string Pencil => Chinese ? "画笔" : "Pencil";
    public static string Highlight => Chinese ? "高亮" : "Highlight";
    public static string Text => Chinese ? "文字" : "Text";
    public static string Number => Chinese ? "编号" : "Number";
    public static string Redact => Chinese ? "遮盖" : "Redact";
    public static string Eraser => Chinese ? "橡皮擦" : "Eraser";
    public static string Mosaic => Chinese ? "马赛克" : "Mosaic";
    public static string Blur => Chinese ? "模糊" : "Blur";
    public static string Magnify => Chinese ? "放大" : "Magnify";
    internal static string SelectAnnotation => Chinese ? "选择标注" : "Select annotation";
    public static string Select => $"{SelectAnnotation} (V)";
    public static string PickMark => Chinese ? "单击选择，拖动移动，双击改字。画布上按空格轮选文字和编号。"
        : "Click to select, drag to move, double-click to edit text. On the canvas, Space cycles through text and steps.";
    public static string EditMark => EditMarkHelp("Ctrl+D");
    internal static string EditMarkHelp(string duplicateKey)
    {
        string duplicate = duplicateKey.Length == 0 ? "" : Chinese ? $"{duplicateKey} 创建副本，" : $"{duplicateKey} to duplicate, ";
        return Chinese ? $"空格轮选文字和编号，方向键微调，{duplicate}Enter 应用，Esc 取消选择，Delete 删除。"
            : $"Space cycles through text and steps. Arrow keys to move, {duplicate}Enter to apply, Esc to deselect, Delete to remove.";
    }
    public static string FixedEffect => Chinese ? "像素效果的位置固定，请用上方控件调整。" : "Adjust the effect above. Its position is fixed.";
    public static string EmptyAnnotation => Chinese ? "请输入文字，或使用删除按钮移除标注。" : "Enter text or use Delete to remove this annotation.";
    public static string DeleteMark => Chinese ? "删除标注 (Delete)" : "Delete annotation (Delete)";
    public static string AreaBrush => Chinese ? "区域填充" : "Area brush";
    public static string Solid => Chinese ? "实线" : "Solid";
    public static string Dashed => Chinese ? "虚线" : "Dashed";
    public static string Dotted => Chinese ? "点线" : "Dotted";
    public static string LegacyRecentImagesIndexJson => Chinese ? "旧版最近图片|index.json" : "Legacy recent images|index.json";
    public static string PNGImagePngPngJPEGImage => Chinese ? "PNG 图片 (*.png)|*.png|JPEG 图片 (*.jpg, *.jpeg)|*.jpg;*.jpeg|无损 WebP (*.webp)|*.webp" : "PNG image (*.png)|*.png|JPEG image (*.jpg, *.jpeg)|*.jpg;*.jpeg|Lossless WebP (*.webp)|*.webp";
    public static string ImagesPngJpgJpegBmpGif => Chinese ? "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico;*.tga;*.tif;*.tiff" : "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico;*.tga;*.tif;*.tiff";

    internal static string StartupState(Platform.Windows.LoginStartupState state) => state switch
    {
        Platform.Windows.LoginStartupState.RequiresInstallation => Chinese ? "仅安装版支持登录时启动。" : "Requires the installed version of Pinora.",
        Platform.Windows.LoginStartupState.OwnedByAnotherInstallation => Chinese ? "此启动项属于其他安装。" : "A different installation owns this entry.",
        Platform.Windows.LoginStartupState.Off => Chinese ? "登录启动已关闭。" : "Start at sign-in is off.",
        Platform.Windows.LoginStartupState.Blocked => Chinese ? "已注册，但被 Windows 禁用。" : "Registered but disabled by Windows.",
        _ => Chinese ? "已注册，受 Windows 启动策略管理。" : "Registered. Windows startup policy applies."
    };

    internal static string Choice(string value) => value switch
    {
        "Simplified Chinese" => SimplifiedChinese,
        "Traditional Chinese" => TraditionalChinese,
        "English" => English,
        "Japanese" => Japanese,
        "Korean" => Korean,
        "French" => French,
        "German" => German,
        "Spanish" => Spanish,
        "Russian" => Russian,
        "Arrow" => Arrow,
        "Rectangle" => Rectangle,
        "Ellipse" => Ellipse,
        "Polyline" => Chinese ? "折线" : "Polyline",
        "Line" => Line,
        "Pencil" => Pencil,
        "Highlight" => Highlight,
        "Text" => Text,
        "Number" => Number,
        "Redact" => Redact,
        "Eraser" => Eraser,
        "Mosaic" => Mosaic,
        "Blur" => Blur,
        "Magnify" => Magnify,
        "AreaBrush" => AreaBrush,
        "Select" => Select,
        "Solid" => Solid,
        "Dashed" => Dashed,
        "Dotted" => Dotted,
        _ => value
    };
}
