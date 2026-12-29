using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class EditorExportSummaryTests
{
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Theory]
    [InlineData("zh-CN", "jpeg", "JPEG")]
    [InlineData("en-US", "png", "PNG")]
    public Task SummaryTracksPixelsAndFormatInANarrowEditor(string culture, string format, string label) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var source = new Whiteboard(64, 48, true).Create();
        var preferences = new CapturePreferences(Format: format, JpegQuality: 73) { Export = new(Border: 20) };
        var editor = new EditorWindow(source, (_, _, _) => throw new InvalidOperationException(), preferences)
            { Width = 480, Height = 360 };
        try
        {
            editor.Show();
            Click(editor.ExportButton);
            editor.UpdateLayout();
            var summary = editor.ExportSummary;
            Assert.True(summary.IsVisible);
            Assert.Equal(TextWrapping.Wrap, summary.TextWrapping);
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(summary));
            Assert.Contains("64 × 48", summary.Text);
            Assert.Contains($"{Ui.QuickSave} {label}", summary.Text);
            Assert.Contains("73", summary.Text);
            Assert.Contains(Ui.Chinese ? "扩展名" : "extension", summary.Text);
            Assert.Contains(Ui.Chinese ? "白底" : "white", summary.Text);
            editor.Edge.Text = "3";
            editor.Shadow.Text = "5";
            editor.Radius.Text = "10";
            editor.Zoom.SelectedIndex = 3;
            Assert.Contains("80 × 64", summary.Text);
            editor.Matte.Text = "#112233";
            Assert.Contains(Ui.Chinese ? "不透明" : "opaque", summary.Text);
            Assert.DoesNotContain(Ui.Chinese ? "白底" : "white", summary.Text);
            editor.Matte.Text = "";
            Assert.Contains(Ui.Chinese ? "保留透明度" : "preserve transparency", summary.Text);
            Assert.True(editor.Edge.IsTabStop);
            Assert.True(editor.Viewport.ActualHeight > 0);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task InvalidFieldsRemoveTheLastDimensionsAndBlockOnlyDecoratedOutput() => StaThread.Run(() =>
    {
        var source = new Whiteboard(32, 24, true).Create();
        var actions = new List<(CaptureAction Action, BitmapSource Image)>();
        var editor = new EditorWindow(source, (action, bitmap, _) =>
        {
            actions.Add((action, bitmap));
            return Task.FromResult(false);
        });
        try
        {
            foreach (var field in new[] { editor.EdgeColor, editor.ShadowColor, editor.Matte })
            {
                string original = field.Text;
                field.Text = "#123";
                Assert.Equal(Ui.CheckOutputStyleUseRRGGBBRadius, editor.ExportSummary.Text);
                field.Text = original;
                Assert.Contains("32 × 24", editor.ExportSummary.Text);
            }
            editor.Strength.Text = "101";
            Click(editor.CopyCommand);
            Assert.Empty(actions);
            Assert.Equal(Ui.CheckOutputStyleUseRRGGBBRadius, editor.Status.Text);
            Click(editor.ReadCommand);
            Click(editor.ScanCommand);
            Assert.Equal(new[] { CaptureAction.Ocr, CaptureAction.Scan }, actions.Select(item => item.Action));
            Assert.All(actions, item => Assert.Same(source, item.Image));
            editor.Strength.Text = "50";
            Assert.Contains("32 × 24", editor.ExportSummary.Text);
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task WebpDimensionAndTotalAreaLimitsAreIndependent() => StaThread.Run(() =>
    {
        int width = WebpLossless.MaxDimension + 1;
        var source = BitmapSource.Create(width, 1, 144, 144, PixelFormats.Pbgra32, null, new byte[width * 4], width * 4);
        source.Freeze();
        var actions = new List<CaptureAction>();
        var editor = new EditorWindow(source, (action, _, _) =>
        {
            actions.Add(action);
            return Task.FromResult(false);
        }, new(Format: "webp"));
        try
        {
            Assert.Contains($"{width} × 1", editor.ExportSummary.Text);
            Assert.Contains($"{Ui.QuickSave} WebP", editor.ExportSummary.Text);
            Assert.Contains(WebpLossless.MaxDimension.ToString(), editor.ExportSummary.Text);
            Click(editor.QuickSaveCommand);
            Assert.Empty(actions);
            Click(editor.SaveCommand);
            Click(editor.CopyCommand);
            Assert.Equal(new[] { CaptureAction.Save, CaptureAction.Copy }, actions);
            editor.Edge.Text = "1024";
            editor.Shadow.Text = "1024";
            Assert.DoesNotContain("×", editor.ExportSummary.Text);
            Assert.Contains("48", editor.ExportSummary.Text);
            Click(editor.CopyCommand);
            Assert.Equal(2, actions.Count);
            editor.Shadow.Text = "0";
            Assert.Contains($"{width + 2048} × 2049", editor.ExportSummary.Text);
            Assert.Empty(editor.Status.Text);
        }
        finally { editor.Close(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task InlineToolsKeepPinDimensionsLocked(bool pin) => StaThread.Run(() =>
    {
        var editor = new EditorWindow(new Whiteboard(32, 16, true).Create(), (_, _, _) => Task.FromResult(false));
        try
        {
            editor.InlineTools(pin);
            Assert.Equal(!pin, editor.ExportButton.IsEnabled);
            if (!pin)
            {
                Click(editor.ExportButton);
                editor.Edge.Text = "1";
                Assert.Equal(Visibility.Visible, editor.ExportOptions.Visibility);
                Assert.Contains("34 × 18", editor.ExportSummary.Text);
            }
        }
        finally { editor.Close(); }
    });

    [Fact]
    public Task PinQuickSaveDefersToCurrentSettingsAndSkipsHiddenExportControls() => StaThread.Run(() =>
    {
        int width = WebpLossless.MaxDimension + 2;
        var source = BitmapSource.Create(width, 1, 96, 96, PixelFormats.Pbgra32, null, new byte[width * 4], width * 4);
        source.Freeze();
        var outputs = new List<(CaptureAction Action, BitmapSource Image)>();
        var editor = new EditorWindow(source, (action, image, _) =>
        {
            outputs.Add((action, image));
            return Task.FromResult(false);
        }, new(Format: "webp"));
        try
        {
            editor.InlineTools(pin: true);
            Assert.False(editor.ExportButton.IsEnabled);
            Click(editor.QuickSaveCommand);
            var output = Assert.Single(outputs);
            Assert.Equal(CaptureAction.QuickSave, output.Action);
            Assert.Same(source, output.Image);
        }
        finally { editor.Close(); }
    });
}
