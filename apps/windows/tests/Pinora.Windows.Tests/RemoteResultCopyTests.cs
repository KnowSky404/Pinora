using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Pinora.App;
using Pinora.App.Presentation;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class RemoteResultCopyTests
{
    private static void SupplyResult(RemoteWindow window, string result)
    {
        window.Result.Text = result;
        window.Copy.IsEnabled = true;
    }

    private static void Click(RemoteWindow window) =>
        window.Copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Theory]
    [InlineData("zh-CN", false)]
    [InlineData("en-US", true)]
    public Task CopyUsesTheCurrentResultSelectionAfterFocusMovesToTheButton(string language, bool ocr) =>
        StaThread.Run(() =>
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            var image = ocr ? new Whiteboard(48, 32, false).Create() : null;
            var slots = new LoadSlots();
            var writes = new List<string>();
            var window = new RemoteWindow(image, "source text", slots: slots) { CopyText = writes.Add };
            try
            {
                window.Show();
                string notice = window.Notice.Text;
                if (!ocr) window.Input.Select(0, 6);
                const string selected = " 字段\r\n🦊  ";
                const string full = "before" + selected + "after";
                SupplyResult(window, full);
                Assert.True(window.Result.Focus());
                window.Result.Select(0, 6);
                window.Result.Select(6, selected.Length);
                Assert.True(window.Copy.Focus());
                var labelBeforeClick = window.Copy.Content;
                Assert.Empty(writes);
                Click(window);
                Assert.Equal(selected, Assert.Single(writes));
                Assert.Equal(Ui.Copied, window.Status.Text);
                Assert.True(window.Result.IsReadOnly && window.Result.IsInactiveSelectionHighlightEnabled);
                Assert.Equal(selected, window.Result.SelectedText);
                Assert.Equal(Ui.Chinese ? "复制选中内容" : "Copy selection", labelBeforeClick);

                window.Result.Select(0, 0);
                Assert.Equal(Ui.Chinese ? "复制全部结果" : "Copy all results", window.Copy.Content);
                Click(window);
                Assert.Equal([selected, full], writes);
                Assert.Equal(notice, window.Notice.Text);
                if (ocr) Assert.Same(image, window.Picture.Source);
                else Assert.Equal("source text", window.Input.Text);
                Assert.Empty(slots.Reads);
                Assert.Empty(slots.Writes);
            }
            finally { window.Close(); }
        });

    [Fact]
    public Task ClipboardFailureNeverExpandsWhitespaceOrRetriesTheWholeResult() => StaThread.Run(() =>
    {
        var attempts = new List<string>();
        var window = new RemoteWindow(null, "input", slots: new LoadSlots())
        {
            CopyText = text => { attempts.Add(text); throw new ExternalException(); }
        };
        try
        {
            window.Show();
            SupplyResult(window, "a  b");
            window.Result.Select(1, 2);
            Click(window);
            Assert.Equal("  ", Assert.Single(attempts));
            Assert.Equal(Ui.ClipboardUnavailable, window.Status.Text);
            Assert.Equal("  ", window.Result.SelectedText);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task ForcedClickCannotWriteMissingOrInvalidatedResults() => StaThread.Run(() =>
    {
        var writes = new List<string>();
        var window = new RemoteWindow(null, "input", slots: new LoadSlots()) { CopyText = writes.Add };
        try
        {
            window.Show();
            void CheckUnavailable()
            {
                Assert.Empty(window.Result.Text);
                Assert.False(window.Copy.IsEnabled);
                Click(window);
                Assert.Empty(writes);
            }

            CheckUnavailable();
            foreach (var field in new[] { window.Model, window.Input, window.Address })
            {
                SupplyResult(window, "previous result");
                window.Result.Select(0, 8);
                field.Text = field == window.Address ? "https://example.invalid/v1" : "changed";
                CheckUnavailable();
            }
            SupplyResult(window, "closed result");
            window.Close();
            Click(window);
            Assert.Empty(writes);
        }
        finally { window.Close(); }
    });
}
