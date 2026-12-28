using Pinora.Core;

namespace Pinora.App.Presentation;

internal static class ToolbarLabels
{
    internal static string Group(string id) => id switch
    {
        "read" => Ui.Chinese ? "识别" : "Recognize",
        "file" => Ui.Chinese ? "保存与分享" : "Save and share",
        "region" => Ui.Chinese ? "选区" : "Region",
        "edit" => Ui.Chinese ? "图像处理" : "Effects",
        "drawing" => Ui.Chinese ? "标注" : "Annotate",
        _ => Ui.Chinese ? "更多" : "More"
    };

    internal static string Glyph(string id) => id switch
    {
        "read" => "\uE8D2",
        "file" => "\uE72D",
        "region" => "\uE740",
        "edit" => "\uE790",
        "drawing" => "\uE70F",
        _ => "\uE712"
    };

    internal static string Command(string id) => id switch
    {
        "ocr" => Ui.Chinese ? "文字识别" : "Read text",
        "quick-save" => Ui.Chinese ? "快速保存" : "Quick save",
        "scan" => Ui.Scan,
        "scroll" => Ui.Chinese ? "滚动截图" : "Scrolling capture",
        "upload" => Ui.Chinese ? "上传前预览" : "Review upload",
        "size" => Ui.Chinese ? "位置与尺寸" : "Position and size",
        "history" => Ui.CaptureReplayHistory,
        "options" => Ui.Chinese ? "画笔样式与缩放" : "Tool options and zoom",
        "undo" => Ui.Undo,
        "redo" => Ui.Redo,
        "cancel" => Ui.Chinese ? "取消或返回" : "Cancel or back",
        "tools-toggle" => Ui.Chinese ? "展开或收起工具详情" : "Toggle tool details",
        "output-options" => Ui.OutputStyleAppliedOnExport,
        "pin" => Ui.Pin,
        "save" => Ui.SaveDialog,
        "copy" => Ui.Copy,
        "annotate" => Ui.Chinese ? "默认标注工具" : "Default annotation tool",
        "magnifier" => Ui.Chinese ? "放大镜" : "Magnifier",
        "apply-to-pin" => Ui.Chinese ? "应用到贴图" : "Apply to pin",
        _ => Ui.Choice(ToolbarRegistry.DrawingName(id))
    };
}
