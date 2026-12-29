using System;
using Pinora.Core;

namespace Pinora.App.Presentation;

public partial class EditorWindow
{
    private readonly (int Width, int Height, string Format, int Quality) export;

    private void InitializeExport()
    {
        // Inline editing moves the toolbar out of the window's XAML name scope.
        RadiusLabel.Target = Radius;
        EdgeLabel.Target = Edge;
        ShadowLabel.Target = Shadow;
        StrengthLabel.Target = Strength;
        MatteLabel.Target = Matte;

        void Refresh()
        {
            if (Status.Text == ExportSummary.Text) Status.Text = "";
            ReadExport(out _);
        }

        foreach (var field in new[] { Radius, Edge, Shadow, Strength })
            field.TextChanged += (_, _) => Refresh();
        foreach (var field in new[] { EdgeColor, ShadowColor, Matte })
            field.TextChanged += (_, _) => Refresh();
        Refresh();
    }

    private bool ReadExport(out OutputStyle? style, CaptureAction? action = null)
    {
        style = null;
        if (!int.TryParse(Radius.Text, out int radius) || !int.TryParse(Edge.Text, out int edge) ||
            !int.TryParse(Shadow.Text, out int shadow) || !int.TryParse(Strength.Text, out int opacity) ||
            new ExportPreset(radius, edge, EdgeColor.Text, shadow, ShadowColor.Text, opacity,
                Matte.Text.Length == 0 ? null : Matte.Text) is not { Valid: true } preset)
        {
            ExportSummary.Text = Ui.CheckOutputStyleUseRRGGBBRadius;
            return false;
        }

        style = preset.ToStyle();
        (int Width, int Height) size;
        try { size = style.GetValueOrDefault().Measure(export.Width, export.Height); }
        catch (ArgumentOutOfRangeException)
        {
            ExportSummary.Text = Ui.Chinese ? "导出超过 4800 万像素，请减小边框或阴影。"
                : "Export exceeds 48 million pixels. Reduce the border or shadow.";
            return false;
        }

        string format = export.Format switch { "jpeg" => "JPEG", "webp" => "WebP", _ => "PNG" };
        string background = preset.Background == null
            ? Ui.Chinese ? "PNG 和无损 WebP 保留透明度，JPEG 用白底。" : "PNG and lossless WebP preserve transparency. JPEG fills transparent areas with white."
            : Ui.Chinese ? "已设背景色，导出不透明。" : "The background color makes the output opaque.";
        string summary = $"{size.Width} × {size.Height} px · {Ui.QuickSave} {format} · " +
            (Ui.Chinese ? $"JPEG 质量 {export.Quality}\n另存按扩展名选择格式。" : $"JPEG quality {export.Quality}\nSave As uses the file extension. ");
        bool exceedsWebp = Math.Max(size.Width, size.Height) > WebpLossless.MaxDimension;
        if (exceedsWebp)
            summary += Ui.Chinese ? $"WebP 单边上限 {WebpLossless.MaxDimension} px，请另存为 PNG 或 JPEG。"
                : $"WebP is limited to {WebpLossless.MaxDimension} px per side. Save as PNG or JPEG. ";
        ExportSummary.Text = summary + background;
        return !(exceedsWebp && action == CaptureAction.QuickSave && export.Format == "webp");
    }
}
