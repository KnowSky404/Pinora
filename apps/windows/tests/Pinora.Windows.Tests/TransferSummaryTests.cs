using System.Windows;
using Pinora.App.Presentation;
using Pinora.Core;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class TransferSummaryTests
{
    [Theory]
    [InlineData("http://example.invalid/")]
    [InlineData("https://secret@example.invalid/")]
    [InlineData("https://example.invalid/private?token=secret")]
    public void UntrustedInputIsNeverRepeatedInSummary(string input)
    {
        var summary = TransferSummary.Destination(input);
        Assert.DoesNotContain("example.invalid", summary);
        Assert.DoesNotContain("secret", summary);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EntireImageAndValidatedDestinationRemainOutsideScrollingCredentials(bool upload) =>
        StaThread.Run(() =>
        {
            var bitmap = new Whiteboard(321, 120, false).Create();
            var remote = upload ? null : new RemoteWindow(bitmap, "ignore selection");
            var share = upload ? new UploadWindow(bitmap) : null;
            var window = (Window?)remote ?? share!;
            try
            {
                window.Width = 540;
                window.Height = 525;
                window.Show();
                var notice = remote?.Notice ?? share!.Notice;
                var target = remote?.Destination ?? share!.Destination;
                var address = remote?.Address ?? share!.Address;
                var expander = remote?.Credentials ?? share!.Credentials;
                Assert.False(expander.IsExpanded);
                Assert.Contains("321 × 120", notice.Text);
                address.Text = "https://example.invalid:8443/private";
                Assert.Contains("https://example.invalid:8443", target.Text);
                Assert.DoesNotContain("private", target.Text);
                expander.IsExpanded = true;
                window.UpdateLayout();
                (remote?.HeaderScroll ?? share!.HeaderScroll).ScrollToBottom();
                window.UpdateLayout();
                Assert.True(target.IsVisible && notice.IsVisible);
                Assert.InRange(target.TranslatePoint(new Point(), window).Y, 0, 150);
                Assert.True((remote?.Picture ?? share!.Picture).ActualHeight > 0);
                Assert.True((remote?.Send ?? share!.Send).IsVisible);
                address.Clear();
                Assert.DoesNotContain("example.invalid", target.Text);
            }
            finally { window.Close(); }
        });
}
