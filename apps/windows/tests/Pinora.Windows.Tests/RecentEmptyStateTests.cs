using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Pinora.App;
using Pinora.App.Presentation;
using Pinora.App.Workflows;
using Pinora.Platform.Windows;
using Xunit;

namespace Pinora.Windows.Tests;

[Collection("Interactive desktop")]
public sealed class RecentEmptyStateTests
{
    private static void Click(Control button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void SetHistory(RecentWindow gallery, bool enable)
    {
        gallery.Keep.IsChecked = enable;
        Click(gallery.Keep);
    }

    private static void CheckHint(RecentWindow gallery, string title, string phrase)
    {
        gallery.UpdateLayout();
        Assert.Equal(title, gallery.Empty.Text);
        Assert.Contains(phrase, gallery.EmptyHint.Text);
        Assert.True(gallery.Empty.IsVisible && gallery.EmptyHint.IsVisible);
        Assert.False(gallery.EmptyHint.Focusable);
        Assert.Equal(TextWrapping.Wrap, gallery.EmptyHint.TextWrapping);
        Assert.True(gallery.Empty.FontSize > gallery.EmptyHint.FontSize);
        var host = Assert.IsType<Grid>(gallery.EmptyState.Parent);
        Assert.True(gallery.EmptyState.ActualHeight <= host.ActualHeight);
        Assert.True(gallery.EmptyHint.ActualWidth > 0 && gallery.EmptyHint.ActualWidth <= host.ActualWidth);
        Assert.Null(gallery.Preview.Source);
        Assert.False(gallery.ResetEmpty.IsVisible || gallery.UseSelection.IsVisible || gallery.Organize.IsVisible);
    }

    [Theory]
    [InlineData("zh-CN", 540, 480)]
    [InlineData("en-US", 540, 480)]
    [InlineData("zh-CN", 960, 650)]
    [InlineData("en-US", 960, 650)]
    public Task InstructionsFollowConsentAndClosingPreservesImages(string locale, int width, int height) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
        var history = new RecentImages();
        var image = new Whiteboard(40, 24, false).Create();
        var gallery = new RecentWindow(history) { Width = width, Height = height };
        try
        {
            gallery.Show();
            CheckHint(gallery, Ui.HistoryIsOff, Ui.RememberOutputsUntilExit);
            Assert.False(gallery.Keep.IsChecked);
            Assert.False(history.Enabled);
            Assert.False(history.Remember(image));
            Assert.Equal(0, history.Revision);
            var notice = AutomationProperties.GetHelpText(gallery.Keep);
            Assert.Equal(notice, gallery.Keep.ToolTip);
            Assert.Equal(notice, gallery.Limit.ToolTip);
            Assert.True(ToolTipService.GetShowOnDisabled(gallery.Limit));
            Assert.StartsWith(Ui.Chinese ? "勾选后" : "When checked", notice);
            Assert.Contains(Ui.Chinese ? "取消勾选会清空列表" : "Unchecking clears the list", notice);
            Assert.Contains(Ui.Chinese ? "关闭此窗口不会清空列表" : "Closing this window keeps it", notice);

            SetHistory(gallery, true);
            CheckHint(gallery, Ui.NoRecentOutputsYet, Ui.Chinese ? "复制、保存或贴图" : "copy, save or pin");
            Assert.True(history.Remember(image));
            gallery.Query.Text = "40x24";
            Assert.Same(image, gallery.Preview.Source);
            Assert.False(gallery.EmptyState.IsVisible);
        }
        finally { gallery.Close(); }

        bool confirm = false;
        int prompts = 0;
        var reopened = new RecentWindow(history) { ConfirmAction = _ => { prompts++; return confirm; } };
        try
        {
            reopened.Show();
            Assert.Same(image, reopened.Preview.Source);
            long revision = history.Revision;
            SetHistory(reopened, false);
            Assert.True(reopened.Keep.IsChecked);
            Assert.True(history.Enabled);
            Assert.Equal(revision, history.Revision);
            Assert.Same(image, reopened.Preview.Source);
            confirm = true;
            SetHistory(reopened, false);
            Assert.Equal(2, prompts);
            Assert.Empty(history.Entries);
            CheckHint(reopened, Ui.HistoryIsOff, Ui.RememberOutputsUntilExit);
        }
        finally { reopened.Close(); }
    });

    [Fact]
    public Task ResetAndUnselectCannotLeaveAStalePreviewOrDeleteTarget() => StaThread.Run(() =>
    {
        var history = new RecentImages();
        history.Configure(true, 3);
        history.Remember(new Whiteboard(40, 24, false).Create());
        history.Remember(new Whiteboard(30, 24, false).Create());
        var gallery = new RecentWindow(history);
        try
        {
            gallery.Show();
            gallery.Sort.SelectedIndex = (int)RecentSort.Oldest;
            gallery.Query.Text = "missing";
            Assert.Contains("2", gallery.Empty.Text);
            Assert.True(gallery.ResetEmpty.IsVisible);
            Assert.False(gallery.EmptyHint.IsVisible);
            Assert.Null(gallery.Preview.Source);
            Click(gallery.ResetEmpty);
            Assert.Empty(gallery.Query.Text);
            Assert.Equal((int)RecentSort.Latest, gallery.Sort.SelectedIndex);
            Assert.Same(history.Entries[0].Image, gallery.Preview.Source);
            gallery.List.Focus();
            Assert.True(gallery.List.IsKeyboardFocusWithin);
            gallery.List.UnselectAll();
            Assert.Contains(Ui.Chinese ? "选择图片" : "Select an image", gallery.Empty.Text);
            Assert.False(gallery.EmptyHint.IsVisible || gallery.ResetEmpty.IsVisible || gallery.Remove.IsEnabled);
            Assert.Null(gallery.Preview.Source);
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(gallery)!, 0, Key.Delete)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            gallery.List.RaiseEvent(key);
            Assert.False(key.Handled);
            Assert.Equal(2, history.Entries.Count);
        }
        finally { gallery.Close(); }
    });

    [Theory]
    [InlineData("zh-CN", false)]
    [InlineData("zh-CN", true)]
    [InlineData("en-US", true)]
    public Task CacheWarningReplacesOrdinaryHintsUntilRecovery(string locale, bool pending) => StaThread.Run(() =>
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var slot = new WindowsSecret("recent empty test", new Uri($"https://example.invalid/{Guid.NewGuid():N}"));
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var history = new RecentImages();
            var cache = new AutoHistory(slot);
            if (pending)
            {
                history.Configure(true, 3);
                var item = new RecentImage(new Whiteboard(8, 7, true).Create(), DateTime.Today);
                cache.EnableOrMove(folder.FullName, [item], history.Limit, default);
                Assert.Throws<OperationCanceledException>(() => cache.Save([], history.Limit, new(true)));
                Assert.True(cache.PendingSave);
            }
            else
            {
                slot.Store("{");
                Assert.ThrowsAny<JsonException>(() => cache.Open(default));
                Assert.True(cache.Failed);
            }
            var gallery = new RecentWindow(history, automatic: cache)
                { Width = 540, Height = 480, ConfirmAction = _ => true };
            try
            {
                gallery.Show();
                Assert.Equal(pending ? Ui.CacheUnsaved : Ui.AutoHistoryFailure, gallery.StorageNotice.Text);
                Assert.Equal(gallery.StorageNotice.Text, gallery.Keep.ToolTip);
                Assert.Equal(gallery.StorageNotice.Text, gallery.Limit.ToolTip);
                Assert.True(ToolTipService.GetShowOnDisabled(gallery.Keep));
                Assert.Contains(Ui.Chinese ? "自动暂存" : "Automatic history", gallery.Empty.Text);
                Assert.Contains(Ui.Chinese ? "暂存目录" : "cache folder", gallery.EmptyHint.Text);
                Assert.Contains(pending ? Ui.Chinese ? "关闭此窗口" : "close this window" :
                    Ui.Chinese ? "重启 Pinora" : "restart Pinora", gallery.EmptyHint.Text);
                Assert.DoesNotContain(Ui.RememberOutputsUntilExit, gallery.EmptyHint.Text);
                Assert.Equal(pending, history.Enabled);
                Assert.Empty(history.Entries);
                if (pending)
                {
                    var warning = gallery.Empty.Text;
                    Assert.True(history.Remember(new Whiteboard(18, 14, false).Create()));
                    gallery.Query.Text = "no match";
                    gallery.UpdateLayout();
                    Assert.Equal(warning, gallery.Empty.Text);
                    Assert.Contains("1", gallery.EmptyHint.Text);
                    Assert.Contains(Ui.Chinese ? "暂存目录" : "cache folder", gallery.EmptyHint.Text);
                    Assert.True(gallery.ResetEmpty.IsVisible);
                    var host = Assert.IsType<Grid>(gallery.EmptyState.Parent);
                    Assert.True(gallery.EmptyState.ActualHeight <= host.ActualHeight);
                    Click(gallery.ResetEmpty);
                    Assert.Same(history.Entries[0].Image, gallery.Preview.Source);
                    gallery.List.UnselectAll();
                    Assert.Equal(warning, gallery.Empty.Text);
                    Assert.Contains(Ui.Chinese ? "选择图片" : "Select an image", gallery.EmptyHint.Text);
                    Assert.False(gallery.ResetEmpty.IsVisible || gallery.Remove.IsEnabled);
                    Click(gallery.Clear);
                    Assert.Empty(history.Entries);
                    Assert.True(cache.PendingSave);
                }
                Click(gallery.ToggleAuto);
                StaThread.Until(() => gallery.Panel.IsEnabled);
                Assert.False(cache.Failed || cache.PendingSave || cache.Enabled);
                Assert.Equal(Ui.KeepsTheImageSentToCopy, gallery.StorageNotice.Text);
                Assert.Equal(pending ? Ui.NoRecentOutputsYet : Ui.HistoryIsOff, gallery.Empty.Text);
                Assert.Equal(pending ? Ui.RecentOutputHint : Ui.EnableHistoryHint, gallery.EmptyHint.Text);
            }
            finally { gallery.Close(); }
        }
        finally
        {
            try { slot.Forget(); }
            finally { folder.Delete(true); }
        }
    });
}
