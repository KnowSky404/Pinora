using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public class AdvancedEditorTests
{
    [Fact]
    public async Task TranslucentEffectsReplacePixelsAndUndo()
    {
        var bytes = Enumerable.Repeat((byte)128, 32 * 32 * 4).ToArray();
        var bitmap = BitmapSource.Create(32, 32, 96, 96, PixelFormats.Pbgra32, null, bytes, 128);
        bitmap.Freeze();
        var layer = new AnnotationLayer(bitmap);
        foreach (var tool in new[] { MarkTool.Blur, MarkTool.Mosaic, MarkTool.Magnify })
        {
            await layer.ApplyEffect(tool, new Rect(4,4,24,24), 2, tool == MarkTool.Magnify, default);
            var result = await layer.FlattenAsync(default);
            var pixel = new byte[4];
            result.CopyPixels(new Int32Rect(16, 16, 1, 1), pixel, 4, 0);
            Assert.InRange(pixel[3], (byte)127, (byte)129);
            layer.Undo();
            Assert.Same(bitmap, await layer.FlattenAsync(default));
            layer.Redo();
            layer.Undo();
        }
    }

    [Fact]
    public Task NumberSequencesAreIndependentAndStyledWebpSaves() => StaThread.Run(() =>
    {
        var source = new Whiteboard(64, 48, true).Create();
        var layer = new AnnotationLayer(source) { Series = "A" };
        var mark = layer.Create(MarkTool.Number, [new Point(20, 20)], Brushes.Red, 3, "", angle: 90);
        // The number rotates around the clicked point. Its caption and callout stay horizontal.
        var label = Assert.Single(mark.Drawing.Children.OfType<DrawingGroup>(),
            child => child.Transform is RotateTransform);
        var rotation = Assert.IsType<RotateTransform>(label.Transform);
        Assert.Equal(90, rotation.Angle);
        Assert.Equal(new Point(20, 20), new Point(rotation.CenterX, rotation.CenterY));
        Assert.Null(mark.Drawing.Transform);
        layer.Add(MarkTool.Number, mark);
        Assert.Equal(2, layer.NextNumber);
        layer.Series = "B";
        Assert.Equal(1, layer.NextNumber);
        layer.Series = "A";
        layer.Undo();
        Assert.Equal(1, layer.NextNumber);
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var output = EditorWindow.Decorate(source, new OutputStyle(6, 2, 2, new(0,255,0), null, default, 60), default);
            Assert.Equal(72, output.PixelWidth);
            CaptureOutput.QuickSave(output, folder.FullName, new CapturePreferences(Format: "webp"), DateTime.Now, default);
            var file = Assert.Single(folder.GetFiles("*.webp", SearchOption.AllDirectories));
            Assert.True(File.ReadAllBytes(file.FullName).AsSpan(8, 8).SequenceEqual("WEBPVP8L"u8));
        }
        finally { folder.Delete(true); }
    });
}
