using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public class RecognitionLayoutTests
{
    private static readonly Recognition Result = new("中文\n测试\nA, B", "zh-CN", [
        new("中", new(0, 0, 10, 10), 0), new("文", new(11, 0, 10, 10), 0),
        new("测", new(0, 20, 10, 10), 1), new("试", new(11, 20, 10, 10), 1),
        new("A", new(50, 1, 8, 10), 2), new(",", new(59, 4, 2, 6), 2),
        new("B", new(65, 1, 8, 10), 2)]);

    [Theory]
    [InlineData("【", "】")]
    [InlineData("〈", "〉")]
    [InlineData("〔", "〕")]
    public void ChineseBracketsStayTogetherInOcrLinesAndSelectedWords(string open, string close)
    {
        string expected = $"请{open}选{close}项";
        Assert.Equal($"OCR  {expected}  A B", Recognition.NormalizeLine($"OCR  请 {open}　选 {close} 项  A B"));

        var result = new Recognition(expected + " A", "zh-CN", [
            new("请", new(0, 0, 10, 10)), new(open, new(10, 0, 10, 10)), new("选", new(20, 0, 10, 10)),
            new(close, new(30, 0, 10, 10)), new("项", new(40, 0, 10, 10)), new("A", new(60, 0, 10, 10))]);
        foreach (var mode in Enum.GetValues<RecognitionLayout>())
            Assert.Equal(expected, RecognitionText.Format(result, new(0, 0, 50, 10), mode));
    }

    [Fact]
    public void DefaultPreservesEngineOrderAndColumnsUseGeometry()
    {
        Assert.Equal(Result.Text, RecognitionText.Format(Result, null, RecognitionLayout.Lines));
        Assert.Equal("中文测试 A, B", RecognitionText.Format(Result, null, RecognitionLayout.Paragraph));
        Assert.Equal($"中文\tA, B{Environment.NewLine}测试",
            RecognitionText.Format(Result, null, RecognitionLayout.Columns));
    }

    [Fact]
    public void ClickUsesEdgesDragUsesCentersAndEmptyNeverFallsBackToFullText()
    {
        Assert.Equal("文", RecognitionText.Format(Result, new(20, 9, 1, 1), RecognitionLayout.Lines));
        var area = PixelRect.FromPointerDrag(new(11, 29), new(1, 0));
        Assert.Equal($"中{Environment.NewLine}测", RecognitionText.Format(Result, area, RecognitionLayout.Lines));
        Assert.Equal("中测", RecognitionText.Format(Result, area, RecognitionLayout.Paragraph));
        foreach (var mode in Enum.GetValues<RecognitionLayout>())
            Assert.Empty(RecognitionText.Format(Result, new(22, 1, 20, 8), mode));
    }

    [Fact]
    public void NoCoordinatesStillPreservesRawText()
    {
        var raw = new Recognition("plain\r\ntext", null, []);
        Assert.Equal(raw.Text, RecognitionText.Format(raw, null, RecognitionLayout.Columns));
        Assert.Equal("plain text", RecognitionText.Format(raw, null, RecognitionLayout.Paragraph));
    }
}
